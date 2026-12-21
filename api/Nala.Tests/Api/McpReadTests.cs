using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nala.Sql;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Api;

public partial class McpAuthorizationTests
{
    [Test]
    public async Task ProfileAndHistoryReturnOnlyContractFields()
    {
        var babyId = await ReadBabyId();
        var tokens = await Consent();
        var start = DateTimeOffset.Parse("2025-03-09T06:30:00Z");
        var end = start.AddHours(2);
        var entries = new (string Tool, string Endpoint, object Body, string[] Fields)[]
        {
            ("get_feed_entries", "feeds", new { id = Guid.NewGuid(), babyId, startTime = start, kind = "bottle", milkType = "formula", amountMl = 90, notes = "private notes" },
                ["id", "startTime", "kind", "endTime", "leftSeconds", "rightSeconds", "runningSide", "milkType", "amountMl", "food", "mealType", "reaction"]),
            ("get_sleep_entries", $"sleeps/{Guid.NewGuid()}/start", new { babyId, at = start },
                ["id", "startTime", "endTime"]),
            ("get_diaper_entries", "diapers", new { id = Guid.NewGuid(), babyId, time = start, wet = false, dirty = false, rash = false },
                ["id", "time", "wet", "dirty", "rash", "color", "consistency"]),
            ("get_pump_entries", "pumps", new { id = Guid.NewGuid(), babyId, startTime = start, endTime = end, leftMl = 0 },
                ["id", "startTime", "endTime", "leftMl", "rightMl"]),
            ("get_growth_entries", "growth-entries", new { id = Guid.NewGuid(), babyId, date = "2025-03-09", kind = "measurement", weightG = 4200 },
                ["id", "date", "kind", "weightG", "lengthCm", "headCircumferenceCm", "milestone", "title"]),
            ("get_health_entries", "health-entries", new { id = Guid.NewGuid(), babyId, time = start, name = "Synthetic medicine", amount = 2, unit = "ml", temperature = 37.5 },
                ["id", "time", "name", "amount", "unit", "temperature"]),
        };

        var profile = await ReadTool(tokens, "get_baby_profile", new { babyId });
        AssertFields(profile, "id", "name", "birthDate", "birthWeightG", "birthLengthCm", "birthHeadCircumferenceCm");
        Assert.That(Value(profile, "name"), Is.EqualTo("Synthetic baby"));
        Assert.That(profile["birthWeightG"], Is.Null);

        foreach (var (tool, endpoint, body, fields) in entries)
        {
            using var created = await browser.PostAsJsonAsync($"/api/{endpoint}", body);
            Assert.That(created.IsSuccessStatusCode, Is.True, await created.Content.ReadAsStringAsync());
            var page = await ReadTool(tokens, tool, tool == "get_growth_entries"
                ? new { babyId, from = "2025-03-01", to = "2025-03-10" }
                : new { babyId, from = "2025-03-01T00:00:00Z", to = "2025-03-10T00:00:00Z" });
            var row = page["entries"]!.AsArray().Single()!;
            AssertFields(row, fields);
            Assert.That(page["next"], Is.Null);
            if (tool == "get_sleep_entries")
                Assert.That(row["endTime"], Is.Null);
            if (tool == "get_pump_entries")
            {
                Assert.That(row["leftMl"]!.GetValue<int>(), Is.Zero);
                Assert.That(row["rightMl"], Is.Null);
            }
            if (tool == "get_health_entries")
            {
                Assert.That(Value(row, "name"), Is.EqualTo("Synthetic medicine"));
                Assert.That(row["temperature"]!.GetValue<decimal>(), Is.EqualTo(37.5m));
            }
        }
    }

    [Test]
    public async Task HistoryValidatesRangeLimitAndCursor()
    {
        var babyId = await ReadBabyId();
        var tokens = await Consent();
        const string from = "2025-03-01T00:00:00Z";
        const string to = "2025-03-10T00:00:00Z";
        var limited = await Tool(tokens, "get_feed_entries", new { babyId, from, to, limit = 51 });
        AssertToolError(limited, "limit");
        var range = await Tool(tokens, "get_feed_entries", new { babyId, from, to = "2025-07-01T00:00:00Z" });
        AssertToolError(range, "range");
        var cursor = await Tool(tokens, "get_feed_entries", new { babyId, from, to, cursor = "not-a-cursor" });
        AssertToolError(cursor, "cursor");

        foreach (var time in new[] { from, from, to })
        {
            using var created = await browser.PostAsJsonAsync("/api/feeds", new
            {
                id = Guid.NewGuid(),
                babyId,
                kind = "bottle",
                startTime = time,
                milkType = "formula",
                amountMl = 90,
            });
            Assert.That(created.IsSuccessStatusCode, Is.True, await created.Content.ReadAsStringAsync());
        }
        var first = await ReadTool(tokens, "get_feed_entries", new { babyId, from, to, limit = 1 });
        var next = Value(first, "next");
        var second = await ReadTool(tokens, "get_feed_entries", new { babyId, from, to, cursor = next, limit = 1 });
        Assert.That(Value(second["entries"]![0]!, "id"), Is.Not.EqualTo(Value(first["entries"]![0]!, "id")));
        Assert.That(second["next"], Is.Null);
        AssertToolError(await Tool(tokens, "get_sleep_entries", new { babyId, from, to, cursor = next }), "cursor");
        AssertToolError(await Tool(tokens, "get_feed_entries", new { babyId, from, to = "2025-03-11T00:00:00Z", cursor = next }), "cursor");
    }

    [Test]
    public async Task HistoryResumesAfterTheLastReturnedRecord()
    {
        var babyId = await ReadBabyId();
        var caregiverId = Guid.Parse(await CaregiverId(browser));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        var food = new string('é', 500);
        var time = DateTimeOffset.Parse("2025-03-02T00:00:00Z");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO feeds (id, baby_id, kind, start_time, food, logged_by_user_id, updated_by_user_id, created_at, updated_at)
            SELECT gen_random_uuid(), {Guid.Parse(babyId)}, 'solids', {time}, {food}, {caregiverId}, {caregiverId}, {time}, {time}
            FROM generate_series(1, 50)
            """);
        var tokens = await Consent();
        const string from = "2025-03-01T00:00:00Z";
        const string to = "2025-03-10T00:00:00Z";
        var received = new HashSet<string>();
        string? cursor = null;
        do
        {
            var page = await ReadTool(tokens, "get_feed_entries", new { babyId, from, to, cursor, limit = 50 });
            Assert.That(Encoding.UTF8.GetByteCount(page.ToJsonString()), Is.LessThanOrEqualTo(65_536));
            foreach (var entry in page["entries"]!.AsArray())
                Assert.That(received.Add(Value(entry!, "id")), Is.True);
            cursor = page["next"]?.GetValue<string>();
            if (received.Count < 50)
                Assert.That(cursor, Is.Not.Null);
        } while (cursor is not null);
        Assert.That(received, Has.Count.EqualTo(50));
    }

    [Test]
    public async Task EveryReadRequiresCurrentFamilyConsent()
    {
        var babyId = await ReadBabyId();
        using var other = await OtherFamily.CreateAsync(factory);
        var foreign = Guid.NewGuid();
        using var created = await other.Client.PostAsJsonAsync("/api/babies", new
        {
            id = foreign,
            familyId = other.FamilyId,
            name = "Unapproved baby",
            birthDate = "2025-01-01",
        });
        Assert.That(created.IsSuccessStatusCode, Is.True, await created.Content.ReadAsStringAsync());
        foreign = Guid.Parse(Value(await Json(created), "id"));
        var tokens = await Consent();
        var unknown = Guid.NewGuid();
        await ReadTool(tokens, "get_baby_profile", new { babyId });
        AssertToolError(await Tool(tokens, "get_baby_profile", new { babyId = unknown }), "Baby not found");
        AssertToolError(await Tool(tokens, "get_baby_profile", new { babyId = foreign }), "Baby not found");
        await JoinAsync(other.FamilyId, Guid.Parse(await CaregiverId(browser)));
        AssertToolError(await Tool(tokens, "get_baby_profile", new { babyId = foreign }), "Baby not found");

        var otherTokens = await Consent(familyId: other.FamilyId.ToString());
        await ReadTool(otherTokens, "get_baby_profile", new { babyId = foreign });
        using var removed = await other.Client.PostAsync($"/api/families/{other.FamilyId}/members/{await CaregiverId(browser)}/remove", null);
        Assert.That(removed.IsSuccessStatusCode, Is.True);
        await AssertRevoked(otherTokens);
    }

    private async Task<string> ReadBabyId()
    {
        await AddBaby("Synthetic baby");
        var babies = JsonNode.Parse(await browser.GetStringAsync("/api/babies"))!.AsArray();
        return Value(babies.Single()!, "id");
    }

    private async Task<JsonNode> ReadTool(JsonNode tokens, string name, object arguments)
    {
        var result = await Tool(tokens, name, arguments);
        Assert.That(result["structuredContent"], Is.Not.Null, result.ToJsonString());
        return result["structuredContent"]!;
    }

    private async Task<JsonNode> Tool(JsonNode tokens, string name, object arguments)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp");
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Value(tokens, "access_token"));
        request.Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name, arguments } });
        using var response = await connector.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.IsSuccessStatusCode, Is.True, body);
        var data = body.Split('\n').FirstOrDefault(line => line.StartsWith("data: ", StringComparison.Ordinal));
        var message = JsonNode.Parse(data is null ? body : data[6..])!;
        return message["result"] ?? message;
    }

    private static void AssertFields(JsonNode node, params string[] fields) =>
        Assert.That(node.AsObject().Select(field => field.Key), Is.EquivalentTo(fields));

    private static void AssertToolError(JsonNode node, string message)
    {
        Assert.That(node["isError"]?.GetValue<bool>(), Is.True, node.ToJsonString());
        Assert.That(node.ToJsonString(), Does.Contain(message));
    }
}
