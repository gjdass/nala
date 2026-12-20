using Nala.Core.Babies;
using Nala.Core.Entries;
using Nala.Core.Families;
using Nala.Core.Feeds;
using Nala.Core.Users;
using Nala.Tests.Support;

namespace Nala.Tests.Core;

[Category("Unit")]
public class FeedServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);

    private FakeFeedRepository _feeds = null!;
    private FakeFamilyRepository _families = null!;
    private FakeBabyRepository _babies = null!;
    private FixedTimeProvider _time = null!;
    private FeedService _service = null!;
    private User _anna = null!;
    private User _ben = null!;
    private User _carl = null!;
    private Baby _lea = null!;
    private Baby _max = null!;

    [SetUp]
    public void SetUp()
    {
        _feeds = new FakeFeedRepository();
        _families = new FakeFamilyRepository();
        _babies = new FakeBabyRepository(_families);
        _time = new FixedTimeProvider(Now);
        _service = new FeedService(_feeds, new FamilyAccess(_families, _babies), _time);
        _anna = NewUser("Anna");
        _ben = NewUser("Ben");
        _carl = NewUser("Carl");
        var martins = _families.Seed("Martins", Now, _anna, _ben);
        var others = _families.Seed("Others", Now, _carl);
        _lea = new Baby { Id = Guid.NewGuid(), FamilyId = martins.Id, Name = "Lea", BirthDate = new DateOnly(2026, 9, 1), CreatedAt = Now };
        _max = new Baby { Id = Guid.NewGuid(), FamilyId = others.Id, Name = "Max", BirthDate = new DateOnly(2026, 9, 1), CreatedAt = Now };
        _babies.Babies.Add(_lea);
        _babies.Babies.Add(_max);
    }

    private User NewUser(string name)
    {
        var user = new User { Id = Guid.NewGuid(), DisplayName = name, PreferredLanguage = "en" };
        _feeds.Names[user.Id] = name;
        return user;
    }

    private static FeedInput Bottle(string milkType = "formula", decimal amountMl = 120, DateTimeOffset? startTime = null, string? notes = null) =>
        new("bottle", startTime ?? Now.AddMinutes(-10), notes, milkType, amountMl);

    private static FeedInput Solids(string food = "Carrot purée", string? mealType = "lunch", string? reaction = "liked", string? notes = null) =>
        new("solids", Now.AddMinutes(-10), notes, null, null, mealType, food, reaction);

    private async Task<FeedEntry> CreateAsync(User actor, FeedInput input, Guid? id = null) =>
        ((CreateFeedResult.Created)await _service.CreateAsync(actor, id ?? Guid.NewGuid(), _lea.Id, input)).Entry;

    [Test]
    public async Task Creating_a_bottle_stores_it_with_who_logged_it()
    {
        var id = Guid.NewGuid();

        var entry = await CreateAsync(_anna, Bottle("breastMilk", 90, notes: " sleepy "), id);

        var feed = _feeds.Feeds.Single();
        Assert.Multiple(() =>
        {
            Assert.That(entry.Feed, Is.SameAs(feed));
            Assert.That(feed.Id, Is.EqualTo(id));
            Assert.That(feed.BabyId, Is.EqualTo(_lea.Id));
            Assert.That(feed.Kind, Is.EqualTo(FeedKind.Bottle));
            Assert.That(feed.StartTime, Is.EqualTo(Now.AddMinutes(-10)));
            Assert.That(feed.EndTime, Is.Null);
            Assert.That(feed.Notes, Is.EqualTo("sleepy"));
            Assert.That(feed.MilkType, Is.EqualTo(MilkType.BreastMilk));
            Assert.That(feed.AmountMl, Is.EqualTo(90));
            Assert.That(feed.LoggedByUserId, Is.EqualTo(_anna.Id));
            Assert.That(feed.UpdatedByUserId, Is.EqualTo(_anna.Id));
            Assert.That(feed.CreatedAt, Is.EqualTo(Now));
            Assert.That(feed.UpdatedAt, Is.EqualTo(Now));
            Assert.That(entry.LoggedBy, Is.EqualTo(new UserName(_anna.Id, "Anna")));
            Assert.That(entry.UpdatedBy, Is.EqualTo(new UserName(_anna.Id, "Anna")));
        });
    }

    [Test]
    public async Task Creating_solids_stores_the_meal_type_food_and_reaction()
    {
        var entry = await CreateAsync(_anna, Solids(" Carrot purée\nand pear ", "lunch", "allergicReaction", "rash"));

        var feed = entry.Feed;
        Assert.Multiple(() =>
        {
            Assert.That(feed.Kind, Is.EqualTo(FeedKind.Solids));
            Assert.That(feed.MealType, Is.EqualTo(MealType.Lunch));
            Assert.That(feed.Food, Is.EqualTo("Carrot purée\nand pear"));
            Assert.That(feed.Reaction, Is.EqualTo(SolidsReaction.AllergicReaction));
            Assert.That(feed.Notes, Is.EqualTo("rash"));
            Assert.That(feed.MilkType, Is.Null);
            Assert.That(feed.AmountMl, Is.Null);
        });
    }

    [Test]
    public async Task Editing_solids_replaces_its_fields_and_can_clear_the_optional_ones()
    {
        var created = await CreateAsync(_anna, Solids());

        var result = await _service.UpdateAsync(_ben, created.Feed.Id, Solids("Banana", mealType: null, reaction: null) with { Kind = null });

        var feed = ((UpdateFeedResult.Updated)result).Entry.Feed;
        Assert.Multiple(() =>
        {
            Assert.That(feed.Kind, Is.EqualTo(FeedKind.Solids));
            Assert.That(feed.Food, Is.EqualTo("Banana"));
            Assert.That(feed.MealType, Is.Null);
            Assert.That(feed.Reaction, Is.Null);
            Assert.That(feed.UpdatedByUserId, Is.EqualTo(_ben.Id));
        });
    }

    [Test]
    public async Task Creating_for_an_unknown_baby_is_refused()
    {
        var result = await _service.CreateAsync(_anna, Guid.NewGuid(), Guid.NewGuid(), Bottle());

        Assert.That(result, Is.InstanceOf<CreateFeedResult.BabyNotFound>());
        Assert.That(_feeds.Feeds, Is.Empty);
    }

    [Test]
    public async Task Invalid_input_saves_nothing()
    {
        var result = await _service.CreateAsync(_anna, Guid.NewGuid(), _lea.Id, Bottle(amountMl: 0));

        Assert.That(((CreateFeedResult.Invalid)result).Errors, Is.EqualTo(new Dictionary<string, string> { ["amountMl"] = "outOfRange" }));
        Assert.That(_feeds.Feeds, Is.Empty);
    }

    [Test]
    public async Task Resending_a_feed_with_the_same_id_returns_the_stored_one_unchanged()
    {
        var id = Guid.NewGuid();
        await CreateAsync(_anna, Bottle(amountMl: 90), id);
        _time.Now = Now.AddMinutes(5);

        var result = await _service.CreateAsync(_ben, id, _lea.Id, Bottle(amountMl: 150));

        var entry = ((CreateFeedResult.AlreadyExists)result).Entry;
        Assert.That(_feeds.Feeds, Has.Count.EqualTo(1));
        Assert.That(entry.Feed.AmountMl, Is.EqualTo(90));
        Assert.That(entry.Feed.UpdatedByUserId, Is.EqualTo(_anna.Id));
        Assert.That(entry.Feed.UpdatedAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task Any_member_can_edit_a_feed_and_the_edit_records_who_and_when()
    {
        var created = await CreateAsync(_anna, Bottle(amountMl: 90));
        _time.Now = Now.AddMinutes(5);

        var result = await _service.UpdateAsync(_ben, created.Feed.Id, Bottle("breastMilk", 110, Now.AddMinutes(-20), "more"));

        var entry = ((UpdateFeedResult.Updated)result).Entry;
        Assert.Multiple(() =>
        {
            Assert.That(entry.Feed.AmountMl, Is.EqualTo(110));
            Assert.That(entry.Feed.MilkType, Is.EqualTo(MilkType.BreastMilk));
            Assert.That(entry.Feed.StartTime, Is.EqualTo(Now.AddMinutes(-20)));
            Assert.That(entry.Feed.Notes, Is.EqualTo("more"));
            Assert.That(entry.Feed.UpdatedByUserId, Is.EqualTo(_ben.Id));
            Assert.That(entry.Feed.UpdatedAt, Is.EqualTo(Now.AddMinutes(5)));
            Assert.That(entry.Feed.LoggedByUserId, Is.EqualTo(_anna.Id));
            Assert.That(entry.Feed.CreatedAt, Is.EqualTo(Now));
            Assert.That(entry.LoggedBy.DisplayName, Is.EqualTo("Anna"));
            Assert.That(entry.UpdatedBy.DisplayName, Is.EqualTo("Ben"));
        });
    }

    [Test]
    public async Task Editing_keeps_the_kind_whatever_the_client_sends()
    {
        var created = await CreateAsync(_anna, Bottle());

        var result = await _service.UpdateAsync(_ben, created.Feed.Id, Bottle() with { Kind = null });

        Assert.That(result, Is.InstanceOf<UpdateFeedResult.Updated>());
        Assert.That(created.Feed.Kind, Is.EqualTo(FeedKind.Bottle));
    }

    [Test]
    public async Task Invalid_edit_changes_nothing()
    {
        var created = await CreateAsync(_anna, Bottle(amountMl: 90));

        var result = await _service.UpdateAsync(_ben, created.Feed.Id, Bottle(amountMl: 501));

        Assert.That(((UpdateFeedResult.Invalid)result).Errors, Is.EqualTo(new Dictionary<string, string> { ["amountMl"] = "outOfRange" }));
        Assert.That(created.Feed.AmountMl, Is.EqualTo(90));
        Assert.That(created.Feed.UpdatedByUserId, Is.EqualTo(_anna.Id));
    }

    [Test]
    public async Task Editing_an_unknown_feed_is_not_found() =>
        Assert.That(await _service.UpdateAsync(_ben, Guid.NewGuid(), Bottle()), Is.InstanceOf<UpdateFeedResult.NotFound>());

    [Test]
    public async Task Any_member_can_delete_a_feed()
    {
        var created = await CreateAsync(_anna, Bottle());

        Assert.That(await _service.DeleteAsync(_anna, created.Feed.Id), Is.InstanceOf<DeleteFeedResult.Deleted>());
        Assert.That(_feeds.Feeds, Is.Empty);
    }

    [Test]
    public async Task Deleting_an_unknown_feed_is_not_found() =>
        Assert.That(await _service.DeleteAsync(_anna, Guid.NewGuid()), Is.InstanceOf<DeleteFeedResult.NotFound>());

    [Test]
    public async Task Getting_a_feed_returns_it_with_who_logged_it()
    {
        var created = await CreateAsync(_anna, Bottle());

        var entry = await _service.GetAsync(_anna, created.Feed.Id);

        Assert.That(entry?.Feed.Id, Is.EqualTo(created.Feed.Id));
        Assert.That(entry?.LoggedBy.DisplayName, Is.EqualTo("Anna"));
    }

    [Test]
    public async Task Getting_an_unknown_feed_gives_nothing() =>
        Assert.That(await _service.GetAsync(_anna, Guid.NewGuid()), Is.Null);

    [Test]
    public async Task Listing_pages_newest_first_with_a_cursor()
    {
        for (var i = 0; i < 5; i++)
        {
            await CreateAsync(_anna, Bottle(startTime: Now.AddHours(-i)));
        }

        var accessReads = _babies.AccessReads;
        var first = (ListFeedsResult.Page)await _service.ListAsync(_anna, _lea.Id, null, 2);
        Assert.That(_babies.AccessReads - accessReads, Is.EqualTo(1));
        Assert.That(_feeds.ListReads, Is.EqualTo(1));
        var second = (ListFeedsResult.Page)await _service.ListAsync(_anna, _lea.Id, first.Next, 2);
        var last = (ListFeedsResult.Page)await _service.ListAsync(_anna, _lea.Id, second.Next, 2);

        Assert.That(first.Entries.Select(e => e.Feed.StartTime), Is.EqualTo(new[] { Now, Now.AddHours(-1) }));
        Assert.That(second.Entries.Select(e => e.Feed.StartTime), Is.EqualTo(new[] { Now.AddHours(-2), Now.AddHours(-3) }));
        Assert.That(last.Entries.Select(e => e.Feed.StartTime), Is.EqualTo(new[] { Now.AddHours(-4) }));
        Assert.That(first.Next, Is.Not.Null);
        Assert.That(last.Next, Is.Null);

        var range = new EntryRange<DateTimeOffset>(Now.AddHours(-1), null);
        var filtered = (ListFeedsResult.Page)await _service.ListAsync(_anna, _lea.Id, null, 2, range: range);
        Assert.That(filtered.Entries.Select(e => e.Feed.StartTime), Is.EqualTo(new[] { Now, Now.AddHours(-1) }));
        Assert.That(filtered.Next, Is.Null);
    }

    [Test]
    public async Task An_exactly_full_last_page_has_no_next()
    {
        await CreateAsync(_anna, Bottle());
        await CreateAsync(_anna, Bottle());

        var page = (ListFeedsResult.Page)await _service.ListAsync(_anna, _lea.Id, null, 2);

        Assert.That(page.Entries, Has.Count.EqualTo(2));
        Assert.That(page.Next, Is.Null);
    }

    [TestCase(null, FeedService.DefaultPageSize)]
    [TestCase(0, 1)]
    [TestCase(500, FeedService.MaxPageSize)]
    public async Task Page_size_defaults_to_20_and_stays_within_1_to_50(int? limit, int expected)
    {
        for (var i = 0; i < 60; i++)
        {
            await CreateAsync(_anna, Bottle(startTime: Now.AddMinutes(-i)));
        }

        var page = (ListFeedsResult.Page)await _service.ListAsync(_anna, _lea.Id, null, limit);

        Assert.That(page.Entries, Has.Count.EqualTo(expected));
    }

    [Test]
    public async Task Listing_an_unknown_baby_is_refused() =>
        Assert.That(await _service.ListAsync(_anna, Guid.NewGuid(), null, null), Is.InstanceOf<ListFeedsResult.BabyNotFound>());

    [TestCase("garbage")]
    [TestCase("")]
    public async Task A_malformed_cursor_is_refused(string cursor) =>
        Assert.That(await _service.ListAsync(_anna, _lea.Id, cursor, null), Is.InstanceOf<ListFeedsResult.InvalidCursor>());

    [Test]
    public void A_cursor_round_trips()
    {
        var cursor = new EntryCursor(Now, Guid.NewGuid());

        Assert.That(EntryCursor.TryDecode(cursor.Encode()), Is.EqualTo(cursor));
    }

    [Test]
    public async Task Bottle_defaults_come_from_the_latest_bottle_and_the_last_amount_per_milk_type()
    {
        await CreateAsync(_anna, Bottle("breastMilk", 90, Now.AddHours(-3)));
        await CreateAsync(_anna, Bottle("formula", 120, Now.AddHours(-2)));
        await CreateAsync(_anna, Bottle("breastMilk", 100, Now.AddHours(-1)));

        var result = (BottleDefaultsResult.Found)await _service.GetBottleDefaultsAsync(_anna, _lea.Id);

        Assert.That(result.Defaults, Is.EqualTo(new BottleDefaults(MilkType.BreastMilk, 100, 120)));
    }

    [Test]
    public async Task Bottle_defaults_are_empty_without_a_bottle()
    {
        var result = (BottleDefaultsResult.Found)await _service.GetBottleDefaultsAsync(_anna, _lea.Id);

        Assert.That(result.Defaults, Is.EqualTo(new BottleDefaults(null, null, null)));
    }

    [Test]
    public async Task Bottle_defaults_of_an_unknown_baby_are_refused() =>
        Assert.That(await _service.GetBottleDefaultsAsync(_anna, Guid.NewGuid()), Is.InstanceOf<BottleDefaultsResult.BabyNotFound>());

    [Test]
    public async Task Another_family_reaches_neither_the_baby_nor_its_feeds()
    {
        var stored = await CreateAsync(_anna, Bottle(notes: "ours"));
        var id = stored.Feed.Id;

        Assert.That(await _service.CreateAsync(_carl, Guid.NewGuid(), _lea.Id, Bottle()), Is.TypeOf<CreateFeedResult.BabyNotFound>());
        Assert.That(await _service.ListAsync(_carl, _lea.Id, null, null), Is.TypeOf<ListFeedsResult.BabyNotFound>());
        Assert.That(_feeds.ListReads, Is.Zero);
        Assert.That(await _service.GetBottleDefaultsAsync(_carl, _lea.Id), Is.TypeOf<BottleDefaultsResult.BabyNotFound>());
        Assert.That(await _service.GetAsync(_carl, id), Is.Null);
        Assert.That(await _service.UpdateAsync(_carl, id, Bottle(notes: "theirs")), Is.TypeOf<UpdateFeedResult.NotFound>());
        Assert.That(await _service.DeleteAsync(_carl, id), Is.TypeOf<DeleteFeedResult.NotFound>());
        Assert.That(await _service.CreateAsync(_carl, id, _max.Id, Bottle(notes: "theirs")), Is.TypeOf<CreateFeedResult.NotFound>());

        Assert.That(_feeds.Feeds.Single().Notes, Is.EqualTo("ours"));
    }
}
