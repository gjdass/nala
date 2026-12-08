using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Nala.Core.Auth;
using Nala.Sql.Auth;

namespace Nala.Api.Auth;

internal static class AuthentikLinkEndpoints
{
    private const string ReviewCookie = "__Host-nala.authentik-review";
    private static CookieOptions ReviewCookieOptions => new()
    {
        Path = "/",
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        MaxAge = AuthentikOptions.LinkLifetime,
    };

    public static void UseAuthentik(this WebApplication app, AuthentikOptions settings)
    {
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments(AuthentikOptions.Path))
            {
                await next(context);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (!settings.Enabled)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            // Compose accepts headers from its private nginx upstream. The TLS terminator overwrites this header.
            if (settings.BehindTlsProxy && context.Request.Headers["X-Forwarded-Proto"] == "https")
            {
                context.Request.Scheme = "https";
            }

            if (!context.Request.IsHttps ||
                !string.Equals(context.Request.Host.Value, settings.Origin!.Authority, StringComparison.OrdinalIgnoreCase) ||
                ((context.Request.Path == AuthentikOptions.Callback || context.Request.Path == AuthentikSignInEndpoints.Callback) &&
                    !HttpMethods.IsGet(context.Request.Method)))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            await next(context);
        });
    }

    public static void MapAuthentikLink(this IEndpointRouteBuilder endpoints)
    {
        var links = endpoints.MapGroup(AuthentikOptions.Path);
        links.MapGet("", StatusAsync);
        links.MapPost("/start", StartAsync);
        links.MapPost("/confirm", ConfirmAsync);
        links.MapPost("/cancel", CancelAsync);
    }

    private static async Task<IResult> StatusAsync(
        HttpContext context, IAntiforgery antiforgery, AuthentikLinkRepository links, TimeProvider time)
    {
        var user = AuthEndpoints.CurrentUser(context)!;
        var session = AuthEndpoints.CurrentSessionId(context.User)!.Value;
        var now = time.GetUtcNow();
        var status = await links.GetStatusAsync(user.Id, now, context.RequestAborted);
        AuthentikLinkIntent? proof = null;
        if (ReviewId(context) is { } id)
        {
            proof = status.CanLink ? await links.ReviewAsync(id, user.Id, session, now, context.RequestAborted) : null;
            if (proof is null)
            {
                await links.DiscardAsync(id, context.RequestAborted);
                context.Response.Cookies.Delete(ReviewCookie, ReviewCookieOptions);
            }
        }

        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new
        {
            status.Linked,
            status.RecoveryRequired,
            status.RecoveryExpiresAt,
            account = proof?.Label,
            reviewId = proof?.Id.ToString("N"),
            requestToken = tokens.RequestToken,
        });
    }

    private static async Task<IResult> StartAsync(
        HttpContext context, IAntiforgery antiforgery, LoginService login, AuthentikLinkRepository links, TimeProvider time,
        ILogger<AuthentikLinkRepository> logger)
    {
        if (!await ValidateFormAsync(context, antiforgery))
        {
            return Results.BadRequest();
        }

        var user = AuthEndpoints.CurrentUser(context)!;
        var session = AuthEndpoints.CurrentSessionId(context.User)!.Value;
        var password = (await context.Request.ReadFormAsync(context.RequestAborted))["password"].ToString();
        var verified = await login.LoginAsync(new LoginCommand(user.Email, password), context.RequestAborted);
        if (verified is not LoginResult.Success success || success.User.Id != user.Id)
        {
            logger.LogInformation("Authentik link password verification failed for user {UserId}", user.Id);
            return SettingsResult("failed");
        }

        var now = time.GetUtcNow();
        var id = Guid.NewGuid();
        if (!await links.BeginAsync(id, user.Id, session, now, now + AuthentikOptions.LinkLifetime, context.RequestAborted))
        {
            return SettingsResult("failed");
        }

        await DiscardReviewAsync(context, links);
        var properties = new AuthenticationProperties { RedirectUri = "/settings" };
        properties.Items[AuthentikOidc.Intent] = id.ToString("N");
        properties.Items[AuthentikOidc.Started] = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        logger.LogInformation("Authentik link started by user {UserId}", user.Id);
        try
        {
            await context.ChallengeAsync(AuthentikOptions.Scheme, properties);
            return Results.Empty;
        }
        catch (InvalidOperationException) when (!context.Response.HasStarted)
        {
            await links.DiscardUnprovedAsync(id, context.RequestAborted);
            logger.LogWarning("Unable to start Authentik linking for user {UserId}", user.Id);
            return SettingsResult("failed");
        }
    }

    internal static async Task OidcCompletedAsync(TicketReceivedContext ticket)
    {
        // The OIDC handler has finished state, correlation, signature and nonce validation at this point.
        // Handle the response ourselves so the upstream identity never becomes a Nala cookie.
        ticket.HandleResponse();
        var context = ticket.HttpContext;
        var principal = ticket.Principal!;
        var label = principal.FindFirstValue("preferred_username") ?? principal.FindFirstValue("name");
        if (!Guid.TryParseExact(ticket.Properties?.GetString(AuthentikOidc.Intent), "N", out var id))
        {
            Redirect(context, "failed");
            return;
        }

        var services = context.RequestServices;
        var links = services.GetRequiredService<AuthentikLinkRepository>();
        if (string.IsNullOrWhiteSpace(label) || label.Length > 254 || label.Any(char.IsControl))
        {
            await links.DiscardAsync(id, context.RequestAborted);
            Redirect(context, "failed");
            return;
        }

        var settings = services.GetRequiredService<AuthentikOptions>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        if (!await links.ProveAsync(id, settings.Issuer, principal.FindFirstValue("sub")!, label, now, context.RequestAborted))
        {
            Redirect(context, "failed");
            return;
        }

        context.Response.Cookies.Append(ReviewCookie, id.ToString("N"), ReviewCookieOptions);
        Redirect(context, "review");
    }

    private static async Task<IResult> ConfirmAsync(
        HttpContext context, IAntiforgery antiforgery, AuthentikLinkRepository links, TimeProvider time,
        ILogger<AuthentikLinkRepository> logger)
    {
        if (!await ValidateFormAsync(context, antiforgery))
        {
            return Results.BadRequest();
        }

        if (await PresentedReviewIdAsync(context) is not { } id)
        {
            return SettingsResult("failed");
        }

        var user = AuthEndpoints.CurrentUser(context)!;
        var session = AuthEndpoints.CurrentSessionId(context.User)!.Value;
        var linked = await links.ConfirmAsync(id, user.Id, session, time.GetUtcNow(), context.RequestAborted);
        if (!linked)
        {
            await links.DiscardAsync(id, context.RequestAborted);
        }

        context.Response.Cookies.Delete(ReviewCookie, ReviewCookieOptions);
        logger.LogInformation("Authentik link confirmation for user {UserId}: {Outcome}", user.Id, linked ? "linked" : "failed");
        return SettingsResult(linked ? "linked" : "failed");
    }

    private static async Task<IResult> CancelAsync(HttpContext context, IAntiforgery antiforgery, AuthentikLinkRepository links)
    {
        if (!await ValidateFormAsync(context, antiforgery))
        {
            return Results.BadRequest();
        }

        if (await PresentedReviewIdAsync(context) is not { } id)
        {
            return SettingsResult("failed");
        }

        await links.DiscardAsync(id, context.RequestAborted);
        context.Response.Cookies.Delete(ReviewCookie, ReviewCookieOptions);
        return SettingsResult("cancelled");
    }

    private static async Task DiscardReviewAsync(HttpContext context, AuthentikLinkRepository links)
    {
        if (ReviewId(context) is { } id)
        {
            await links.DiscardAsync(id, context.RequestAborted);
            context.Response.Cookies.Delete(ReviewCookie, ReviewCookieOptions);
        }
    }

    private static async Task<Guid?> PresentedReviewIdAsync(HttpContext context)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        return Guid.TryParseExact(form["reviewId"], "N", out var id) && id == ReviewId(context) ? id : null;
    }

    private static Guid? ReviewId(HttpContext context) =>
        Guid.TryParseExact(context.Request.Cookies[ReviewCookie], "N", out var id) ? id : null;

    internal static async Task<bool> ValidateFormAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (!context.Request.HasFormContentType)
        {
            return false;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private static IResult SettingsResult(string outcome) => new SettingsRedirect(outcome);

    internal static void Redirect(HttpContext context, string outcome)
    {
        context.Response.StatusCode = StatusCodes.Status303SeeOther;
        context.Response.Headers.Location = "/settings?authentik=" + outcome;
    }

    private sealed record SettingsRedirect(string Outcome) : IResult
    {
        public Task ExecuteAsync(HttpContext context)
        {
            Redirect(context, Outcome);
            return Task.CompletedTask;
        }
    }
}
