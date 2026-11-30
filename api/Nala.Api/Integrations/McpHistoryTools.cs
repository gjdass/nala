using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Nala.Core.Diapers;
using Nala.Core.Entries;
using Nala.Core.Feeds;
using Nala.Core.GrowthEntries;
using Nala.Core.HealthEntries;
using Nala.Core.Pumps;
using Nala.Core.Sleeps;

namespace Nala.Api.Integrations;

public sealed record McpHistoryPage<T>(IReadOnlyList<T> Entries, string? Next);

public sealed record McpFeedEntry(Guid Id, DateTimeOffset StartTime, string Kind, DateTimeOffset? EndTime,
    long? LeftSeconds, long? RightSeconds, string? RunningSide, string? MilkType, int? AmountMl,
    string? Food, string? MealType, string? Reaction);

public sealed record McpSleepEntry(Guid Id, DateTimeOffset StartTime, DateTimeOffset? EndTime);

public sealed record McpDiaperEntry(Guid Id, DateTimeOffset Time, bool Wet, bool Dirty, bool Rash, string? Color, string? Consistency);

public sealed record McpPumpEntry(Guid Id, DateTimeOffset StartTime, DateTimeOffset? EndTime, int? LeftMl, int? RightMl);

public sealed record McpGrowthEntry(Guid Id, DateOnly Date, string Kind, int? WeightG, decimal? LengthCm,
    decimal? HeadCircumferenceCm, string? Milestone, string? Title);

public sealed record McpHealthEntry(Guid Id, DateTimeOffset Time, string? Name, decimal? Amount, string? Unit, decimal? Temperature);

[McpServerToolType]
public sealed class McpHistoryTools
{
    private const string FeedTool = "get_feed_entries";
    private const string SleepTool = "get_sleep_entries";
    private const string DiaperTool = "get_diaper_entries";
    private const string PumpTool = "get_pump_entries";
    private const string GrowthTool = "get_growth_entries";
    private const string HealthTool = "get_health_entries";
    private const string TimedRange = " Use ISO 8601 timestamps with a UTC offset for from (inclusive) and to (exclusive), up to 90 days.";
    private const string Paging = " Limit defaults to 20 (1–50). Pass the result's next cursor with the same baby and range to continue.";

    [McpServerTool(Name = FeedTool, ReadOnly = true, UseStructuredContent = true)]
    [Description("Read feed history, including breastfeed duration in seconds, bottle volume in ml and solids." + TimedRange + Paging)]
    public static async Task<McpHistoryPage<McpFeedEntry>> FeedsAsync(
        Guid babyId, string from, string to, McpToolPolicy policy, FeedService feeds, IDataProtectionProvider protection,
        TimeProvider time, CancellationToken cancellationToken, string? cursor = null, int? limit = null)
    {
        var range = ParseTimedRange(from, to);
        var continuation = await StartAsync(policy, protection, FeedTool, babyId, range, cursor, limit, cancellationToken);
        var result = await feeds.ListAsync(policy.User, babyId, continuation.After, limit, cancellationToken, range);
        var now = time.GetUtcNow();
        return result switch
        {
            ListFeedsResult.Page page => continuation.Finish(page.Entries, page.Next,
                e => ProjectFeed(e.Feed, now), e => new EntryCursor(e.Feed.StartTime, e.Feed.Id).Encode()),
            ListFeedsResult.InvalidCursor => throw InvalidCursor(),
            _ => throw new McpException("Baby not found."),
        };
    }

    [McpServerTool(Name = SleepTool, ReadOnly = true, UseStructuredContent = true)]
    [Description("Read sleep history. A null end time indicates an ongoing sleep." + TimedRange + Paging)]
    public static async Task<McpHistoryPage<McpSleepEntry>> SleepsAsync(
        Guid babyId, string from, string to, McpToolPolicy policy, SleepService sleeps, IDataProtectionProvider protection,
        CancellationToken cancellationToken, string? cursor = null, int? limit = null)
    {
        var range = ParseTimedRange(from, to);
        var continuation = await StartAsync(policy, protection, SleepTool, babyId, range, cursor, limit, cancellationToken);
        return await sleeps.ListAsync(policy.User, babyId, continuation.After, limit, cancellationToken, range) switch
        {
            ListSleepsResult.Page page => continuation.Finish(page.Entries, page.Next,
                e => new McpSleepEntry(e.Sleep.Id, e.Sleep.StartTime, e.Sleep.EndTime),
                e => new EntryCursor(e.Sleep.StartTime, e.Sleep.Id).Encode()),
            ListSleepsResult.InvalidCursor => throw InvalidCursor(),
            _ => throw new McpException("Baby not found."),
        };
    }

    [McpServerTool(Name = DiaperTool, ReadOnly = true, UseStructuredContent = true)]
    [Description("Read diaper history including wet, dirty, rash, color and consistency." + TimedRange + Paging)]
    public static async Task<McpHistoryPage<McpDiaperEntry>> DiapersAsync(
        Guid babyId, string from, string to, McpToolPolicy policy, DiaperService diapers, IDataProtectionProvider protection,
        CancellationToken cancellationToken, string? cursor = null, int? limit = null)
    {
        var range = ParseTimedRange(from, to);
        var continuation = await StartAsync(policy, protection, DiaperTool, babyId, range, cursor, limit, cancellationToken);
        return await diapers.ListAsync(policy.User, babyId, continuation.After, limit, cancellationToken, range) switch
        {
            ListDiapersResult.Page page => continuation.Finish(page.Entries, page.Next,
                e => new McpDiaperEntry(e.Diaper.Id, e.Diaper.Time, e.Diaper.Wet, e.Diaper.Dirty, e.Diaper.Rash,
                    e.Diaper.Color is { } color ? DiaperFields.Format(color) : null,
                    e.Diaper.Consistency is { } consistency ? DiaperFields.Format(consistency) : null),
                e => new EntryCursor(e.Diaper.Time, e.Diaper.Id).Encode()),
            ListDiapersResult.InvalidCursor => throw InvalidCursor(),
            _ => throw new McpException("Baby not found."),
        };
    }

    [McpServerTool(Name = PumpTool, ReadOnly = true, UseStructuredContent = true)]
    [Description("Read pumping history with left and right volumes in ml. A null end time indicates an ongoing session." + TimedRange + Paging)]
    public static async Task<McpHistoryPage<McpPumpEntry>> PumpsAsync(
        Guid babyId, string from, string to, McpToolPolicy policy, PumpService pumps, IDataProtectionProvider protection,
        CancellationToken cancellationToken, string? cursor = null, int? limit = null)
    {
        var range = ParseTimedRange(from, to);
        var continuation = await StartAsync(policy, protection, PumpTool, babyId, range, cursor, limit, cancellationToken);
        return await pumps.ListAsync(policy.User, babyId, continuation.After, limit, cancellationToken, range) switch
        {
            ListPumpsResult.Page page => continuation.Finish(page.Entries, page.Next,
                e => new McpPumpEntry(e.Pump.Id, e.Pump.StartTime, e.Pump.EndTime, e.Pump.LeftMl, e.Pump.RightMl),
                e => new EntryCursor(e.Pump.StartTime, e.Pump.Id).Encode()),
            ListPumpsResult.InvalidCursor => throw InvalidCursor(),
            _ => throw new McpException("Baby not found."),
        };
    }

    [McpServerTool(Name = GrowthTool, ReadOnly = true, UseStructuredContent = true)]
    [Description("Read growth history in grams and centimetres, including milestones. Use calendar dates (YYYY-MM-DD) for from (inclusive) and to (exclusive), up to 90 days." + Paging)]
    public static async Task<McpHistoryPage<McpGrowthEntry>> GrowthAsync(
        Guid babyId, DateOnly from, DateOnly to, McpToolPolicy policy, GrowthEntryService growth, IDataProtectionProvider protection,
        CancellationToken cancellationToken, string? cursor = null, int? limit = null)
    {
        if (to.DayNumber - from.DayNumber is < 1 or > 90)
            throw InvalidRange();

        var range = new EntryRange<DateOnly>(from, to);
        var continuation = await StartAsync(policy, protection, GrowthTool, babyId, range, cursor, limit, cancellationToken);
        return await growth.ListAsync(policy.User, babyId, continuation.After, limit, cancellationToken, range) switch
        {
            ListGrowthEntriesResult.Page page => continuation.Finish(page.Entries, page.Next,
                e => new McpGrowthEntry(e.GrowthEntry.Id, e.GrowthEntry.Date, GrowthEntryFields.Format(e.GrowthEntry.Kind),
                    e.GrowthEntry.WeightG, e.GrowthEntry.LengthCm, e.GrowthEntry.HeadCircumferenceCm,
                    e.GrowthEntry.Milestone is { } milestone ? GrowthEntryFields.FormatMilestone(milestone) : null, e.GrowthEntry.Title),
                e => new GrowthEntryCursor(e.GrowthEntry.Date, e.GrowthEntry.CreatedAt, e.GrowthEntry.Id).Encode()),
            ListGrowthEntriesResult.InvalidCursor => throw InvalidCursor(),
            _ => throw new McpException("Baby not found."),
        };
    }

    [McpServerTool(Name = HealthTool, ReadOnly = true, UseStructuredContent = true)]
    [Description("Read logged medications, their recorded doses and units, and temperatures in degrees Celsius." + TimedRange + Paging)]
    public static async Task<McpHistoryPage<McpHealthEntry>> HealthAsync(
        Guid babyId, string from, string to, McpToolPolicy policy, HealthEntryService health, IDataProtectionProvider protection,
        CancellationToken cancellationToken, string? cursor = null, int? limit = null)
    {
        var range = ParseTimedRange(from, to);
        var continuation = await StartAsync(policy, protection, HealthTool, babyId, range, cursor, limit, cancellationToken);
        return await health.ListAsync(policy.User, babyId, continuation.After, limit, cancellationToken, range) switch
        {
            ListHealthEntriesResult.Page page => continuation.Finish(page.Entries, page.Next,
                e => new McpHealthEntry(e.HealthEntry.Id, e.HealthEntry.Time, e.HealthEntry.Name,
                    e.HealthEntry.Amount, e.HealthEntry.Unit is { } unit ? HealthEntryFields.Format(unit) : null, e.HealthEntry.Temperature),
                e => new EntryCursor(e.HealthEntry.Time, e.HealthEntry.Id).Encode()),
            ListHealthEntriesResult.InvalidCursor => throw InvalidCursor(),
            _ => throw new McpException("Baby not found."),
        };
    }

    private static McpFeedEntry ProjectFeed(Feed feed, DateTimeOffset now)
    {
        var breastfeed = feed.Kind == FeedKind.Breastfeed;
        return new McpFeedEntry(feed.Id, feed.StartTime, FeedFields.Format(feed.Kind), feed.EndTime,
            breastfeed ? SideSeconds(feed, BreastSide.Left, now) : null,
            breastfeed ? SideSeconds(feed, BreastSide.Right, now) : null,
            Breastfeed.RunningSide(feed) is { } side ? FeedFields.Format(side) : null,
            feed.MilkType is { } milk ? FeedFields.Format(milk) : null, feed.AmountMl, feed.Food,
            feed.MealType is { } meal ? FeedFields.Format(meal) : null,
            feed.Reaction is { } reaction ? FeedFields.Format(reaction) : null);
    }

    private static long SideSeconds(Feed feed, BreastSide side, DateTimeOffset now) =>
        (long)Math.Max(0, Math.Floor(Breastfeed.SideDuration(feed, side, now).TotalSeconds));

    private static EntryRange<DateTimeOffset> ParseTimedRange(string from, string to)
    {
        if (!TryParseTimestamp(from, out var start) || !TryParseTimestamp(to, out var end) ||
            end <= start || end - start > TimeSpan.FromDays(90))
            throw InvalidRange();

        return new EntryRange<DateTimeOffset>(start.ToUniversalTime(), end.ToUniversalTime());
    }

    private static bool TryParseTimestamp(string value, out DateTimeOffset timestamp)
    {
        timestamp = default;
        return value is { Length: >= 20 and <= 33 }
            && (value.EndsWith('Z') || (value[^6] is '+' or '-'))
            && DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp);
    }

    private static async Task<Continuation> StartAsync<T>(
        McpToolPolicy policy, IDataProtectionProvider protection, string tool, Guid babyId, EntryRange<T> range,
        string? cursor, int? limit, CancellationToken cancellationToken)
    {
        await policy.RequireBabyAsync(babyId, cancellationToken);
        if (limit is < 1 or > EntryPaging.MaxPageSize)
            throw new McpException("The limit must be between 1 and 50.");

        var scope = JsonSerializer.Serialize(range, McpToolPolicy.Json);
        var protector = protection.CreateProtector("Nala.Mcp.History.v1", tool, babyId.ToString(), scope);
        if (cursor is null)
            return new Continuation(protector, null);

        if (cursor.Length is 0 or > 1024)
            throw InvalidCursor();

        try
        {
            return new Continuation(protector, protector.Unprotect(cursor));
        }
        catch (CryptographicException)
        {
            throw InvalidCursor();
        }
    }

    private static McpException InvalidRange() => new("Provide a valid range of at most 90 days with the end after the start.");
    private static McpException InvalidCursor() => new("Invalid cursor for this baby, category and range.");

    private sealed record Continuation(IDataProtector Protector, string? After)
    {
        public McpHistoryPage<T> Finish<TEntity, T>(
            IReadOnlyList<TEntity> entries, string? next, Func<TEntity, T> project, Func<TEntity, string> cursorOf)
        {
            var projected = entries.Select(project).ToArray();
            var result = new McpHistoryPage<T>(projected, next is null ? null : Protector.Protect(next));
            for (var count = projected.Length; count > 0; count--)
            {
                if (JsonSerializer.SerializeToUtf8Bytes(result, McpToolPolicy.Json).Length <= McpToolPolicy.MaxResponseBytes)
                    return result;

                if (count > 1)
                    result = new McpHistoryPage<T>(projected[..(count - 1)], Protector.Protect(cursorOf(entries[count - 2])));
            }

            return projected.Length == 0 ? result : throw new McpException("A history record exceeds the tool response limit.");
        }
    }
}
