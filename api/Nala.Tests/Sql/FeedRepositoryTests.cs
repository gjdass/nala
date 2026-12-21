using Microsoft.EntityFrameworkCore;
using Nala.Core.Babies;
using Nala.Core.Entries;
using Nala.Core.Feeds;
using Nala.Core.Users;
using Nala.Sql.Babies;
using Nala.Sql.Feeds;
using Nala.Sql.Users;
using Nala.Sql;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Sql;

[Category("Postgres")]
public class FeedRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);

    private Func<NalaDbContext> _db = null!;
    private Guid _familyId;
    private User _anna = null!;
    private User _ben = null!;
    private Baby _lea = null!;
    private Baby _tom = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = await TestDatabase.CreateAsync();
        _anna = NewUser("anna", "Anna");
        _ben = NewUser("ben", "Ben");
        await using var db = _db();
        var users = new UserRepository(db);
        await users.AddAsync(_anna);
        await users.AddAsync(_ben);
        _familyId = (await TestFamilies.SeedAsync(db, _anna, _ben)).Id;
        _lea = NewBaby("Lea");
        _tom = NewBaby("Tom");
        var babies = new BabyRepository(db);
        await babies.AddAsync(_lea);
        await babies.AddAsync(_tom);
    }

    private static User NewUser(string email, string name) => new()
    {
        Id = Guid.NewGuid(),
        Email = $"{email}@mail.com",
        DisplayName = name,
        PasswordHash = "hash",
        PreferredLanguage = "en",
        CreatedAt = Now,
    };

    private Baby NewBaby(string name) => new()
    {
        Id = Guid.NewGuid(),
        FamilyId = _familyId,
        Name = name,
        BirthDate = new DateOnly(2026, 9, 1),
        CreatedByUserId = _anna.Id,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    private async Task<Feed> AddAsync(
        Baby? baby = null, DateTimeOffset? startTime = null, MilkType milkType = MilkType.Formula, int amountMl = 120, Guid? id = null, User? by = null)
    {
        var feed = new Feed
        {
            Id = id ?? Guid.NewGuid(),
            BabyId = (baby ?? _lea).Id,
            Kind = FeedKind.Bottle,
            StartTime = startTime ?? Now,
            MilkType = milkType,
            AmountMl = amountMl,
            LoggedByUserId = (by ?? _anna).Id,
            UpdatedByUserId = (by ?? _anna).Id,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        await using var db = _db();
        await new FeedRepository(db).AddAsync(feed);
        return feed;
    }

    private async Task<Feed> AddSolidsAsync(DateTimeOffset startTime, MealType? mealType = MealType.Lunch, SolidsReaction? reaction = SolidsReaction.Liked)
    {
        var feed = new Feed
        {
            Id = Guid.NewGuid(),
            BabyId = _lea.Id,
            Kind = FeedKind.Solids,
            StartTime = startTime,
            MealType = mealType,
            Food = "Carrot purée",
            Reaction = reaction,
            LoggedByUserId = _anna.Id,
            UpdatedByUserId = _anna.Id,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        await using var db = _db();
        await new FeedRepository(db).AddAsync(feed);
        return feed;
    }

    private async Task<IReadOnlyList<FeedEntry>> ListAsync(Baby? baby = null, EntryCursor? after = null, int limit = 50, EntryRange<DateTimeOffset>? range = null)
    {
        await using var db = _db();
        return await new FeedRepository(db).ListAsync((baby ?? _lea).Id, after, limit, range: range);
    }

    [Test]
    public async Task BoundedHistoryFiltersBeforePaging()
    {
        await AddAsync(startTime: Now.AddHours(-1));
        var one = await AddAsync(startTime: Now);
        var two = await AddAsync(startTime: Now);
        await AddAsync(startTime: Now.AddHours(1));
        var range = new EntryRange<DateTimeOffset>(Now, Now.AddHours(1));

        var first = (await ListAsync(limit: 1, range: range)).Single();
        var second = (await ListAsync(after: new EntryCursor(first.Feed.StartTime, first.Feed.Id), range: range)).Single();

        Assert.That(new[] { first.Feed.Id, second.Feed.Id }, Is.EquivalentTo(new[] { one.Id, two.Id }));
    }

    [Test]
    public async Task Added_bottle_is_read_back_with_every_field_and_the_names()
    {
        var added = await AddAsync(milkType: MilkType.BreastMilk, amountMl: 90);
        await using (var db = _db())
        {
            var repository = new FeedRepository(db);
            var feed = (await repository.GetAsync(added.Id))!;
            feed.Notes = "sleepy";
            feed.UpdatedByUserId = _ben.Id;
            feed.UpdatedAt = Now.AddMinutes(1);
            await repository.UpdateAsync(feed);
        }

        await using var read = _db();
        var entry = (await new FeedRepository(read).GetEntryAsync(added.Id))!;

        Assert.Multiple(() =>
        {
            Assert.That(entry.Feed.Id, Is.EqualTo(added.Id));
            Assert.That(entry.Feed.BabyId, Is.EqualTo(_lea.Id));
            Assert.That(entry.Feed.Kind, Is.EqualTo(FeedKind.Bottle));
            Assert.That(entry.Feed.StartTime, Is.EqualTo(Now));
            Assert.That(entry.Feed.EndTime, Is.Null);
            Assert.That(entry.Feed.Notes, Is.EqualTo("sleepy"));
            Assert.That(entry.Feed.MilkType, Is.EqualTo(MilkType.BreastMilk));
            Assert.That(entry.Feed.AmountMl, Is.EqualTo(90));
            Assert.That(entry.Feed.CreatedAt, Is.EqualTo(Now));
            Assert.That(entry.Feed.UpdatedAt, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(entry.LoggedBy, Is.EqualTo(new UserName(_anna.Id, "Anna")));
            Assert.That(entry.UpdatedBy, Is.EqualTo(new UserName(_ben.Id, "Ben")));
        });
    }

    [Test]
    public async Task Added_solids_are_read_back_with_every_field()
    {
        var added = await AddSolidsAsync(startTime: Now, mealType: MealType.Breakfast, reaction: SolidsReaction.Disliked);

        await using var read = _db();
        var feed = (await new FeedRepository(read).GetEntryAsync(added.Id))!.Feed;

        Assert.Multiple(() =>
        {
            Assert.That(feed.Kind, Is.EqualTo(FeedKind.Solids));
            Assert.That(feed.MealType, Is.EqualTo(MealType.Breakfast));
            Assert.That(feed.Food, Is.EqualTo("Carrot purée"));
            Assert.That(feed.Reaction, Is.EqualTo(SolidsReaction.Disliked));
            Assert.That(feed.MilkType, Is.Null);
            Assert.That(feed.AmountMl, Is.Null);
        });
    }

    [Test]
    public async Task Solids_without_meal_type_or_reaction_are_read_back()
    {
        var added = await AddSolidsAsync(startTime: Now, mealType: null, reaction: null);

        await using var read = _db();
        var feed = (await new FeedRepository(read).GetAsync(added.Id))!;

        Assert.That(feed.MealType, Is.Null);
        Assert.That(feed.Reaction, Is.Null);
    }

    [Test]
    public async Task Unknown_feed_is_null()
    {
        await using var db = _db();
        var repository = new FeedRepository(db);

        Assert.That(await repository.GetAsync(Guid.NewGuid()), Is.Null);
        Assert.That(await repository.GetEntryAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task List_is_newest_first_and_only_for_that_baby()
    {
        var older = await AddAsync(startTime: Now.AddHours(-2));
        var newer = await AddAsync(startTime: Now.AddHours(-1));
        await AddAsync(_tom);

        var list = await ListAsync();

        Assert.That(list.Select(e => e.Feed.Id), Is.EqualTo(new[] { newer.Id, older.Id }));
    }

    [Test]
    public async Task Pages_continue_after_the_cursor_even_when_start_times_tie()
    {
        for (var i = 0; i < 5; i++)
        {
            await AddAsync(startTime: Now);
        }

        await AddAsync(startTime: Now.AddHours(-1));
        var all = await ListAsync();

        var first = await ListAsync(limit: 2);
        var second = await ListAsync(after: new EntryCursor(first[^1].Feed.StartTime, first[^1].Feed.Id), limit: 2);
        var rest = await ListAsync(after: new EntryCursor(second[^1].Feed.StartTime, second[^1].Feed.Id));

        Assert.That(
            first.Concat(second).Concat(rest).Select(e => e.Feed.Id),
            Is.EqualTo(all.Select(e => e.Feed.Id)));
        Assert.That(all, Has.Count.EqualTo(6));
    }

    [Test]
    public async Task Deleting_the_baby_deletes_its_feeds()
    {
        var kept = await AddAsync(_tom);
        await AddAsync();
        await using (var db = _db())
        {
            var babies = new BabyRepository(db);
            await babies.DeleteAsync((await babies.GetAsync(_lea.Id))!);
        }

        await using var read = _db();
        var repository = new FeedRepository(read);
        Assert.That(await ListAsync(_lea), Is.Empty);
        Assert.That(await repository.GetAsync(kept.Id), Is.Not.Null);
    }

    [Test]
    public async Task Feeds_of_a_deleted_account_keep_its_display_name()
    {
        var added = await AddAsync(by: _ben);
        await using (var db = _db())
        {
            var users = new UserRepository(db);
            var ben = (await users.GetByIdAsync(_ben.Id))!;
            ben.Email = null;
            ben.PasswordHash = null;
            ben.DeletedAt = Now;
            await users.UpdateAsync(ben);
        }

        var entry = (await ListAsync()).Single();

        Assert.That(entry.Feed.Id, Is.EqualTo(added.Id));
        Assert.That(entry.LoggedBy, Is.EqualTo(new UserName(_ben.Id, "Ben")));
    }

    [Test]
    public async Task Delete_removes_only_that_feed()
    {
        var removed = await AddAsync();
        var kept = await AddAsync();
        await using (var db = _db())
        {
            var repository = new FeedRepository(db);
            await repository.DeleteAsync((await repository.GetAsync(removed.Id))!);
        }

        Assert.That((await ListAsync()).Select(e => e.Feed.Id), Is.EqualTo(new[] { kept.Id }));
    }

    [Test]
    public async Task Bottle_defaults_come_from_that_baby_latest_bottles()
    {
        await AddAsync(startTime: Now.AddHours(-3), milkType: MilkType.BreastMilk, amountMl: 90);
        await AddAsync(startTime: Now.AddHours(-2), milkType: MilkType.Formula, amountMl: 120);
        await AddAsync(startTime: Now.AddHours(-1), milkType: MilkType.BreastMilk, amountMl: 100);
        await AddAsync(_tom, startTime: Now, milkType: MilkType.Formula, amountMl: 60);

        await using var db = _db();
        var defaults = await new FeedRepository(db).GetBottleDefaultsAsync(_lea.Id);

        Assert.That(defaults, Is.EqualTo(new BottleDefaults(MilkType.BreastMilk, 100, 120)));
    }

    [Test]
    public async Task Bottle_defaults_ignore_solids()
    {
        await AddAsync(startTime: Now.AddHours(-1), milkType: MilkType.Formula, amountMl: 120);
        await AddSolidsAsync(Now);

        await using var db = _db();

        Assert.That(await new FeedRepository(db).GetBottleDefaultsAsync(_lea.Id), Is.EqualTo(new BottleDefaults(MilkType.Formula, null, 120)));
    }

    [Test]
    public async Task Bottle_defaults_are_empty_without_a_bottle()
    {
        await using var db = _db();

        Assert.That(await new FeedRepository(db).GetBottleDefaultsAsync(_lea.Id), Is.EqualTo(new BottleDefaults(null, null, null)));
    }

    private async Task<Feed> AddBreastfeedAsync(
        DateTimeOffset startTime, DateTimeOffset? endTime, Baby? baby = null, params (BreastSide Side, int StartMinute, int? EndMinute)[] segments)
    {
        var id = Guid.NewGuid();
        var feed = new Feed
        {
            Id = id,
            BabyId = (baby ?? _lea).Id,
            Kind = FeedKind.Breastfeed,
            StartTime = startTime,
            EndTime = endTime,
            LoggedByUserId = _anna.Id,
            UpdatedByUserId = _anna.Id,
            CreatedAt = Now,
            UpdatedAt = Now,
            Segments = segments
                .Select(s => new BreastFeedSegment
                {
                    Id = Guid.NewGuid(),
                    FeedId = id,
                    Side = s.Side,
                    StartedAt = startTime.AddMinutes(s.StartMinute),
                    EndedAt = s.EndMinute is { } end ? startTime.AddMinutes(end) : null,
                })
                .ToList(),
        };
        await using var db = _db();
        await new FeedRepository(db).AddAsync(feed);
        return feed;
    }

    [Test]
    public async Task A_breastfeed_is_read_back_with_its_segments_in_order()
    {
        var added = await AddBreastfeedAsync(Now.AddMinutes(-20), null, null, (BreastSide.Left, 0, 5), (BreastSide.Right, 5, null));

        await using var read = _db();
        var repository = new FeedRepository(read);
        var entry = (await repository.GetEntryAsync(added.Id))!;
        var tracked = (await repository.GetAsync(added.Id))!;

        Assert.Multiple(() =>
        {
            Assert.That(entry.Feed.Kind, Is.EqualTo(FeedKind.Breastfeed));
            Assert.That(entry.Feed.EndTime, Is.Null);
            Assert.That(
                entry.Feed.Segments.Select(s => (s.Id, s.Side, s.StartedAt, s.EndedAt)),
                Is.EqualTo(added.Segments.Select(s => (s.Id, s.Side, s.StartedAt, s.EndedAt))));
            Assert.That(tracked.Segments.Select(s => s.Id), Is.EqualTo(added.Segments.Select(s => s.Id)));
        });
    }

    [Test]
    public async Task Segments_added_and_closed_on_a_loaded_feed_are_saved()
    {
        var added = await AddBreastfeedAsync(Now.AddMinutes(-20), null, null, (BreastSide.Left, 0, null));
        var newSegment = Guid.NewGuid();
        await using (var db = _db())
        {
            var repository = new FeedRepository(db);
            var feed = (await repository.GetAsync(added.Id))!;
            feed.Segments[0].EndedAt = Now.AddMinutes(-10);
            feed.Segments.Add(new BreastFeedSegment
            {
                Id = newSegment,
                FeedId = feed.Id,
                Side = BreastSide.Right,
                StartedAt = Now.AddMinutes(-10),
            });
            feed.EndTime = Now;
            await repository.UpdateAsync(feed);
        }

        await using var read = _db();
        var saved = (await new FeedRepository(read).GetEntryAsync(added.Id))!.Feed;

        Assert.Multiple(() =>
        {
            Assert.That(saved.EndTime, Is.EqualTo(Now));
            Assert.That(saved.Segments.Select(s => (s.Id, s.EndedAt)), Is.EqualTo(new (Guid, DateTimeOffset?)[]
            {
                (added.Segments[0].Id, Now.AddMinutes(-10)),
                (newSegment, null),
            }));
        });
    }

    [Test]
    public async Task Replaced_segments_of_a_loaded_feed_are_saved()
    {
        var added = await AddBreastfeedAsync(Now.AddMinutes(-20), null, null, (BreastSide.Left, 0, 5), (BreastSide.Right, 5, null));
        var start = Now.AddMinutes(-20);
        List<BreastFeedSegment> replacement = [];
        await using (var db = _db())
        {
            var repository = new FeedRepository(db);
            var feed = (await repository.GetAsync(added.Id))!;
            replacement = Breastfeed.SyntheticSegments(feed.Id, start, TimeSpan.FromMinutes(3), TimeSpan.Zero, BreastSide.Left);
            feed.Segments.Clear();
            feed.Segments.AddRange(replacement);
            feed.EndTime = start.AddMinutes(3);
            await repository.UpdateAsync(feed);
        }

        await using var read = _db();
        var saved = (await new FeedRepository(read).GetEntryAsync(added.Id))!.Feed;
        var stored = await read.Set<BreastFeedSegment>().CountAsync(s => s.FeedId == added.Id);

        Assert.Multiple(() =>
        {
            Assert.That(saved.Segments.Select(s => (s.Id, s.Side, s.StartedAt, s.EndedAt)), Is.EqualTo(new (Guid, BreastSide, DateTimeOffset, DateTimeOffset?)[]
            {
                (replacement[0].Id, BreastSide.Left, start, start.AddMinutes(3)),
            }));
            Assert.That(stored, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Replacing_the_open_segment_of_a_live_feed_with_a_new_open_one_is_saved()
    {
        var added = await AddBreastfeedAsync(Now.AddMinutes(-20), null, null, (BreastSide.Left, 0, null));
        var start = Now.AddMinutes(-15);
        List<BreastFeedSegment> replacement = [];
        await using (var db = _db())
        {
            var repository = new FeedRepository(db);
            var feed = (await repository.GetAsync(added.Id))!;
            replacement = Breastfeed.LiveSyntheticSegments(feed.Id, start, TimeSpan.FromMinutes(2), BreastSide.Left);
            feed.StartTime = start;
            feed.Segments.Clear();
            feed.Segments.AddRange(replacement);
            await repository.UpdateAsync(feed);
        }

        await using var read = _db();
        var saved = (await new FeedRepository(read).GetEntryAsync(added.Id))!.Feed;

        Assert.That(saved.Segments.Select(s => (s.Id, s.Side, s.StartedAt, s.EndedAt)), Is.EqualTo(new (Guid, BreastSide, DateTimeOffset, DateTimeOffset?)[]
        {
            (replacement[0].Id, BreastSide.Right, start, start.AddMinutes(2)),
            (replacement[1].Id, BreastSide.Left, start.AddMinutes(2), null),
        }));
    }

    [Test]
    public void A_feed_cannot_have_two_open_segments()
    {
        Assert.That(
            async () => await AddBreastfeedAsync(Now.AddMinutes(-20), null, null, (BreastSide.Left, 0, null), (BreastSide.Right, 5, null)),
            Throws.InstanceOf<Microsoft.EntityFrameworkCore.DbUpdateException>());
    }

    [Test]
    public async Task The_in_progress_breastfeed_is_the_one_of_that_baby_without_an_end()
    {
        await AddBreastfeedAsync(Now.AddHours(-2), Now.AddHours(-1.5), null, (BreastSide.Left, 0, 5));
        await AddBreastfeedAsync(Now.AddMinutes(-5), null, _tom, (BreastSide.Left, 0, null));
        var current = await AddBreastfeedAsync(Now.AddMinutes(-10), null, null, (BreastSide.Right, 0, null));

        await using var db = _db();
        var repository = new FeedRepository(db);

        Assert.That((await repository.GetInProgressBreastfeedAsync(_lea.Id))?.Feed.Id, Is.EqualTo(current.Id));
        Assert.That((await repository.GetInProgressBreastfeedAsync(_tom.Id))?.Feed.Segments, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task With_two_in_progress_breastfeeds_the_oldest_is_the_one_in_progress()
    {
        await AddBreastfeedAsync(Now.AddMinutes(-5), null, null, (BreastSide.Left, 0, null));
        var oldest = await AddBreastfeedAsync(Now.AddMinutes(-40), null, null, (BreastSide.Right, 0, null));

        await using var db = _db();

        Assert.That((await new FeedRepository(db).GetInProgressBreastfeedAsync(_lea.Id))?.Feed.Id, Is.EqualTo(oldest.Id));
    }

    [Test]
    public async Task The_in_progress_breastfeeds_of_the_given_babies_are_listed_oldest_first()
    {
        await AddBreastfeedAsync(Now.AddHours(-2), Now.AddHours(-1.5), null, (BreastSide.Left, 0, 5));
        await AddAsync(startTime: Now.AddMinutes(-30));
        var tom = await AddBreastfeedAsync(Now.AddMinutes(-5), null, _tom, (BreastSide.Left, 0, null));
        var lea = await AddBreastfeedAsync(Now.AddMinutes(-10), null, null, (BreastSide.Right, 0, 2), (BreastSide.Left, 2, null));

        await using var db = _db();
        var entries = await new FeedRepository(db).ListInProgressBreastfeedsAsync([_lea.Id, _tom.Id]);

        Assert.Multiple(() =>
        {
            Assert.That(entries.Select(e => e.Feed.Id), Is.EqualTo(new[] { lea.Id, tom.Id }));
            Assert.That(entries[0].Feed.Segments.Select(s => s.Side), Is.EqualTo(new[] { BreastSide.Right, BreastSide.Left }));
            Assert.That(entries[0].LoggedBy.DisplayName, Is.EqualTo("Anna"));
        });
    }

    [Test]
    public async Task In_progress_breastfeeds_of_other_babies_are_left_out()
    {
        await AddBreastfeedAsync(Now.AddMinutes(-5), null, _tom, (BreastSide.Left, 0, null));
        var lea = await AddBreastfeedAsync(Now.AddMinutes(-10), null, null, (BreastSide.Right, 0, null));

        await using var db = _db();
        var entries = await new FeedRepository(db).ListInProgressBreastfeedsAsync([_lea.Id]);

        Assert.That(entries.Select(e => e.Feed.Id), Is.EqualTo(new[] { lea.Id }));
    }

    [Test]
    public async Task No_breastfeed_is_in_progress_without_one()
    {
        await AddBreastfeedAsync(Now.AddHours(-2), Now.AddHours(-1.5), null, (BreastSide.Left, 0, 5));

        await using var db = _db();

        Assert.That(await new FeedRepository(db).GetInProgressBreastfeedAsync(_lea.Id), Is.Null);
    }

    [Test]
    public async Task The_last_side_is_the_ended_on_side_of_the_latest_saved_breastfeed()
    {
        await AddBreastfeedAsync(Now.AddHours(-3), Now.AddHours(-2.5), null, (BreastSide.Left, 0, 5));
        await AddBreastfeedAsync(Now.AddHours(-2), Now.AddHours(-1.5), null, (BreastSide.Left, 0, 5), (BreastSide.Right, 5, 10));
        await AddBreastfeedAsync(Now.AddMinutes(-10), null, null, (BreastSide.Left, 0, null));
        await AddBreastfeedAsync(Now.AddMinutes(-5), Now, _tom, (BreastSide.Left, 0, 5));

        await using var db = _db();
        var repository = new FeedRepository(db);

        Assert.That(await repository.GetLastBreastSideAsync(_lea.Id), Is.EqualTo(BreastSide.Right));
        Assert.That(await repository.GetLastBreastSideAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task The_list_includes_the_live_breastfeed_from_its_first_start()
    {
        var saved = await AddBreastfeedAsync(Now.AddHours(-2), Now.AddHours(-1.5), null, (BreastSide.Left, 0, 5));
        var live = await AddBreastfeedAsync(Now.AddMinutes(-10), null, null, (BreastSide.Left, 0, null));
        var bottle = await AddAsync(startTime: Now.AddMinutes(-20));

        var list = await ListAsync();

        Assert.That(list.Select(e => e.Feed.Id), Is.EqualTo(new[] { live.Id, bottle.Id, saved.Id }));
        Assert.That(list[0].Feed.Segments.Single().EndedAt, Is.Null);
    }

    [Test]
    public async Task Deleting_a_breastfeed_deletes_its_segments()
    {
        var added = await AddBreastfeedAsync(Now.AddMinutes(-10), null, null, (BreastSide.Left, 0, null));
        await using (var db = _db())
        {
            var babies = new BabyRepository(db);
            await babies.DeleteAsync((await babies.GetAsync(_lea.Id))!);
        }

        await using var read = _db();
        Assert.That(await read.Set<BreastFeedSegment>().CountAsync(s => s.FeedId == added.Id), Is.Zero);
    }

    [Test]
    public async Task Trends_list_the_feeds_starting_in_the_window_and_the_breastfeeds_reaching_into_the_range()
    {
        var from = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(7);
        var startingFrom = from.AddHours(-8);
        var bottle = await AddAsync(startTime: from.AddHours(5));
        var lookback = await AddAsync(startTime: from.AddHours(-3));
        await AddAsync(startTime: from.AddHours(-9));
        await AddAsync(startTime: to);
        await AddAsync(_tom, startTime: from.AddHours(5));
        var acrossFrom = await AddBreastfeedAsync(from.AddHours(-10), from.AddMinutes(5), null, (BreastSide.Left, 0, 605));
        var live = await AddBreastfeedAsync(from.AddHours(-12), null, null, (BreastSide.Right, 0, null));
        await AddBreastfeedAsync(from.AddHours(-10), from.AddHours(-9), null, (BreastSide.Left, 0, 60));

        await using var db = _db();
        var feeds = await new FeedRepository(db).ListForTrendsAsync(_lea.Id, startingFrom, from, to);

        Assert.That(feeds.Select(f => f.Id), Is.EquivalentTo(new[] { bottle.Id, lookback.Id, acrossFrom.Id, live.Id }));
        Assert.That(feeds.Single(f => f.Id == acrossFrom.Id).Segments.Select(s => s.EndedAt), Is.EqualTo(new DateTimeOffset?[] { from.AddMinutes(5) }));
    }
}
