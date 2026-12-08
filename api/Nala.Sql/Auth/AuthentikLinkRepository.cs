using Microsoft.EntityFrameworkCore;
using Nala.Core.Auth;
using Nala.Core.Integrations;
using Nala.Core.Users;
using Npgsql;

namespace Nala.Sql.Auth;

public sealed class AuthentikLinkRepository(NalaDbContext db)
{
    public async Task<bool> BeginAsync(
        Guid id, Guid userId, Guid sessionId, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        await db.Set<AuthentikLinkIntent>().Where(intent => intent.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockUserAsync(userId, cancellationToken) ||
            !await LockSessionAsync(userId, sessionId, now, cancellationToken) ||
            !(await GetStatusAsync(userId, now, cancellationToken)).CanLink)
        {
            return false;
        }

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
            await transaction.CommitAsync(cancellationToken);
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

    public async Task<AuthentikLinkStatus> GetStatusAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var links = await db.Set<AuthentikIdentityLink>().Where(link => link.UserId == userId)
            .Select(link => link.RetiredAt).ToListAsync(cancellationToken);
        var expiry = await db.Set<AuthentikRecovery>()
            .Where(recovery => recovery.UserId == userId && recovery.ExpiresAt > now)
            .Select(recovery => (DateTimeOffset?)recovery.ExpiresAt).SingleOrDefaultAsync(cancellationToken);
        return new(links.Contains(null), links.Count > 0, expiry);
    }

    public Task<bool> IsActiveUserAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Set<User>().AnyAsync(user => user.Id == userId && user.DeletedAt == null, cancellationToken);

    public async Task<bool> ManageRecoveryAsync(Guid userId, AuthentikRecoveryAction action, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockUserAsync(userId, cancellationToken) ||
            !await db.Set<AuthentikIdentityLink>().AnyAsync(link => link.UserId == userId, cancellationToken))
        {
            return false;
        }

        var approvals = await db.Set<AuthentikRecovery>().Where(recovery => recovery.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        if (action == AuthentikRecoveryAction.Cancel && approvals == 0)
        {
            return false;
        }

        // Cancelling an approval also invalidates proofs already collected in a live password session.
        await db.Set<AuthentikLinkIntent>().Where(intent => intent.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        if (action != AuthentikRecoveryAction.Cancel)
        {
            await db.Set<AuthentikIdentityLink>().Where(link => link.UserId == userId && link.RetiredAt == null)
                .ExecuteUpdateAsync(update => update.SetProperty(link => link.RetiredAt, now), cancellationToken);
            await db.Set<Session>().Where(session => session.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        }

        if (action == AuthentikRecoveryAction.Start)
        {
            db.Add(new AuthentikRecovery { UserId = userId, ExpiresAt = now + AuthentikRecoveryPolicy.ApprovalLifetime });
            await db.SaveChangesAsync(cancellationToken);
        }
        else if (action == AuthentikRecoveryAction.Revoke)
        {
            // MCP access and refresh both require this grant. Consent locks the same user first.
            await db.Set<IntegrationGrant>().Where(grant => grant.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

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

        // Recovery, account deletion and sign-in all lock the user before touching their sessions or links.
        if (!await LockUserAsync(userId, cancellationToken) || !await LockSessionAsync(userId, sessionId, now, cancellationToken) ||
            await ReviewAsync(id, userId, sessionId, now, cancellationToken) is not { } intent)
        {
            return false;
        }

        var status = await GetStatusAsync(userId, now, cancellationToken);
        if (!status.CanLink)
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
        if (linked && status.RecoveryRequired)
        {
            await db.Set<AuthentikRecovery>().Where(recovery => recovery.UserId == userId).ExecuteDeleteAsync(cancellationToken);
            await db.Set<AuthentikLinkIntent>().Where(candidate => candidate.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return linked;
    }
    private async Task<bool> LockUserAsync(Guid userId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM users WHERE id = {userId} AND deleted_at IS NULL FOR UPDATE
            """).ToListAsync(cancellationToken)).Count == 1;

    private async Task<bool> LockSessionAsync(Guid userId, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM sessions
            WHERE id = {sessionId} AND user_id = {userId} AND last_seen_at > {now - SessionPolicy.IdleTimeout}
            FOR UPDATE
            """).ToListAsync(cancellationToken)).Count == 1;

}
