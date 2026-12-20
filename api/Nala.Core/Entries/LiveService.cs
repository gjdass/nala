using Nala.Core.Families;
using Nala.Core.Feeds;
using Nala.Core.Pumps;
using Nala.Core.Sleeps;
using Nala.Core.Users;

namespace Nala.Core.Entries;

public sealed record LiveEntries(IReadOnlyList<FeedEntry> Feeds, IReadOnlyList<SleepEntry> Sleeps, IReadOnlyList<PumpEntry> Pumps);

public sealed class LiveService(FamilyAccess access, IFeedRepository feeds, ISleepRepository sleeps, IPumpRepository pumps)
{
    public async Task<LiveEntries> ListAsync(User user, CancellationToken cancellationToken = default)
    {
        var babyIds = await access.BabyIdsAsync(user, cancellationToken);
        if (babyIds.Count == 0)
        {
            return new LiveEntries([], [], []);
        }

        // The three repositories share a context. Read each section in sequence.
        return new LiveEntries(
            await feeds.ListInProgressBreastfeedsAsync(babyIds, cancellationToken),
            await sleeps.ListLiveAsync(babyIds, cancellationToken),
            await pumps.ListLiveAsync(babyIds, cancellationToken));
    }
}
