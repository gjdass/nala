using Nala.Core.Babies;
using Nala.Core.Pumps;
using Nala.Core.Entries;
using Nala.Core.Users;
using Nala.Sql;
using Nala.Sql.Babies;
using Nala.Sql.Pumps;
using Nala.Sql.Users;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Sql;

[Category("Postgres")]
public class PumpRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 3, 12, 0, 0, TimeSpan.Zero);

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

    private async Task<Pump> AddAsync(Baby? baby = null, DateTimeOffset? time = null, User? by = null, bool live = false)
    {
        var pump = new Pump
        {
            Id = Guid.NewGuid(),
            BabyId = (baby ?? _lea).Id,
            StartTime = time ?? Now.AddHours(-1),
            EndTime = live ? null : (time ?? Now.AddHours(-1)).AddMinutes(20),
            LeftMl = 90,
            LoggedByUserId = (by ?? _anna).Id,
            UpdatedByUserId = (by ?? _anna).Id,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        await using var db = _db();
        await new PumpRepository(db).AddAsync(pump);
        return pump;
    }

    private async Task<IReadOnlyList<PumpEntry>> ListAsync(Baby? baby = null, EntryCursor? after = null, int limit = 50, EntryRange<DateTimeOffset>? range = null)
    {
        await using var db = _db();
        return await new PumpRepository(db).ListAsync((baby ?? _lea).Id, after, limit, range: range);
    }

    [Test]
    public async Task BoundedHistoryFiltersBeforePaging()
    {
        await AddAsync(time: Now.AddHours(-1));
        var one = await AddAsync(time: Now);
        var two = await AddAsync(time: Now);
        await AddAsync(time: Now.AddHours(1));
        var range = new EntryRange<DateTimeOffset>(Now, Now.AddHours(1));

        var first = (await ListAsync(limit: 1, range: range)).Single();
        var second = (await ListAsync(after: new EntryCursor(first.Pump.StartTime, first.Pump.Id), range: range)).Single();

        Assert.That(new[] { first.Pump.Id, second.Pump.Id }, Is.EquivalentTo(new[] { one.Id, two.Id }));
    }

    [Test]
    public async Task Added_session_is_read_back_with_every_field_and_the_names()
    {
        var added = await AddAsync(time: Now.AddHours(-2));
        await using (var db = _db())
        {
            var repository = new PumpRepository(db);
            var pump = (await repository.GetAsync(added.Id))!;
            pump.StartTime = Now.AddHours(-3);
            pump.EndTime = Now.AddHours(-2);
            pump.LeftMl = null;
            pump.RightMl = 120;
            pump.Notes = "morning";
            pump.UpdatedByUserId = _ben.Id;
            pump.UpdatedAt = Now.AddMinutes(1);
            await repository.UpdateAsync(pump);
        }

        await using var read = _db();
        var entry = (await new PumpRepository(read).GetEntryAsync(added.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(entry.Pump.BabyId, Is.EqualTo(_lea.Id));
            Assert.That(entry.Pump.StartTime, Is.EqualTo(Now.AddHours(-3)));
            Assert.That(entry.Pump.EndTime, Is.EqualTo(Now.AddHours(-2)));
            Assert.That(entry.Pump.LeftMl, Is.Null);
            Assert.That(entry.Pump.RightMl, Is.EqualTo(120));
            Assert.That(entry.Pump.Notes, Is.EqualTo("morning"));
            Assert.That(entry.Pump.CreatedAt, Is.EqualTo(Now));
            Assert.That(entry.Pump.UpdatedAt, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(entry.LoggedBy, Is.EqualTo(new UserName(_anna.Id, "Anna")));
            Assert.That(entry.UpdatedBy, Is.EqualTo(new UserName(_ben.Id, "Ben")));
        });
    }

    [Test]
    public async Task Unknown_session_is_null()
    {
        await using var db = _db();
        var repository = new PumpRepository(db);

        Assert.That(await repository.GetAsync(Guid.NewGuid()), Is.Null);
        Assert.That(await repository.GetEntryAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task List_is_newest_first_and_only_for_that_baby()
    {
        var older = await AddAsync(time: Now.AddHours(-5));
        var newer = await AddAsync(time: Now.AddHours(-2));
        await AddAsync(_tom);

        var list = await ListAsync();

        Assert.That(list.Select(e => e.Pump.Id), Is.EqualTo(new[] { newer.Id, older.Id }));
    }

    [Test]
    public async Task Pages_continue_after_the_cursor_even_when_times_tie()
    {
        for (var i = 0; i < 5; i++)
        {
            await AddAsync(time: Now.AddHours(-1));
        }

        await AddAsync(time: Now.AddHours(-3));
        var all = await ListAsync();

        var first = await ListAsync(limit: 2);
        var second = await ListAsync(after: new EntryCursor(first[^1].Pump.StartTime, first[^1].Pump.Id), limit: 2);
        var rest = await ListAsync(after: new EntryCursor(second[^1].Pump.StartTime, second[^1].Pump.Id));

        Assert.That(first.Concat(second).Concat(rest).Select(e => e.Pump.Id), Is.EqualTo(all.Select(e => e.Pump.Id)));
        Assert.That(all, Has.Count.EqualTo(6));
    }

    [Test]
    public async Task Deleting_the_baby_deletes_its_sessions()
    {
        var kept = await AddAsync(_tom);
        await AddAsync();
        await using (var db = _db())
        {
            var babies = new BabyRepository(db);
            await babies.DeleteAsync((await babies.GetAsync(_lea.Id))!);
        }

        await using var read = _db();
        Assert.That(await ListAsync(_lea), Is.Empty);
        Assert.That(await new PumpRepository(read).GetAsync(kept.Id), Is.Not.Null);
    }

    [Test]
    public async Task Sessions_of_a_deleted_account_keep_its_display_name()
    {
        await AddAsync(by: _ben);
        await using (var db = _db())
        {
            var users = new UserRepository(db);
            var ben = (await users.GetByIdAsync(_ben.Id))!;
            ben.Email = null;
            ben.PasswordHash = null;
            ben.DeletedAt = Now;
            await users.UpdateAsync(ben);
        }

        Assert.That((await ListAsync()).Single().LoggedBy, Is.EqualTo(new UserName(_ben.Id, "Ben")));
    }

    [Test]
    public async Task Delete_removes_only_that_session()
    {
        var removed = await AddAsync();
        var kept = await AddAsync();
        await using (var db = _db())
        {
            var repository = new PumpRepository(db);
            await repository.DeleteAsync((await repository.GetAsync(removed.Id))!);
        }

        Assert.That((await ListAsync()).Select(e => e.Pump.Id), Is.EqualTo(new[] { kept.Id }));
    }

    [Test]
    public async Task The_live_session_of_a_baby_is_its_oldest_one_without_an_end()
    {
        await AddAsync(time: Now.AddHours(-3));
        await AddAsync(_tom, Now.AddHours(-4), live: true);
        var newer = await AddAsync(time: Now.AddMinutes(-10), live: true);
        var older = await AddAsync(time: Now.AddMinutes(-40), by: _ben, live: true);

        await using var db = _db();
        var repository = new PumpRepository(db);
        var live = (await repository.GetLiveAsync(_lea.Id))!;
        var none = await repository.GetLiveAsync(Guid.NewGuid());

        Assert.Multiple(() =>
        {
            Assert.That(live.Pump.Id, Is.EqualTo(older.Id));
            Assert.That(live.LoggedBy, Is.EqualTo(new UserName(_ben.Id, "Ben")));
            Assert.That(newer.EndTime, Is.Null);
            Assert.That(none, Is.Null);
        });
    }

    [Test]
    public async Task Live_sessions_of_the_given_babies_are_listed_oldest_start_first()
    {
        await AddAsync(time: Now.AddHours(-5));
        var lea = await AddAsync(time: Now.AddMinutes(-10), live: true);
        var tom = await AddAsync(_tom, Now.AddMinutes(-50), live: true);

        await using var db = _db();
        var live = await new PumpRepository(db).ListLiveAsync([_lea.Id, _tom.Id]);

        Assert.Multiple(() =>
        {
            Assert.That(live.Select(e => e.Pump.Id), Is.EqualTo(new[] { tom.Id, lea.Id }));
            Assert.That(live.Select(e => e.LoggedBy.DisplayName), Is.All.EqualTo("Anna"));
        });
    }

    [Test]
    public async Task Live_sessions_of_other_babies_are_left_out()
    {
        var lea = await AddAsync(time: Now.AddMinutes(-10), live: true);
        await AddAsync(_tom, Now.AddMinutes(-50), live: true);

        await using var db = _db();
        var live = await new PumpRepository(db).ListLiveAsync([_lea.Id]);

        Assert.That(live.Select(e => e.Pump.Id), Is.EqualTo(new[] { lea.Id }));
    }

    [Test]
    public async Task Listing_starting_in_a_window_returns_the_babys_sessions_live_included()
    {
        var from = Now.AddDays(-2);
        var to = Now.AddDays(-1);
        var first = await AddAsync(time: from);
        var acrossEnd = await AddAsync(time: to.AddMinutes(-10));
        var live = await AddAsync(time: from.AddHours(5), live: true);
        await AddAsync(time: from.AddMinutes(-10));
        await AddAsync(time: to);
        await AddAsync(_tom, time: from.AddHours(5));

        await using var db = _db();
        var pumps = await new PumpRepository(db).ListStartingInAsync(_lea.Id, from, to);

        Assert.That(pumps.Select(p => p.Id), Is.EquivalentTo(new[] { first.Id, acrossEnd.Id, live.Id }));
    }
}
