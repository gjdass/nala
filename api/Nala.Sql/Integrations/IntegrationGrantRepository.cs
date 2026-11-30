using Microsoft.EntityFrameworkCore;
using Nala.Core.Auth;
using Nala.Core.Families;
using Nala.Core.Integrations;
using Npgsql;

namespace Nala.Sql.Integrations;

public sealed class IntegrationGrantRepository(NalaDbContext db) : IIntegrationGrantRepository
{
    public async Task<bool> ApproveAsync(IntegrationGrant grant, string passwordHash, Guid sessionId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Serialize consent with password replacement and account deletion. The reviewed session must still be live.
        var user = await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM users
            WHERE id = {grant.UserId} AND deleted_at IS NULL AND password_hash = {passwordHash}
            FOR UPDATE
            """).ToListAsync(cancellationToken);
        if (user.Count == 0 || !await db.Set<Session>().AnyAsync(session =>
            session.Id == sessionId && session.UserId == grant.UserId, cancellationToken))
        {
            return false;
        }

        try
        {
            // A new authorization replaces the prior authorization for this caregiver, client and family.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO integration_grants (id, user_id, family_id, client_id, authorization_id)
                VALUES ({grant.Id}, {grant.UserId}, {grant.FamilyId}, {grant.ClientId}, {grant.AuthorizationId})
                ON CONFLICT (user_id, client_id, family_id) DO UPDATE
                SET id = EXCLUDED.id, authorization_id = EXCLUDED.authorization_id
                """, cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public Task<IntegrationGrant?> FindAsync(string authorizationId, Guid userId, CancellationToken cancellationToken) =>
        db.Set<IntegrationGrant>().AsNoTracking().SingleOrDefaultAsync(
            grant => grant.AuthorizationId == authorizationId && grant.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<IntegrationConnection>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Set<IntegrationGrant>().Where(grant => grant.UserId == userId)
            .Join(db.Set<Family>(), grant => grant.FamilyId, family => family.Id,
                (grant, family) => new { grant.Id, grant.ClientId, FamilyName = family.Name })
            .OrderBy(connection => connection.FamilyName).ThenBy(connection => connection.ClientId)
            .Select(connection => new IntegrationConnection(connection.Id, connection.ClientId, connection.FamilyName))
            .ToListAsync(cancellationToken);

    public async Task<bool> RevokeAsync(Guid userId, Guid grantId, CancellationToken cancellationToken) =>
        await db.Set<IntegrationGrant>().Where(grant => grant.UserId == userId && grant.Id == grantId)
            .ExecuteDeleteAsync(cancellationToken) != 0;

    public Task RevokeAuthorizationAsync(string authorizationId, CancellationToken cancellationToken) =>
        db.Set<IntegrationGrant>().Where(grant => grant.AuthorizationId == authorizationId)
            .ExecuteDeleteAsync(cancellationToken);
}
