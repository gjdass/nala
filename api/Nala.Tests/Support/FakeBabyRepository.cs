using Nala.Core.Babies;

namespace Nala.Tests.Support;

public class FakeBabyRepository(FakeFamilyRepository families) : IBabyRepository
{
    public List<Baby> Babies { get; } = [];

    public Task AddAsync(Baby baby, CancellationToken cancellationToken = default)
    {
        Babies.Add(baby);
        return Task.CompletedTask;
    }

    private int _babyReads;
    public int AccessReads => _babyReads + families.RoleReads;
    public int IdReads { get; private set; }
    public bool FailIdLookup { get; set; }

    private IEnumerable<Baby> ForUser(Guid userId) =>
        Babies.Where(b => families.Memberships.Any(m => m.FamilyId == b.FamilyId && m.UserId == userId));

    public Task<IReadOnlyList<Baby>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Baby>>(ForUser(userId)
            .OrderBy(b => b.BirthDate)
            .ThenBy(b => b.CreatedAt)
            .ToList());

    public Task<IReadOnlyList<Guid>> ListIdsForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        IdReads++;
        if (FailIdLookup)
        {
            throw new InvalidOperationException("Baby lookup failed");
        }

        return Task.FromResult<IReadOnlyList<Guid>>(ForUser(userId).Select(b => b.Id).ToList());
    }

    public Task<bool> IsAccessibleAsync(Guid userId, Guid babyId, CancellationToken cancellationToken = default)
    {
        _babyReads++;
        return Task.FromResult(ForUser(userId).Any(b => b.Id == babyId));
    }

    public Task<Baby?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        _babyReads++;
        return Task.FromResult(Babies.SingleOrDefault(b => b.Id == id));
    }

    public Task UpdateAsync(Baby baby, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DeleteAsync(Baby baby, CancellationToken cancellationToken = default)
    {
        Babies.Remove(baby);
        return Task.CompletedTask;
    }
}
