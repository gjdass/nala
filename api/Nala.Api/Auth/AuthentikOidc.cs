using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Nala.Sql.Auth;

namespace Nala.Api.Auth;

internal static class AuthentikOidc
{
    internal const string Intent = "authentik.intent";
    internal const string Started = "authentik.started";

    public static void AddAuthentik(this IServiceCollection services, AuthentikOptions settings)
    {
        services.AddSingleton(settings);
        services.AddScoped<AuthentikLinkRepository>();
        if (!settings.Enabled)
        {
            return;
        }

        services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
        var authentication = services.AddAuthentication();
        authentication.AddOpenIdConnect(AuthentikOptions.Scheme, options => Configure(options, settings, linking: true));
        authentication.AddOpenIdConnect(AuthentikSignInEndpoints.Scheme, options => Configure(options, settings, linking: false));
    }

    private static void Configure(OpenIdConnectOptions options, AuthentikOptions settings, bool linking)
    {
        options.Authority = settings.Issuer;
        options.ClientId = settings.ClientId;
        options.ClientSecret = settings.ClientSecret;
        options.CallbackPath = linking ? AuthentikOptions.Callback : AuthentikSignInEndpoints.Callback;
        options.RemoteSignOutPath = PathString.Empty;
        options.SignedOutCallbackPath = PathString.Empty;
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.UsePkce = true;
        options.RequireHttpsMetadata = true;
        options.SaveTokens = false;
        options.MapInboundClaims = false;
        options.RemoteAuthenticationTimeout = AuthentikOptions.LinkLifetime;
        options.ProtocolValidator.NonceLifetime = AuthentikOptions.LinkLifetime;
        options.Scope.Clear();
        options.Scope.Add("openid");
        if (linking)
        {
            options.Scope.Add("profile");
        }
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.TokenValidationParameters.ValidAudience = settings.ClientId;
        options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience = false;
        options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
        options.TokenValidationParameters.IssuerValidator = (issuer, _, _) => issuer == settings.Issuer
            ? issuer
            : throw new SecurityTokenInvalidIssuerException("Unexpected Authentik issuer.");

        options.Events = new OpenIdConnectEvents
        {
            OnRedirectToIdentityProvider = context =>
            {
                if (linking)
                {
                    context.ProtocolMessage.Prompt = OpenIdConnectPrompt.Login;
                    context.ProtocolMessage.MaxAge = "0";
                }
                return Task.CompletedTask;
            },
            OnMessageReceived = context =>
            {
                if (!string.IsNullOrEmpty(context.ProtocolMessage.IdToken) ||
                    !string.IsNullOrEmpty(context.ProtocolMessage.AccessToken))
                {
                    context.Fail("Authentik must return tokens through the code exchange.");
                }
                return Task.CompletedTask;
            },
            OnAuthorizationCodeReceived = context =>
            {
                // Correlation has passed. Preserve the binding even if redemption fails.
                context.HttpContext.Items[Intent] = context.Properties?.GetString(Intent);
                return Task.CompletedTask;
            },
            OnTokenValidated = context => ValidateProofAsync(context, settings, linking),
            OnTicketReceived = linking ? AuthentikLinkEndpoints.OidcCompletedAsync : AuthentikSignInEndpoints.OidcCompletedAsync,
            OnRemoteFailure = async context =>
            {
                context.HandleResponse();
                var http = context.HttpContext;
                if (!linking)
                {
                    AuthentikSignInEndpoints.Redirect(http, signedIn: false);
                    return;
                }
                var candidate = http.Items[Intent] as string ?? context.Properties?.GetString(Intent);
                if (Guid.TryParseExact(candidate, "N", out var id))
                {
                    await http.RequestServices.GetRequiredService<AuthentikLinkRepository>()
                        .DiscardUnprovedAsync(id, http.RequestAborted);
                }
                AuthentikLinkEndpoints.Redirect(http, "failed");
            },
        };
    }

    private static async Task ValidateProofAsync(TokenValidatedContext context, AuthentikOptions settings, bool linking)
    {
        var metadata = await context.Options.ConfigurationManager!.GetConfigurationAsync(context.HttpContext.RequestAborted);
        var principal = context.Principal;
        var time = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
        var authTime = principal?.FindFirstValue("auth_time");
        var started = context.Properties?.GetString(Started);
        var authorizedParty = principal?.FindAll("azp").Select(claim => claim.Value).ToArray() ?? [];
        var audiences = principal?.FindAll("aud").Count() ?? 0;
        var subject = principal?.FindFirstValue("sub");
        if (metadata.Issuer != settings.Issuer)
        {
            context.Fail("Unexpected Authentik discovery issuer.");
        }
        // The handler validates any signature present. Code-flow validation can accept unsigned
        // ID tokens by default, so also require that the validated token actually had one.
        else if (string.IsNullOrEmpty(context.SecurityToken.RawSignature))
        {
            context.Fail("An Authentik ID token must carry a validated signature.");
        }
        else if (authorizedParty.Length > 1 ||
            (authorizedParty.Length == 1 && authorizedParty[0] != settings.ClientId) ||
            (audiences > 1 && authorizedParty.Length == 0))
        {
            context.Fail("Invalid Authentik authorized party.");
        }
        else if (linking && (!long.TryParse(authTime, NumberStyles.None, CultureInfo.InvariantCulture, out var authenticatedAt) ||
            !long.TryParse(started, NumberStyles.None, CultureInfo.InvariantCulture, out var startedAt) ||
            authenticatedAt < startedAt - 30 || authenticatedAt > time.GetUtcNow().ToUnixTimeSeconds() + 30))
        {
            context.Fail("Authentik did not return a fresh identity proof.");
        }
        else if (subject is not { Length: > 0 and <= 255 } || subject.Any(character => character <= ' ' || character >= '\u007f'))
        {
            context.Fail("Invalid Authentik subject.");
        }
    }
}
