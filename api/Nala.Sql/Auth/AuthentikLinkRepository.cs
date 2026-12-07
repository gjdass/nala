using Microsoft.EntityFrameworkCore;
using Nala.Core.Auth;
using Nala.Core.Users;
using Npgsql;

namespace Nala.Sql.Auth;

public sealed class AuthentikLinkRepository(NalaDbContext db)
{
    public async Task<bool> BeginAsync(
        Guid id, Guid userId, Guid sessionId, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        await db.Set<AuthentikLinkIntent>().Where(intent => intent.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        db.Add(new AuthentikLinkIntent
        {
            Id = id,
            UserId = userId,
            SessionId = sessionId,
            CreatedAt = now,
            ExpiresAt = expiresAt,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return false;
        }
    }

    public async Task<bool> ProveAsync(
        Guid id, string issuer, string subject, string label, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Set<AuthentikLinkIntent>()
            .Where(intent => intent.Id == id && intent.ExpiresAt > now && intent.Subject == null)
            .ExecuteUpdateAsync(update => update.SetProperty(intent => intent.Issuer, issuer)
                .SetProperty(intent => intent.Subject, subject).SetProperty(intent => intent.Label, label), cancellationToken) == 1;

    public async Task<User?> LockLinkedUserAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        // Take the user lock before the link lock, in the same order as account deletion.
        var users = await db.Set<User>().FromSql($"""
            SELECT users.* FROM users JOIN authentik_identity_links AS link ON link.user_id = users.id
            WHERE link.issuer = {issuer} AND link.subject = {subject}
                AND link.retired_at IS NULL AND users.deleted_at IS NULL
            FOR UPDATE OF users
            """).ToListAsync(cancellationToken);
        if (users.SingleOrDefault() is not { } user)
        {
            return null;
        }

        var links = await db.Database.SqlQuery<Guid>($"""
            SELECT user_id AS "Value" FROM authentik_identity_links
            WHERE issuer = {issuer} AND subject = {subject} AND user_id = {user.Id} AND retired_at IS NULL
            FOR SHARE
            """).ToListAsync(cancellationToken);
        return links.Count == 1 ? user : null;
    }

    public Task<bool> HasActiveLinkAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Set<AuthentikIdentityLink>().AnyAsync(link => link.UserId == userId && link.RetiredAt == null, cancellationToken);

    public Task<AuthentikLinkIntent?> ReviewAsync(Guid id, Guid userId, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Set<AuthentikLinkIntent>().AsNoTracking().SingleOrDefaultAsync(
            intent => intent.Id == id && intent.UserId == userId && intent.SessionId == sessionId &&
                intent.ExpiresAt > now && intent.Subject != null, cancellationToken);

    public Task DiscardUnprovedAsync(Guid id, CancellationToken cancellationToken) =>
        db.Set<AuthentikLinkIntent>().Where(intent => intent.Id == id && intent.Subject == null)
            .ExecuteDeleteAsync(cancellationToken);

    public Task DiscardAsync(Guid id, CancellationToken cancellationToken) =>
        db.Set<AuthentikLinkIntent>().Where(intent => intent.Id == id).ExecuteDeleteAsync(cancellationToken);

    public async Task<bool> ConfirmAsync(Guid id, Guid userId, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Lock in the same order as account deletion. Session revocation and account deletion then
        // either complete before we check them, or wait until the link transaction is committed.
        var users = await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM users WHERE id = {userId} AND deleted_at IS NULL FOR UPDATE
            """).ToListAsync(cancellationToken);
        if (users.Count == 0)
        {
            return false;
        }

        var idleCutoff = now - SessionPolicy.IdleTimeout;
        var sessions = await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM sessions
            WHERE id = {sessionId} AND user_id = {userId} AND last_seen_at > {idleCutoff}
            FOR UPDATE
            """).ToListAsync(cancellationToken);
        if (sessions.Count == 0 || await ReviewAsync(id, userId, sessionId, now, cancellationToken) is not { } intent)
        {
            return false;
        }

        if (await db.Set<AuthentikLinkIntent>().Where(candidate => candidate.Id == id).ExecuteDeleteAsync(cancellationToken) != 1)
        {
            return false;
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO authentik_identity_links (issuer, subject, user_id, created_at)
            VALUES ({intent.Issuer}, {intent.Subject}, {userId}, {now})
            ON CONFLICT DO NOTHING
            """, cancellationToken);
        var linked = await db.Set<AuthentikIdentityLink>().AnyAsync(link => link.Issuer == intent.Issuer &&
            link.Subject == intent.Subject && link.UserId == userId && link.RetiredAt == null, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return linked;
    }
}
