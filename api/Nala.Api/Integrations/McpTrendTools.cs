using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Nala.Core.GrowthEntries;
using Nala.Core.Trends;

namespace Nala.Api.Integrations;

public sealed record McpTrendDays<T>(IReadOnlyList<T> Days);

public sealed record McpGrowthTrends(IReadOnlyList<GrowthTrendPoint> Measurements, IReadOnlyList<McpGrowthMilestone> Milestones);

public sealed record McpGrowthMilestone(DateOnly Date, string Milestone, string? Title);

[McpServerToolType]
public sealed class McpTrendTools
{
    private const string Dates = " Use inclusive from and to calendar dates (YYYY-MM-DD), up to 366 days.";
    private const string TimedDates = Dates + " Set tz to an IANA time zone such as America/Toronto. Days without data are omitted.";

    [McpServerTool(Name = "get_feed_trends", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read daily feed counts, bottle volumes in ml, breastfeed seconds and gaps between feeds." + TimedDates)]
    public static async Task<McpTrendDays<FeedTrendDay>> FeedsAsync(
        Guid babyId, string from, string to, string tz, McpToolPolicy policy, TrendService trends, CancellationToken cancellationToken)
    {
        await policy.RequireBabyAsync(babyId, cancellationToken);
        return Days(await trends.FeedsAsync(policy.User, babyId, from, to, tz, cancellationToken, bounded: true));
    }

    [McpServerTool(Name = "get_sleep_trends", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read daily sleep totals and longest sleep in seconds." + TimedDates)]
    public static async Task<McpTrendDays<SleepTrendDay>> SleepsAsync(
        Guid babyId, string from, string to, string tz, McpToolPolicy policy, TrendService trends, CancellationToken cancellationToken)
    {
        await policy.RequireBabyAsync(babyId, cancellationToken);
        return Days(await trends.SleepsAsync(policy.User, babyId, from, to, tz, cancellationToken, bounded: true));
    }

    [McpServerTool(Name = "get_diaper_trends", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read daily wet, dirty and total diaper counts." + TimedDates)]
    public static async Task<McpTrendDays<DiaperTrendDay>> DiapersAsync(
        Guid babyId, string from, string to, string tz, McpToolPolicy policy, TrendService trends, CancellationToken cancellationToken)
    {
        await policy.RequireBabyAsync(babyId, cancellationToken);
        return Days(await trends.DiapersAsync(policy.User, babyId, from, to, tz, cancellationToken, bounded: true));
    }

    [McpServerTool(Name = "get_pump_trends", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read daily pumping counts and totals per side in ml." + TimedDates)]
    public static async Task<McpTrendDays<PumpTrendDay>> PumpsAsync(
        Guid babyId, string from, string to, string tz, McpToolPolicy policy, TrendService trends, CancellationToken cancellationToken)
    {
        await policy.RequireBabyAsync(babyId, cancellationToken);
        return Days(await trends.PumpsAsync(policy.User, babyId, from, to, tz, cancellationToken, bounded: true));
    }

    [McpServerTool(Name = "get_growth_trends", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read dated growth measurements in grams and centimetres, recorded birth measurements and milestones." + Dates)]
    public static async Task<McpGrowthTrends> GrowthAsync(
        Guid babyId, string from, string to, McpToolPolicy policy, TrendService trends, CancellationToken cancellationToken)
    {
        await policy.RequireBabyAsync(babyId, cancellationToken);
        return await trends.GrowthAsync(policy.User, babyId, from, to, cancellationToken, bounded: true) switch
        {
            GrowthTrendResult.Found { Trends: var result } => new McpGrowthTrends(result.Measurements,
                result.Milestones.Select(m => new McpGrowthMilestone(m.Date, GrowthEntryFields.FormatMilestone(m.Milestone), m.Title)).ToList()),
            GrowthTrendResult.LimitExceeded => throw new McpException(McpToolPolicy.NarrowerRange),
            GrowthTrendResult.Invalid invalid => throw Invalid(invalid.Errors),
            _ => throw new McpException("Baby not found."),
        };
    }

    private static McpTrendDays<T> Days<T>(TrendResult<T> result) => result switch
    {
        TrendResult<T>.Days days => new McpTrendDays<T>(days.Items),
        TrendResult<T>.LimitExceeded => throw new McpException(McpToolPolicy.NarrowerRange),
        TrendResult<T>.Invalid invalid => throw Invalid(invalid.Errors),
        _ => throw new McpException("Baby not found."),
    };

    private static McpException Invalid(IReadOnlyDictionary<string, string> errors) =>
        new("Invalid trend query fields: " + string.Join(", ", errors.Keys) + ".");
}
