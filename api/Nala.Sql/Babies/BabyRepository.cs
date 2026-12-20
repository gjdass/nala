using Microsoft.EntityFrameworkCore;
using Nala.Core.Babies;
using Nala.Core.Families;

namespace Nala.Sql.Babies;

public class BabyRepository(NalaDbContext db) : IBabyRepository
{
    public async Task AddAsync(Baby baby, CancellationToken cancellationToken = default)
    {
        db.Set<Baby>().Add(baby);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Baby>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await ForUser(userId)
            .AsNoTracking()
            .OrderBy(b => b.BirthDate)
            .ThenBy(b => b.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListIdsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await ForUser(userId).Select(b => b.Id).ToListAsync(cancellationToken);

    public Task<bool> IsAccessibleAsync(Guid userId, Guid babyId, CancellationToken cancellationToken = default) =>
        ForUser(userId).AnyAsync(b => b.Id == babyId, cancellationToken);

    private IQueryable<Baby> ForUser(Guid userId) =>
        db.Set<Baby>().Where(b => db.Set<Membership>().Any(m => m.FamilyId == b.FamilyId && m.UserId == userId));

    public Task<Baby?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Set<Baby>().SingleOrDefaultAsync(b => b.Id == id, cancellationToken);

    public async Task UpdateAsync(Baby baby, CancellationToken cancellationToken = default)
    {
        db.Set<Baby>().Update(baby);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Baby baby, CancellationToken cancellationToken = default)
    {
        db.Set<Baby>().Remove(baby);
        await db.SaveChangesAsync(cancellationToken);
    }
}
