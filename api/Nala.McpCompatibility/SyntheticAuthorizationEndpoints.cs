using Microsoft.AspNetCore;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Nala.McpCompatibility;

internal static class SyntheticAuthorizationEndpoints
{
    public const string Cookie = "TrialBrowser";
    private const string Issuer = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;
    private const string Subject = "synthetic-caregiver";

    public static void Map(WebApplication app)
    {
        app.MapGet(OAuthConfiguration.MetadataPath, (TrialOptions options) => Results.Json(new
        {
            resource = options.Resource,
            authorization_servers = new[] { options.Origin + "/" },
            scopes_supported = new[] { OAuthConfiguration.Scope },
            bearer_methods_supported = new[] { "header" },
        }));
        app.MapMethods("/api/oauth/authorize", ["GET", "POST"], Authorize);
        app.MapGet("/api/trial/revoke", (HttpContext context, IAntiforgery csrf) =>
            Form(context, csrf, "Revoke all access to the synthetic record", "<button>Revoke</button>"))
            .RequireAuthorization(Cookie);
        app.MapPost("/api/trial/revoke", Revoke).RequireAuthorization(Cookie);
    }

    private static async Task<IResult> Authorize(HttpContext context, TrialOptions options,
        IAntiforgery csrf, IOpenIddictApplicationManager clients, IOpenIddictAuthorizationManager grants)
    {
        var request = context.GetOpenIddictServerRequest()!;
        var cancellation = context.RequestAborted;
        if (!request.GetResources().SequenceEqual([options.Resource]) || !request.HasScope(OAuthConfiguration.Scope))
            return Reject(Errors.InvalidTarget, "Request the configured MCP resource and read scope.");

        var client = await clients.FindByClientIdAsync(request.ClientId!, cancellation);
        if (client is null)
            return Results.BadRequest();

        // Pin callback URIs from the published metadata at trial setup, with no runtime
        // fetch of URLs supplied by an authorization request.
        var approvedClient = options.Clients.FirstOrDefault(candidate => candidate.Id == request.ClientId &&
            candidate.Redirect == request.RedirectUri);
        if (approvedClient is null)
            return Results.BadRequest();

        var name = await clients.GetDisplayNameAsync(client, cancellation) ?? "Connector";
        if (HttpMethods.IsGet(context.Request.Method))
            return Form(context, csrf, $"Allow {name} to read the synthetic record?",
                """<label>Trial password <input name="password" type="password" required></label><button>Sign in and allow</button>""",
                context.Request.Query.SelectMany(pair => pair.Value.Select(value =>
                    $"""<input type="hidden" name="{WebUtility.HtmlEncode(pair.Key)}" value="{WebUtility.HtmlEncode(value)}">""")),
                new Uri(approvedClient.Redirect).GetLeftPart(UriPartial.Authority));

        try { await csrf.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(); }

        var form = await context.Request.ReadFormAsync(cancellation);
        var password = form["password"].ToString();
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(password)),
                SHA256.HashData(Encoding.UTF8.GetBytes(options.Password))))
            return Results.Unauthorized();

        var browser = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Subject)], Cookie));
        await context.SignInAsync(Cookie, browser);

        var identity = new ClaimsIdentity(Issuer).SetClaim(Claims.Subject, Subject);
        identity.SetScopes(request.GetScopes());
        identity.SetResources(options.Resource);
        var applicationId = await clients.GetIdAsync(client, cancellation);
        var grant = await grants.CreateAsync(identity, Subject, applicationId!, AuthorizationTypes.Permanent,
            identity.GetScopes(), cancellation);
        identity.SetAuthorizationId(await grants.GetIdAsync(grant, cancellation));
        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: Issuer);
    }

    private static async Task<IResult> Revoke(HttpContext context, IAntiforgery csrf,
        IOpenIddictAuthorizationManager grants)
    {
        try { await csrf.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(); }

        await foreach (var grant in grants.FindBySubjectAsync(Subject, context.RequestAborted))
            await grants.TryRevokeAsync(grant, context.RequestAborted);
        return Results.NoContent();
    }

    private static IResult Reject(string error, string description) => Results.Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }), [Issuer]);

    private static IResult Form(HttpContext context, IAntiforgery csrf, string heading, string fields,
        IEnumerable<string>? hidden = null, string? callbackOrigin = null)
    {
        var token = csrf.GetAndStoreTokens(context);
        // Chromium applies form-action to the OAuth redirect after a successful POST.
        var formTargets = callbackOrigin is null ? "'self'" : $"'self' {callbackOrigin}";
        context.Response.Headers.ContentSecurityPolicy = $"default-src 'none'; frame-ancestors 'none'; form-action {formTargets}";
        return Results.Content($"""
            <!doctype html>
            <html lang="en">
            <meta charset="utf-8">
            <title>Nala connector trial</title>
            <h1>{WebUtility.HtmlEncode(heading)}</h1>
            <form method="post">
              <input type="hidden" name="__RequestVerificationToken" value="{WebUtility.HtmlEncode(token.RequestToken)}">
              {string.Concat(hidden ?? [])}
              {fields}
            </form>
            """, "text/html");
    }
}
