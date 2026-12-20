using Nala.Api.Auth;
using Nala.Api.Feeds;
using Nala.Api.Pumps;
using Nala.Api.Sleeps;
using Nala.Core.Entries;

namespace Nala.Api.Live;

/// <summary>The live entries of the babies of the caller's families, per section with timers, oldest start first.</summary>
public sealed record LiveResponse(IEnumerable<FeedResponse> Feeds, IEnumerable<SleepResponse> Sleeps, IEnumerable<PumpResponse> Pumps);

/// <summary>What devices poll to see other devices' timers: one call for every section (spec 04 Live sync).</summary>
public static class LiveEndpoints
{
    public static IEndpointRouteBuilder MapNalaLive(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/live", LiveAsync);
        return endpoints;
    }

    private static async Task<IResult> LiveAsync(
        LiveService live, HttpContext context, CancellationToken cancellationToken)
    {
        var entries = await live.ListAsync(AuthEndpoints.CurrentUser(context)!, cancellationToken);
        return Results.Ok(new LiveResponse(
            entries.Feeds.Select(FeedEndpoints.ToResponse),
            entries.Sleeps.Select(SleepEndpoints.ToResponse),
            entries.Pumps.Select(PumpEndpoints.ToResponse)));
    }
}
