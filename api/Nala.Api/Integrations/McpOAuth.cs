using Microsoft.IdentityModel.Tokens;
using Nala.Core.Integrations;
using Nala.Sql;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Nala.Api.Integrations;

internal static class McpOAuth
{
    public static void AddMcpOAuth(this IServiceCollection services, McpOptions settings)
    {
        services.AddSingleton<McpKeys>();
        services.AddSingleton<McpClientRegistration>();
        services.AddHttpContextAccessor();
        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "__Host-nala-consent";
            options.Cookie.Path = "/";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        });
        services.AddAuthorizationBuilder().AddPolicy(McpOptions.ReadPolicy, policy => policy
            .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.HasScope(McpOptions.Scope)));

        services.AddOpenIddict()
            .AddCore(options =>
            {
                options.DisableEntityCaching();
                options.UseEntityFrameworkCore().UseDbContext<NalaDbContext>();
            })
            .AddServer(builder =>
            {
                builder.SetIssuer(settings.Origin!)
                    .SetConfigurationEndpointUris(".well-known/oauth-authorization-server", ".well-known/openid-configuration")
                    .SetAuthorizationEndpointUris(McpOptions.AuthorizePath.TrimStart('/'))
                    .SetTokenEndpointUris(McpOptions.TokenPath.TrimStart('/'))
                    .AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .RequireProofKeyForCodeExchange()
                    .RegisterScopes(McpOptions.Scope)
                    .SetAccessTokenLifetime(TimeSpan.FromMinutes(5))
                    .SetRefreshTokenLifetime(null)
                    .SetRefreshTokenReuseLeeway(null);

                builder.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough();
                builder.AddEventHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>(handler => handler
                    .UseInlineHandler(context =>
                    {
                        context.TokenEndpointAuthenticationMethods.Clear();
                        context.TokenEndpointAuthenticationMethods.Add(ClientAuthenticationMethods.None);
                        context.Metadata["client_id_metadata_document_supported"] = true;
                        return default;
                    }).SetOrder(OpenIddictServerHandlers.Discovery.AttachClientAuthenticationMethods.Descriptor.Order + 500));
                builder.RemoveEventHandler(OpenIddictServerHandlers.RedeemTokenEntry.Descriptor);
                builder.AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                    .UseScopedHandler<StrictTokenRedemption>()
                    .SetOrder(OpenIddictServerHandlers.RedeemTokenEntry.Descriptor.Order));
                builder.AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                    .UseInlineHandler(context =>
                    {
                        // The refresh principal can inherit the authorization code's private expiration claim.
                        context.RefreshTokenPrincipal?.SetExpirationDate(null);
                        return default;
                    })
                    .SetOrder(OpenIddictServerHandlers.PrepareRefreshTokenPrincipal.Descriptor.Order + 500));
                builder.AddEventHandler<OpenIddictServerEvents.ValidateTokenContext>(handler => handler
                    .UseScopedHandler<RefreshReuse>()
                    .SetOrder(OpenIddictServerHandlers.Protection.ValidateTokenEntry.Descriptor.Order - 500));
            })
            .AddValidation(builder =>
            {
                builder.UseLocalServer();
                builder.UseAspNetCore();
                builder.AddAudiences(settings.Resource);
                builder.EnableAuthorizationEntryValidation();
                builder.EnableTokenEntryValidation();
                builder.AddEventHandler<OpenIddictValidationEvents.ValidateTokenContext>(handler => handler
                    .UseScopedHandler<ActiveGrantValidation>()
                    .SetOrder(OpenIddictValidationHandlers.Protection.ValidateAuthorizationEntry.Descriptor.Order + 500));
                builder.AddEventHandler<OpenIddictValidationEvents.ProcessChallengeContext>(handler => handler
                    .UseScopedHandler<ResourceChallenge>().SetOrder(
                        OpenIddictValidationAspNetCoreHandlers.AttachWwwAuthenticateHeader<
                            OpenIddictValidationEvents.ProcessChallengeContext>.Descriptor.Order + 500));
            });

        services.AddOptions<OpenIddictServerOptions>().Configure<McpKeys>((options, keys) =>
        {
            options.SigningCredentials.Add(new SigningCredentials(keys.Signing, SecurityAlgorithms.RsaSha256));
            options.EncryptionCredentials.Add(new EncryptingCredentials(keys.Encryption,
                SecurityAlgorithms.RsaOAEP, SecurityAlgorithms.Aes256CbcHmacSha512));
            options.Resources.Add(new Uri(settings.Resource));
            options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
        });
    }

    private sealed class ActiveGrantValidation(IntegrationGrantService grants)
        : IOpenIddictValidationHandler<OpenIddictValidationEvents.ValidateTokenContext>
    {
        public async ValueTask HandleAsync(OpenIddictValidationEvents.ValidateTokenContext context)
        {
            if (context.Principal is null || !context.Principal.HasScope(McpOptions.Scope) ||
                !Guid.TryParse(context.Principal.GetClaim(Claims.Subject), out var userId) ||
                context.Principal.GetAuthorizationId() is not { } authorizationId ||
                await grants.FindActiveAsync(authorizationId, userId, context.CancellationToken) is null)
            {
                context.Reject(Errors.InvalidToken);
            }
        }
    }

    private sealed class RefreshReuse(IOpenIddictTokenManager tokens, IIntegrationGrantRepository grants)
        : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenContext>
    {
        public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenContext context)
        {
            if (context.Transaction.Request is not { ClientId: { } clientId } request ||
                !request.IsRefreshTokenGrantType() ||
                context.Principal?.GetTokenId() is not { } tokenId ||
                context.Principal.GetAuthorizationId() is not { } authorizationId ||
                !context.Principal.GetPresenters().Contains(clientId) ||
                await tokens.FindByIdAsync(tokenId, context.CancellationToken) is not { } token ||
                !await tokens.HasStatusAsync(token, Statuses.Redeemed, context.CancellationToken))
            {
                return;
            }

            await grants.RevokeAuthorizationAsync(authorizationId, context.CancellationToken);
            // OpenIddict rejects the reused token and revokes its related token entries.
        }
    }

    private sealed class StrictTokenRedemption(IOpenIddictTokenManager tokens, IIntegrationGrantRepository grants)
        : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
    {
        public async ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
        {
            if (!context.Request.IsRefreshTokenGrantType())
            {
                await new OpenIddictServerHandlers.RedeemTokenEntry(tokens).HandleAsync(context);
                return;
            }

            var principal = context.Transaction.GetProperty<OpenIddictServerEvents.ProcessAuthenticationContext>(
                typeof(OpenIddictServerEvents.ProcessAuthenticationContext).FullName!)?.RefreshTokenPrincipal;
            if (principal?.GetTokenId() is not { } tokenId ||
                principal.GetAuthorizationId() is not { } authorizationId ||
                await tokens.FindByIdAsync(tokenId, context.CancellationToken) is not { } token)
            {
                context.Reject(Errors.InvalidGrant);
                return;
            }

            // The library's optimistic concurrency check decides which concurrent request may redeem the token.
            if (!await tokens.HasStatusAsync(token, Statuses.Valid, context.CancellationToken) ||
                !await tokens.TryRedeemAsync(token, context.CancellationToken))
            {
                await grants.RevokeAuthorizationAsync(authorizationId, context.CancellationToken);
                context.Reject(Errors.InvalidGrant);
            }
        }
    }

    private sealed class ResourceChallenge(McpOptions options, IHttpContextAccessor accessor)
        : IOpenIddictValidationHandler<OpenIddictValidationEvents.ProcessChallengeContext>
    {
        public ValueTask HandleAsync(OpenIddictValidationEvents.ProcessChallengeContext context)
        {
            var response = accessor.HttpContext?.Response;
            if (response is not null && response.Headers.WWWAuthenticate.Count > 0)
            {
                response.Headers.WWWAuthenticate = response.Headers.WWWAuthenticate.ToString() +
                    $", resource_metadata=\"{new Uri(options.Origin!, McpOptions.MetadataPath)}\"";
            }

            return default;
        }
    }
}

internal sealed class McpClientRegistration
{
    private readonly SemaphoreSlim gate = new(1);
    private volatile bool registered;

    public async Task EnsureAsync(IOpenIddictApplicationManager applications, McpOptions options, CancellationToken cancellationToken)
    {
        if (registered)
        {
            return;
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (registered)
            {
                return;
            }

            foreach (var client in McpClient.Approved)
            {
                var existing = await applications.FindByClientIdAsync(client.Id, cancellationToken);
                var application = new OpenIddictApplicationDescriptor
                {
                    ClientId = client.Id,
                    ClientType = ClientTypes.Public,
                    DisplayName = client.Name,
                    Permissions =
                    {
                        Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
                        Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                        Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + McpOptions.Scope,
                        Permissions.Prefixes.Resource + options.Resource,
                    },
                    RedirectUris = { new Uri(client.Callback) },
                };
                if (existing is null)
                {
                    await applications.CreateAsync(application, cancellationToken);
                }
                else
                {
                    await applications.UpdateAsync(existing, application, cancellationToken);
                }
            }

            registered = true;
        }
        finally
        {
            gate.Release();
        }
    }
}
