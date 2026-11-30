using ModelContextProtocol.AspNetCore;
using Nala.Core.Integrations;
using OpenIddict.Abstractions;

namespace Nala.Api.Integrations;

internal static class McpTransport
{
    public static void UseMcpTransport(this WebApplication app, McpOptions options)
    {
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (!path.StartsWithSegments("/api/oauth") && !path.StartsWithSegments("/.well-known") &&
                !path.StartsWithSegments(McpOptions.Path) && !path.StartsWithSegments("/api/integrations"))
            {
                await next(context);
                return;
            }

            // The only upstream API caller in Compose is nginx. Its HTTPS proxy must overwrite this header.
            if (options.BehindTlsProxy && context.Request.Headers["X-Forwarded-Proto"] == "https")
            {
                context.Request.Scheme = "https";
            }

            if (!context.Request.IsHttps ||
                !string.Equals(context.Request.Host.Value, options.Origin!.Authority, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";

            if (path.StartsWithSegments(McpOptions.Path) &&
                (context.Request.Query.ContainsKey("access_token") ||
                (context.Request.Headers.TryGetValue("Origin", out var origin) &&
                    origin != options.Origin.GetLeftPart(UriPartial.Authority))))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (path == McpOptions.AuthorizePath || path == McpOptions.TokenPath)
            {
                var registration = context.RequestServices.GetRequiredService<McpClientRegistration>();
                var clients = context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();
                await registration.EnsureAsync(clients, options, context.RequestAborted);
            }

            await next(context);
        });
    }

    public static void AddMcpTransport(this IServiceCollection services)
    {
        services.AddScoped<IntegrationGrantService>();
        services.AddSingleton<ConsentTickets>();
        services.AddSingleton<McpGrantLimiter>();
        services.AddScoped<McpToolPolicy>();
        services.AddMcpServer().WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithRequestFilters(filters => filters.AddCallToolFilter(next =>
                (context, cancellationToken) => McpToolPolicy.FilterAsync(context, next, cancellationToken)))
            .WithTools<ListBabiesTool>(McpToolPolicy.Json)
            .WithTools<McpProfileTool>(McpToolPolicy.Json)
            .WithTools<McpHistoryTools>(McpToolPolicy.Json)
            .WithTools<McpTrendTools>(McpToolPolicy.Json);
    }
}
