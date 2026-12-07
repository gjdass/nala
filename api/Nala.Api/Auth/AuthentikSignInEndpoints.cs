using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Nala.Core.Auth;
using Nala.Sql;
using Nala.Sql.Auth;

namespace Nala.Api.Auth;

internal static class AuthentikSignInEndpoints
{
    internal const string Scheme = "AuthentikSignIn";
    private const string Start = AuthentikOptions.Path + "/sign-in";
    internal const string Callback = Start + "/callback";
    private const string Login = "/login";

    public static void MapAuthentikSignIn(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet(Start, StartAsync).AllowAnonymous();

    private static async Task StartAsync(HttpContext context, TimeProvider time, ILoggerFactory loggerFactory)
    {
        // Only a Nala page or an explicitly entered URL should initiate sign-in. Older browsers
        // can omit fetch metadata; OIDC state and correlation still bind the response to this browser.
        if (context.Request.Headers["Sec-Fetch-Site"].ToString() is not ("" or "same-origin" or "none"))
        {
            Redirect(context, signedIn: false);
            return;
        }

        if (AuthEndpoints.CurrentUser(context) is not null)
        {
            Redirect(context, signedIn: true);
            return;
        }

        try
        {
            await context.ChallengeAsync(Scheme, new AuthenticationProperties
            {
                RedirectUri = Login,
                ExpiresUtc = time.GetUtcNow() + AuthentikOptions.LinkLifetime,
            });
        }
        catch (InvalidOperationException) when (!context.Response.HasStarted)
        {
            loggerFactory.CreateLogger(nameof(AuthentikSignInEndpoints)).LogWarning("Unable to start Authentik sign-in.");
            Redirect(context, signedIn: false);
        }
    }

    internal static async Task OidcCompletedAsync(TicketReceivedContext ticket)
    {
        // The handler validated state, correlation, the ID token and nonce before issuing this ticket.
        ticket.HandleResponse();
        var context = ticket.HttpContext;
        var services = context.RequestServices;
        var time = services.GetRequiredService<TimeProvider>();
        if (ticket.Properties?.ExpiresUtc is not { } expiry || expiry <= time.GetUtcNow())
        {
            Redirect(context, signedIn: false);
            return;
        }

        var cancellationToken = context.RequestAborted;
        var settings = services.GetRequiredService<AuthentikOptions>();
        var db = services.GetRequiredService<NalaDbContext>();
        var links = services.GetRequiredService<AuthentikLinkRepository>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await links.LockLinkedUserAsync(settings.Issuer, ticket.Principal!.FindFirstValue("sub")!, cancellationToken);
        if (user is null)
        {
            Redirect(context, signedIn: false);
            return;
        }

        var session = await services.GetRequiredService<SessionService>().StartAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await AuthEndpoints.IssueSessionCookieAsync(context, session);
        Redirect(context, signedIn: true);
    }

    internal static void Redirect(HttpContext context, bool signedIn)
    {
        context.Response.StatusCode = StatusCodes.Status303SeeOther;
        // Always let Angular fetch auth state from a fresh same-origin page, even after success.
        context.Response.Headers.Location = Login + (signedIn ? "?authentik=returned" : "?authentik=failed");
    }
}
