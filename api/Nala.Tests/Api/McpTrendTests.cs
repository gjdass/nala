using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nala.Sql;

namespace Nala.Tests.Postgres.Api;

public partial class McpAuthorizationTests
{
    [Test]
    public async Task ReturnsAllFiveTrendCategories()
    {
        var babyId = await ReadBabyId();
        var tokens = await Consent();
        using var sleep = await browser.PostAsJsonAsync("/api/sleeps", new
        {
            id = Guid.NewGuid(),
            babyId,
            startTime = "2025-03-09T04:00:00Z",
            endTime = "2025-03-09T08:00:00Z",
        });
        Assert.That(sleep.IsSuccessStatusCode, Is.True, await sleep.Content.ReadAsStringAsync());
        var timed = new { babyId, from = "2025-03-08", to = "2025-03-10", tz = "America/Toronto" };
        var result = await ReadTool(tokens, "get_sleep_trends", timed);
        var days = result["days"]!.AsArray();
        Assert.That(days.Select(day => Value(day!, "date")), Is.EqualTo(new[] { "2025-03-08", "2025-03-09" }));
        Assert.That(days.Select(day => day!["nightSeconds"]!.GetValue<long>()), Is.EqualTo(new[] { 3600L, 10800L }));
        var at = "2025-03-09T04:00:00Z";
        var seed = new (string Path, object Body)[]
        {
            ("feeds", new { id = Guid.NewGuid(), babyId, startTime = at, kind = "bottle", milkType = "formula", amountMl = 70 }),
            ("diapers", new { id = Guid.NewGuid(), babyId, time = at, wet = true, dirty = false, rash = false }),
            ("pumps", new { id = Guid.NewGuid(), babyId, startTime = at, endTime = "2025-03-09T04:10:00Z", leftMl = 0, rightMl = 30 }),
        };
        foreach (var (path, body) in seed)
        {
            using var created = await browser.PostAsJsonAsync($"/api/{path}", body);
            Assert.That(created.IsSuccessStatusCode, Is.True, await created.Content.ReadAsStringAsync());
        }
        var feed = (await ReadTool(tokens, "get_feed_trends", timed))["days"]!.AsArray().Single()!;
        var diaper = (await ReadTool(tokens, "get_diaper_trends", timed))["days"]!.AsArray().Single()!;
        var pump = (await ReadTool(tokens, "get_pump_trends", timed))["days"]!.AsArray().Single()!;
        Assert.Multiple(() =>
        {
            Assert.That(Value(feed, "date"), Is.EqualTo("2025-03-08"));
            Assert.That(feed["bottleMl"]!["formula"]!.GetValue<int>(), Is.EqualTo(70));
            Assert.That(Value(diaper, "date"), Is.EqualTo("2025-03-08"));
            Assert.That(diaper["dirty"]!.GetValue<int>(), Is.Zero);
            Assert.That(Value(pump, "date"), Is.EqualTo("2025-03-08"));
            Assert.That(pump["leftMl"]!.GetValue<int>(), Is.Zero);
            Assert.That(pump["rightMl"]!.GetValue<int>(), Is.EqualTo(30));
        });

        using var growth = await browser.PostAsJsonAsync("/api/growth-entries", new
        {
            id = Guid.NewGuid(),
            babyId,
            date = "2025-03-09",
            kind = "measurement",
            weightG = 4200,
        });
        Assert.That(growth.IsSuccessStatusCode, Is.True, await growth.Content.ReadAsStringAsync());
        using var milestone = await browser.PostAsJsonAsync("/api/growth-entries", new
        {
            id = Guid.NewGuid(),
            babyId,
            date = "2025-03-10",
            kind = "milestone",
            milestone = "custom",
            title = "First swim",
        });
        Assert.That(milestone.IsSuccessStatusCode, Is.True, await milestone.Content.ReadAsStringAsync());
        var growthResult = await ReadTool(tokens, "get_growth_trends", new { babyId, timed.from, timed.to });
        Assert.That(growthResult["measurements"]![0]!["weightG"]!.GetValue<int>(), Is.EqualTo(4200));
        Assert.That(Value(growthResult["milestones"]![0]!, "title"), Is.EqualTo("First swim"));
    }

    [Test]
    public async Task RejectsInvalidTrendQueries()
    {
        var babyId = await ReadBabyId();
        var tokens = await Consent();
        AssertToolError(await Tool(tokens, "get_sleep_trends",
            new { babyId, from = "2024-01-01", to = "2025-01-01", tz = "America/Toronto" }), "range");
        AssertToolError(await Tool(tokens, "get_sleep_trends",
            new { babyId, from = "2024-01-01", to = "2024-01-02", tz = "invalid" }), "tz");
        var allowed = await ReadTool(tokens, "get_growth_trends", new { babyId, from = "2024-01-01", to = "2024-12-31" });
        Assert.That(allowed["measurements"]!.AsArray(), Is.Empty);
    }
    [Test]
    public async Task RejectsOversizedTrendResponse()
    {
        var babyId = await ReadBabyId();
        var caregiverId = Guid.Parse(await CaregiverId(browser));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        var title = new string('é', 100);
        var time = DateTimeOffset.Parse("2025-03-09T00:00:00Z");
        var date = new DateOnly(2025, 3, 9);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO growth_entries (id, baby_id, kind, date, milestone, title, logged_by_user_id, updated_by_user_id, created_at, updated_at)
            SELECT gen_random_uuid(), {Guid.Parse(babyId)}, 'milestone', {date}, 'custom', {title}, {caregiverId}, {caregiverId}, {time}, {time}
            FROM generate_series(1, 200)
            """);
        var tokens = await Consent();
        AssertToolError(await Tool(tokens, "get_growth_trends",
            new { babyId, from = "2025-03-09", to = "2025-03-09" }), "narrower date range");
    }

    [Test]
    public async Task RejectsTooManySourceRecordsEvenWhenTheTrendWouldBeSmall()
    {
        var babyId = await ReadBabyId();
        var caregiverId = Guid.Parse(await CaregiverId(browser));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        var time = DateTimeOffset.Parse("2025-03-09T00:00:00Z");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO diapers (id, baby_id, time, wet, dirty, rash, logged_by_user_id, updated_by_user_id, created_at, updated_at)
            SELECT gen_random_uuid(), {Guid.Parse(babyId)}, {time}, true, false, false, {caregiverId}, {caregiverId}, {time}, {time}
            FROM generate_series(1, 10000)
            """);
        var tokens = await Consent();
        var query = new { babyId, from = "2025-03-09", to = "2025-03-09", tz = "UTC" };
        var allowed = await ReadTool(tokens, "get_diaper_trends", query);
        Assert.That(allowed["days"]![0]!["wet"]!.GetValue<int>(), Is.EqualTo(10000));

        using var created = await browser.PostAsJsonAsync("/api/diapers",
            new { id = Guid.NewGuid(), babyId, time, wet = true, dirty = false, rash = false });
        Assert.That(created.IsSuccessStatusCode, Is.True, await created.Content.ReadAsStringAsync());
        AssertToolError(await Tool(tokens, "get_diaper_trends", query), "narrower date range");
    }

}
