using Nala.Core.Users;

namespace Nala.Tests.Support;

public class FakeUserRepository : IUserRepository
{
    public Dictionary<Guid, string> Names { get; } = [];

    public List<User> Users { get; } = [];

    /// <summary>Simulates a unique index violation (e.g. a concurrent setup) on the next save.</summary>
    public bool ConflictOnAdd { get; set; }

    public int Updates { get; private set; }

    public int ActivityWrites { get; private set; }

    public Task<bool> AnyAsync(CancellationToken cancellationToken = default) => Task.FromResult(Users.Count > 0);

    public Task AddAsync(User user, CancellationToken cancellationToken = default)
    {
        if (ConflictOnAdd)
        {
            throw new UserConflictException();
        }

        Users.Add(user);
        Names[user.Id] = user.DisplayName;
        return Task.CompletedTask;
    }

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Id == id));

    public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Email == email && u.DeletedAt is null));

    public Task UpdateAsync(User user, CancellationToken cancellationToken = default)
    {
        Updates++;
        Names[user.Id] = user.DisplayName;
        return Task.CompletedTask;
    }

    public async Task<bool> ReplacePasswordAsync(User user, string passwordHash, CancellationToken cancellationToken = default)
    {
        user.PasswordHash = passwordHash;
        await UpdateAsync(user, cancellationToken);
        return true;
    }

    public Task<IReadOnlyList<User>> ListActiveAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<User>>(Users.Where(u => u.DeletedAt is null).ToList());

    public Task SetLastActivityAsync(Guid id, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        ActivityWrites++;
        Users.Single(u => u.Id == id).LastActivityAt = at;
        return Task.CompletedTask;
    }
}
