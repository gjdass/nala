using Nala.Core.Diapers;
using Nala.Core.Entries;

namespace Nala.Tests.Support;

public class FakeDiaperRepository : IDiaperRepository
{
    public List<Diaper> Diapers { get; } = [];

    /// <summary>Display names by user id, as the users table would give them.</summary>
    public Dictionary<Guid, string> Names { get; init; } = [];

    public Task AddAsync(Diaper diaper, CancellationToken cancellationToken = default)
    {
        Diapers.Add(diaper);
        return Task.CompletedTask;
    }

    public Task<Diaper?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Diapers.SingleOrDefault(d => d.Id == id));

    public Task<DiaperEntry?> GetEntryAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Diapers.Where(d => d.Id == id).Select(ToEntry).SingleOrDefault());

    public Task UpdateAsync(Diaper diaper, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DeleteAsync(Diaper diaper, CancellationToken cancellationToken = default)
    {
        Diapers.Remove(diaper);
        return Task.CompletedTask;
    }

    public int ListReads { get; private set; }

    public Task<IReadOnlyList<DiaperEntry>> ListAsync(Guid babyId, EntryCursor? after, int limit, CancellationToken cancellationToken = default, EntryRange<DateTimeOffset>? range = null)
    {
        ListReads++;
        return Task.FromResult<IReadOnlyList<DiaperEntry>>(Diapers
            .Where(d => d.BabyId == babyId)
            .Where(d => (range?.From is null || d.Time >= range.From) && (range?.To is null || d.Time < range.To))
            .Where(d => after is null || d.Time < after.StartTime || (d.Time == after.StartTime && d.Id.CompareTo(after.Id) < 0))
            .OrderByDescending(d => d.Time)
            .ThenByDescending(d => d.Id)
            .Take(limit)
            .Select(ToEntry)
            .ToList());
    }

    public Task<IReadOnlyList<Diaper>> ListInWindowAsync(Guid babyId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default, int? maxRows = null) =>
        Task.FromResult<IReadOnlyList<Diaper>>(Diapers.Where(d => d.BabyId == babyId && d.Time >= from && d.Time < to).Take(maxRows ?? int.MaxValue).ToList());

    private DiaperEntry ToEntry(Diaper diaper) =>
        new(diaper, new UserName(diaper.LoggedByUserId, Names[diaper.LoggedByUserId]), new UserName(diaper.UpdatedByUserId, Names[diaper.UpdatedByUserId]));
}
