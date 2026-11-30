using Microsoft.EntityFrameworkCore;
using Nala.Core.Users;
using Nala.Core.Integrations;
using Npgsql;

namespace Nala.Sql.Users;

public class UserRepository(NalaDbContext db) : IUserRepository
{
    public Task<bool> AnyAsync(CancellationToken cancellationToken = default) =>
        db.Set<User>().AnyAsync(cancellationToken);

    public async Task AddAsync(User user, CancellationToken cancellationToken = default)
    {
        db.Set<User>().Add(user);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(user).State = EntityState.Detached;
            throw new UserConflictException(e);
        }
    }

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Set<User>().SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        db.Set<User>().SingleOrDefaultAsync(u => u.Email == email && u.DeletedAt == null, cancellationToken);

    public async Task UpdateAsync(User user, CancellationToken cancellationToken = default)
    {
        if (db.Entry(user).State == EntityState.Detached)
        {
            db.Set<User>().Update(user);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> ReplacePasswordAsync(User user, string passwordHash, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var changed = await db.Set<User>()
            .Where(current => current.Id == user.Id && current.DeletedAt == null && current.PasswordHash == user.PasswordHash)
            .ExecuteUpdateAsync(setters => setters.SetProperty(current => current.PasswordHash, passwordHash), cancellationToken);
        if (changed == 0)
        {
            return false;
        }

        await db.Set<IntegrationGrant>().Where(grant => grant.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        // Keep the tracked copy in sync without issuing another update in the next SaveChanges.
        var password = db.Entry(user).Property(current => current.PasswordHash);
        password.CurrentValue = passwordHash;
        password.OriginalValue = passwordHash;
        password.IsModified = false;
        return true;
    }

    public async Task<IReadOnlyList<User>> ListActiveAsync(CancellationToken cancellationToken = default) =>
        await db.Set<User>().Where(u => u.DeletedAt == null).ToListAsync(cancellationToken);

    public Task SetLastActivityAsync(Guid id, DateTimeOffset at, CancellationToken cancellationToken = default) =>
        db.Set<User>()
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.LastActivityAt, at), cancellationToken);
}
