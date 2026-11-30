using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Nala.Core.Babies;
using Nala.Core.Families;
using Nala.Core.Integrations;
using Nala.Core.Users;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Nala.Api.Integrations;

public sealed class McpToolPolicy(
    IntegrationGrantService grants, FamilyAccess familyAccess, McpGrantLimiter limiter, TimeProvider time,
    ILogger<McpToolPolicy> logger)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };
    internal const int MaxResponseBytes = 64 * 1024;
    internal const string NarrowerRange = "The result exceeds the tool limit. Request a narrower date range.";

    internal IntegrationGrant Grant { get; private set; } = null!;
    internal User User { get; private set; } = null!;
    private Guid? readBabyId;

    internal static async ValueTask<CallToolResult> FilterAsync(
        RequestContext<CallToolRequestParams> context,
        McpRequestHandler<CallToolRequestParams, CallToolResult> next,
        CancellationToken cancellationToken) =>
        await context.Services!.GetRequiredService<McpToolPolicy>().RunAsync(context, next, cancellationToken);

    internal async Task<Baby> RequireBabyAsync(Guid babyId, CancellationToken cancellationToken)
    {
        var access = await familyAccess.ForBabyAsync(User, babyId, cancellationToken);
        if (access is null || access.Baby.FamilyId != Grant.FamilyId)
            throw new McpException("Baby not found.");

        readBabyId = babyId;
        return access.Baby;
    }

    private async ValueTask<CallToolResult> RunAsync(
        RequestContext<CallToolRequestParams> context,
        McpRequestHandler<CallToolRequestParams, CallToolResult> next,
        CancellationToken cancellationToken)
    {
        var tool = (context.MatchedPrimitive as McpServerTool)?.ProtocolTool.Name;
        var started = Stopwatch.GetTimestamp();
        var timestamp = time.GetUtcNow();
        var outcome = "error";
        try
        {
            if (tool is null)
                return Error("Unknown tool.");

            var principal = context.User;
            if (principal is null || !principal.HasScope(McpOptions.Scope) ||
                !Guid.TryParse(principal.GetClaim(Claims.Subject), out var userId) ||
                principal.GetAuthorizationId() is not { } authorizationId ||
                await grants.FindActiveReadAsync(authorizationId, userId, cancellationToken) is not { } caller)
            {
                outcome = "denied";
                return Error("This connection no longer has access.");
            }

            (Grant, User) = caller;
            using var lease = limiter.TryAcquire(Grant.Id, out var rejection);
            if (lease is null)
            {
                outcome = "throttled";
                return Error(rejection!);
            }

            var result = await next(context, cancellationToken);
            if (result.IsError == true)
                return result;

            if (!await grants.IsCurrentAsync(Grant, cancellationToken))
            {
                outcome = "denied";
                return Error("This connection no longer has access.");
            }

            if (readBabyId is { } babyId)
                await RequireBabyAsync(babyId, cancellationToken);

            if (result.StructuredContent is { } data && JsonSerializer.SerializeToUtf8Bytes(data, Json).Length > MaxResponseBytes)
            {
                outcome = "response_limit";
                return Error(tool.EndsWith("_trends", StringComparison.Ordinal) ? NarrowerRange : "The result exceeds the tool response limit.");
            }

            outcome = "success";
            return result;
        }
        catch (McpException exception) when (exception is not McpProtocolException)
        {
            return Error(exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = "cancelled";
            throw;
        }
        finally
        {
            logger.LogInformation("MCP tool {Tool} {Outcome} at {Timestamp:O} duration {DurationMs:F1} ms",
                tool ?? "unknown", outcome, timestamp, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private static CallToolResult Error(string message) => new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}

public sealed class McpGrantLimiter(TimeProvider time)
{
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, Usage> usage = [];
    private DateTimeOffset nextSweep;

    internal IDisposable? TryAcquire(Guid grantId, out string? error)
    {
        lock (gate)
        {
            var now = time.GetUtcNow();
            var cutoff = now.AddMinutes(-1);
            if (now >= nextSweep)
            {
                foreach (var (id, old) in usage)
                {
                    if (old.Running == 0 && old.Calls.Last() <= cutoff)
                        usage.Remove(id);
                }
                nextSweep = now.AddMinutes(1);
            }

            if (!usage.TryGetValue(grantId, out var entry))
                usage[grantId] = entry = new Usage();

            while (entry.Calls.TryPeek(out var call) && call <= cutoff)
                entry.Calls.Dequeue();

            if (entry.Calls.Count >= 60)
            {
                error = "The connection's tool rate limit was reached. Try again shortly.";
                return null;
            }

            if (entry.Running >= 2)
            {
                error = "The connection already has two tool calls running. Try again shortly.";
                return null;
            }

            entry.Calls.Enqueue(now);
            entry.Running++;
            error = null;
            return new Lease(this, entry);
        }
    }

    private sealed class Usage
    {
        public Queue<DateTimeOffset> Calls { get; } = new();
        public int Running { get; set; }
    }

    private sealed class Lease(McpGrantLimiter owner, Usage usage) : IDisposable
    {
        public void Dispose()
        {
            lock (owner.gate)
                usage.Running--;
        }
    }
}
