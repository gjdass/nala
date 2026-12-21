using Nala.Core.Babies;
using Nala.Core.Entries;
using Nala.Core.Families;
using Nala.Core.Feeds;
using Nala.Core.Pumps;
using Nala.Core.Sleeps;
using Nala.Core.Users;
using Nala.Tests.Support;

namespace Nala.Tests.Core;

[Category("Unit")]
public class FamilyAccessTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 27, 20, 0, 0, TimeSpan.Zero);

    private FakeFamilyRepository _families = null!;
    private FakeBabyRepository _babies = null!;
    private FamilyAccess _access = null!;
    private User _anna = null!;
    private User _ben = null!;
    private User _carl = null!;
    private Family _martins = null!;
    private Family _others = null!;

    [SetUp]
    public void SetUp()
    {
        _families = new FakeFamilyRepository();
        _babies = new FakeBabyRepository(_families);
        _access = new FamilyAccess(_families, _babies);
        _anna = NewUser("Anna");
        _ben = NewUser("Ben");
        _carl = NewUser("Carl");
        _martins = _families.Seed("Martins", Now, _anna, _ben);
        _others = _families.Seed("Others", Now, _carl);
    }

    private static User NewUser(string name) => new()
    {
        Id = Guid.NewGuid(),
        Email = $"{name.ToLowerInvariant()}@mail.com",
        DisplayName = name,
        PreferredLanguage = "en",
    };

    private Baby AddBaby(Family family)
    {
        var baby = new Baby { Id = Guid.NewGuid(), FamilyId = family.Id, Name = "Lea", BirthDate = new DateOnly(2026, 9, 1) };
        _babies.Babies.Add(baby);
        return baby;
    }

    [Test]
    public async Task RoleIn_returns_the_callers_role()
    {
        Assert.Multiple(async () =>
        {
            Assert.That(await _access.RoleInAsync(_anna, _martins.Id), Is.EqualTo(FamilyRole.Admin));
            Assert.That(await _access.RoleInAsync(_ben, _martins.Id), Is.EqualTo(FamilyRole.Member));
        });
    }

    [Test]
    public async Task RoleIn_is_null_outside_the_callers_families()
    {
        Assert.Multiple(async () =>
        {
            Assert.That(await _access.RoleInAsync(_anna, _others.Id), Is.Null);
            Assert.That(await _access.RoleInAsync(_anna, Guid.NewGuid()), Is.Null);
        });
    }

    [Test]
    public async Task ForBaby_returns_the_baby_and_the_callers_role()
    {
        var lea = AddBaby(_martins);

        var access = await _access.ForBabyAsync(_ben, lea.Id);

        Assert.That(access, Is.EqualTo(new BabyAccess(lea, FamilyRole.Member)));
    }

    [Test]
    public async Task ForBaby_is_null_for_another_familys_baby_as_for_an_unknown_one()
    {
        var zoe = AddBaby(_others);

        Assert.Multiple(async () =>
        {
            Assert.That(await _access.ForBabyAsync(_anna, zoe.Id), Is.Null);
            Assert.That(await _access.ForBabyAsync(_anna, Guid.NewGuid()), Is.Null);
        });
    }

    [Test]
    public async Task ReachesBaby_only_for_the_babies_of_the_callers_families()
    {
        var lea = AddBaby(_martins);
        var max = AddBaby(_others);

        Assert.That(await _access.ReachesBabyAsync(_ben, lea.Id), Is.True);
        Assert.That(await _access.ReachesBabyAsync(_ben, max.Id), Is.False);
        Assert.That(await _access.ReachesBabyAsync(_ben, Guid.NewGuid()), Is.False);

        await _families.RemoveMemberAsync(_martins.Id, _ben.Id, Now);
        Assert.That(await _access.ReachesBabyAsync(_ben, lea.Id), Is.False);
    }

    [Test]
    public async Task BabyIds_are_the_babies_of_the_callers_families()
    {
        var lea = AddBaby(_martins);
        AddBaby(_others);
        var tom = AddBaby(_families.Seed("Grandparents", Now, _carl, _anna));

        Assert.That(await _access.BabyIdsAsync(_anna), Is.EquivalentTo(new[] { lea.Id, tom.Id }));
        Assert.That(await _access.BabyIdsAsync(_ben), Is.EqualTo(new[] { lea.Id }));
    }

    [Test]
    public async Task Live_poll_shares_one_lookup_across_timers_and_rechecks_membership()
    {
        var feeds = new FakeFeedRepository();
        var sleeps = new FakeSleepRepository();
        var pumps = new FakePumpRepository();
        var clock = new FixedTimeProvider(Now);
        var feedService = new FeedService(feeds, _access, clock);
        var sleepService = new SleepService(sleeps, _access, clock);
        var pumpService = new PumpService(pumps, _access, clock);
        async Task StartTimers(User user, Baby baby, DateTimeOffset at)
        {
            feeds.Names[user.Id] = sleeps.Names[user.Id] = pumps.Names[user.Id] = user.DisplayName;
            await feedService.StartSideAsync(user, Guid.NewGuid(), baby.Id, Guid.NewGuid(), "left", at);
            await sleepService.StartAsync(user, Guid.NewGuid(), baby.Id, at);
            await pumpService.StartAsync(user, Guid.NewGuid(), baby.Id, at);
        }

        var lea = AddBaby(_martins);
        var second = _families.Seed("Grandparents", Now, _carl, _anna);
        var tom = AddBaby(second);
        await StartTimers(_anna, lea, Now);
        await StartTimers(_carl, tom, Now.AddMinutes(-5));
        await StartTimers(_carl, AddBaby(_others), Now);

        var service = new LiveService(_access, feeds, sleeps, pumps);
        var live = await service.ListAsync(_anna);
        var expected = new[] { tom.Id, lea.Id };
        Assert.That(live.Feeds.Select(e => e.Feed.BabyId), Is.EqualTo(expected));
        Assert.That(live.Feeds.First().Feed.Segments, Has.Count.EqualTo(1));
        Assert.That(live.Sleeps.Select(e => e.Sleep.BabyId), Is.EqualTo(expected));
        Assert.That(live.Pumps.Select(e => e.Pump.BabyId), Is.EqualTo(expected));
        Assert.That((_babies.IdReads, feeds.LiveReads, sleeps.LiveReads, pumps.LiveReads), Is.EqualTo((1, 1, 1, 1)));

        await _families.RemoveMemberAsync(second.Id, _anna.Id, Now);
        await feedService.StopSideAsync(_anna, live.Feeds.Last().Feed.Id, Now.AddMinutes(1));
        await sleepService.StopAsync(_anna, live.Sleeps.Last().Sleep.Id, Now.AddMinutes(1));
        await pumpService.StopAsync(_anna, live.Pumps.Last().Pump.Id, Now.AddMinutes(1));

        var next = await service.ListAsync(_anna);
        Assert.That(next.Feeds, Is.Empty);
        Assert.That(next.Sleeps, Is.Empty);
        Assert.That(next.Pumps, Is.Empty);
    }

    [Test]
    public async Task Failed_lookup_reads_no_timers_and_the_next_poll_can_recover()
    {
        var feeds = new FakeFeedRepository();
        var sleeps = new FakeSleepRepository();
        var pumps = new FakePumpRepository();
        var service = new LiveService(_access, feeds, sleeps, pumps);

        var baby = AddBaby(_martins);
        sleeps.Names[_anna.Id] = _anna.DisplayName;
        var id = Guid.NewGuid();
        await new SleepService(sleeps, _access, new FixedTimeProvider(Now)).StartAsync(_anna, id, baby.Id, Now);

        _babies.FailIdLookup = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ListAsync(_anna));
        Assert.That((feeds.LiveReads, sleeps.LiveReads, pumps.LiveReads), Is.EqualTo((0, 0, 0)));

        _babies.FailIdLookup = false;
        var recovered = await service.ListAsync(_anna);
        Assert.That(recovered.Sleeps.Single().Sleep.Id, Is.EqualTo(id));

        var live = await service.ListAsync(_carl);
        Assert.That(live.Feeds, Is.Empty);
        Assert.That(live.Sleeps, Is.Empty);
        Assert.That(live.Pumps, Is.Empty);
        Assert.That((_babies.IdReads, feeds.LiveReads, sleeps.LiveReads, pumps.LiveReads), Is.EqualTo((3, 1, 1, 1)));
    }
}
