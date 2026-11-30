using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Nala.Api.Auth;
using Nala.Core.Families;
using Nala.Core.Integrations;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Nala.Api.Integrations;

internal static class IntegrationEndpoints
{
    private const string Issuer = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    public static void MapIntegrations(this WebApplication app)
    {
        app.MapGet(McpOptions.MetadataPath, (McpOptions options) => Results.Json(new
        {
            resource = options.Resource,
            authorization_servers = new[] { options.Origin!.AbsoluteUri },
            scopes_supported = new[] { McpOptions.Scope },
            bearer_methods_supported = new[] { "header" },
        })).AllowAnonymous();

        app.MapMethods(McpOptions.AuthorizePath, ["GET", "POST"], AuthorizeAsync).AllowAnonymous();
        app.MapPost(McpOptions.TokenPath, ExchangeAsync).AllowAnonymous();

        var browser = app.MapGroup("/api/integrations");
        browser.MapGet("/consent", ReviewAsync).AllowAnonymous();
        browser.MapGet("", ListAsync);
        browser.MapDelete("/{id:guid}", RevokeAsync);
        app.MapMcp(McpOptions.Path).RequireAuthorization(McpOptions.ReadPolicy);
        // The stateless SDK transport only maps POST. Discovery probes still need the bearer challenge.
        app.MapMethods(McpOptions.Path, ["GET", "DELETE"], (HttpContext context) =>
        {
            context.Response.Headers.Allow = HttpMethods.Post;
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }).RequireAuthorization(McpOptions.ReadPolicy);
    }

    private static async Task<IResult> AuthorizeAsync(HttpContext context, McpOptions options, ConsentTickets tickets,
        IAntiforgery antiforgery, IOpenIddictApplicationManager applications, IOpenIddictAuthorizationManager authorizations,
        IntegrationGrantService grants, CancellationToken cancellationToken)
    {
        var request = context.GetOpenIddictServerRequest()!;
        if (McpClient.Find(request.ClientId) is not { } client || request.RedirectUri != client.Callback)
        {
            return Results.BadRequest();
        }

        if (!request.GetResources().SequenceEqual([options.Resource]) || !request.HasScope(McpOptions.Scope))
        {
            return Reject(Errors.InvalidTarget);
        }

        if (HttpMethods.IsGet(context.Request.Method))
        {
            if (context.Request.QueryString.Value?.Length > 4000)
            {
                return Results.BadRequest();
            }

            var ticket = tickets.Create(ConsentRequest.FromOAuth(request));
            return Results.Redirect(QueryHelpers.AddQueryString("/integrations/consent", "request", ticket));
        }

        var user = AuthEndpoints.CurrentUser(context);
        var sessionId = AuthEndpoints.CurrentSessionId(context.User);
        if (user?.PasswordHash is not { } passwordHash || sessionId is null)
        {
            return Results.Unauthorized();
        }

        var form = await context.Request.ReadFormAsync(cancellationToken);
        if (tickets.Read(form[ConsentRequest.ReviewField]) is not { } review || review.SessionId != sessionId ||
            review.CredentialStamp != CredentialStamp(passwordHash) || !review.Matches(request))
        {
            return Results.BadRequest();
        }

        try { await antiforgery.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(); }

        if (form["decision"] == "deny")
        {
            return Reject(Errors.AccessDenied);
        }

        if (form["decision"] != "allow" || !Guid.TryParse(form["familyId"], out var familyId))
        {
            return Results.BadRequest();
        }

        var application = await applications.FindByClientIdAsync(client.Id, cancellationToken);
        var applicationId = await applications.GetIdAsync(application!, cancellationToken);
        var subject = user.Id.ToString();
        var identity = new ClaimsIdentity(Issuer).SetClaim(Claims.Subject, subject);
        identity.SetScopes(request.GetScopes());
        identity.SetResources(options.Resource);
        var authorization = await authorizations.CreateAsync(identity, subject, applicationId!,
            AuthorizationTypes.Permanent, identity.GetScopes(), cancellationToken);
        var authorizationId = (await authorizations.GetIdAsync(authorization, cancellationToken))!;
        if (!await grants.ApproveAsync(user, sessionId.Value, familyId, client.Id, authorizationId, cancellationToken))
        {
            await authorizations.DeleteAsync(authorization, cancellationToken);
            return Reject(Errors.AccessDenied);
        }

        identity.SetAuthorizationId(authorizationId);
        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: Issuer);
    }

    private static async Task<IResult> ReviewAsync(string? request, HttpContext context, ConsentTickets tickets,
        IAntiforgery antiforgery, FamilyService families, CancellationToken cancellationToken)
    {
        if (tickets.Read(request) is not { SessionId: null } consent)
        {
            return Results.NotFound();
        }

        var user = AuthEndpoints.CurrentUser(context);
        var session = AuthEndpoints.CurrentSessionId(context.User);
        if (user?.PasswordHash is not { } passwordHash || session is null)
        {
            return Results.Ok(new ConsentReview(consent.Client.Name, null, [], []));
        }

        var rows = await families.ListAsync(user, cancellationToken);
        var fields = new Dictionary<string, string>(consent.Parameters)
        {
            [ConsentRequest.ReviewField] = tickets.Create(consent with
            {
                SessionId = session,
                CredentialStamp = CredentialStamp(passwordHash),
            }),
            [ConsentRequest.AntiforgeryField] = antiforgery.GetAndStoreTokens(context).RequestToken!,
        };

        return Results.Ok(new ConsentReview(consent.Client.Name, AuthEndpoints.ToResponse(user),
            rows.Select(family => new ConsentFamily(family.Family.Id, family.Family.Name)).ToArray(), fields));
    }

    private static async Task<IResult> ExchangeAsync(HttpContext context, IntegrationGrantService grants,
        CancellationToken cancellationToken)
    {
        var principal = (await context.AuthenticateAsync(Issuer)).Principal;
        if (principal is null || !Guid.TryParse(principal.GetClaim(Claims.Subject), out var userId) ||
            principal.GetAuthorizationId() is not { } authorizationId ||
            await grants.FindActiveAsync(authorizationId, userId, cancellationToken) is not { } grant ||
            grant.ClientId != context.GetOpenIddictServerRequest()!.ClientId)
        {
            return Reject(Errors.InvalidGrant);
        }

        return Results.SignIn(principal, authenticationScheme: Issuer);
    }

    private static async Task<IResult> ListAsync(HttpContext context, IntegrationGrantService grants, CancellationToken cancellationToken)
    {
        var rows = await grants.ListAsync(AuthEndpoints.CurrentUser(context)!, cancellationToken);
        return Results.Ok(rows.Select(row => new
        {
            row.Id,
            ClientName = McpClient.Find(row.ClientId)!.Name,
            row.FamilyName,
        }));
    }

    private static async Task<IResult> RevokeAsync(Guid id, HttpContext context, IntegrationGrantService grants,
        CancellationToken cancellationToken) =>
        await grants.RevokeAsync(AuthEndpoints.CurrentUser(context)!, id, cancellationToken)
            ? Results.NoContent() : Results.NotFound();

    private static string CredentialStamp(string passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));

    private static IResult Reject(string error) => Results.Forbid(new AuthenticationProperties(
        new Dictionary<string, string?> { [OpenIddictServerAspNetCoreConstants.Properties.Error] = error }), [Issuer]);

    private sealed record ConsentReview(string ClientName, CurrentUserResponse? Account,
        ConsentFamily[] Families, Dictionary<string, string> Fields);
    private sealed record ConsentFamily(Guid Id, string Name);
}
