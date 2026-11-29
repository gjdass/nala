using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Nala.McpCompatibility;

internal static class OAuthConfiguration
{
    public const string McpPath = "/api/mcp";
    public const string MetadataPath = "/.well-known/oauth-protected-resource/api/mcp";
    public const string Scope = "mcp:read";

    public static void Add(IServiceCollection services)
    {
        services.AddSingleton(provider => TrialOptions.Load(provider.GetRequiredService<IConfiguration>()));
        services.AddDbContext<TrialDbContext>((provider, db) => db
            .UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = provider.GetRequiredService<TrialOptions>().Database,
                Pooling = false,
            }.ToString())
            .UseOpenIddict());
        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<TrialDbContext>())
            .AddServer(options =>
            {
                options.SetConfigurationEndpointUris(".well-known/oauth-authorization-server", ".well-known/openid-configuration")
                    .SetAuthorizationEndpointUris("api/oauth/authorize")
                    .SetTokenEndpointUris("api/oauth/token")
                    .AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .RequireProofKeyForCodeExchange()
                    .RegisterScopes(Scope)
                    .SetAccessTokenLifetime(TimeSpan.FromMinutes(2))
                    .SetRefreshTokenLifetime(TimeSpan.FromHours(1))
                    .AddEphemeralEncryptionKey()
                    .AddEphemeralSigningKey();

                options.UseAspNetCore().EnableAuthorizationEndpointPassthrough();
                options.AddEventHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>(handler =>
                    handler.UseInlineHandler(context =>
                    {
                        context.TokenEndpointAuthenticationMethods.Clear();
                        context.TokenEndpointAuthenticationMethods.Add(ClientAuthenticationMethods.None);
                        context.Metadata["client_id_metadata_document_supported"] = true;
                        return default;
                    }).SetOrder(OpenIddictServerHandlers.Discovery.AttachClientAuthenticationMethods.Descriptor.Order + 500));
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseAspNetCore();
                options.EnableAuthorizationEntryValidation();
                options.EnableTokenEntryValidation();
                options.AddEventHandler<OpenIddictValidationEvents.ProcessChallengeContext>(handler =>
                    handler.UseScopedHandler<ResourceChallenge>().SetOrder(
                        OpenIddictValidationAspNetCoreHandlers.AttachWwwAuthenticateHeader<OpenIddictValidationEvents.ProcessChallengeContext>.Descriptor.Order + 500));
            });

        services.AddOptions<OpenIddictServerOptions>().Configure<TrialOptions>((options, trial) =>
        {
            options.Issuer = new Uri(trial.Origin);
            options.Resources.Add(new Uri(trial.Resource));
            options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
        });
        services.AddOptions<OpenIddictValidationOptions>().Configure<TrialOptions>((options, trial) =>
            options.Audiences.Add(trial.Resource));
    }

    public static async Task Seed(IServiceProvider provider, TrialOptions options)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TrialDbContext>().Database.EnsureCreatedAsync();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        foreach (var client in options.Clients)
        {
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = client.Id,
                ClientType = ClientTypes.Public,
                DisplayName = client.Name,
                Permissions =
                {
                    Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + Scope,
                    Permissions.Prefixes.Resource + options.Resource,
                },
                RedirectUris = { new Uri(client.Redirect) },
            };
            var existing = await applications.FindByClientIdAsync(client.Id);
            if (existing is null)
                await applications.CreateAsync(descriptor);
            else
                await applications.UpdateAsync(existing, descriptor);
        }
    }

    private sealed class ResourceChallenge(TrialOptions options, IHttpContextAccessor accessor)
        : IOpenIddictValidationHandler<OpenIddictValidationEvents.ProcessChallengeContext>
    {
        public ValueTask HandleAsync(OpenIddictValidationEvents.ProcessChallengeContext context)
        {
            var response = accessor.HttpContext?.Response;
            if (response is not null && response.Headers.WWWAuthenticate.Count > 0)
                response.Headers.WWWAuthenticate = response.Headers.WWWAuthenticate.ToString()
                    + $", resource_metadata=\"{options.Origin}{MetadataPath}\"";
            return default;
        }
    }
}

internal sealed class TrialDbContext(DbContextOptions<TrialDbContext> options) : DbContext(options);

internal sealed record TrialClient(string Id, string Name, string Redirect);

internal sealed record TrialOptions(string Origin, string Password, string Database, bool BehindTlsProxy,
    TrialClient[] Clients)
{
    public string Resource => Origin + OAuthConfiguration.McpPath;

    public static TrialOptions Load(IConfiguration configuration)
    {
        var trial = configuration.GetSection("Trial");
        var origin = trial["Origin"]?.TrimEnd('/');
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.GetLeftPart(UriPartial.Authority) != origin || uri.UserInfo.Length != 0)
            throw new InvalidOperationException("Trial:Origin must be a canonical HTTPS origin.");

        var password = trial["Password"];
        if (string.IsNullOrWhiteSpace(password) || password.Length < 24)
            throw new InvalidOperationException("Trial:Password must be a dedicated password of at least 24 characters.");

        var clients = trial.GetSection("Clients").GetChildren().Select(client =>
            new TrialClient(RequireHttps(client["Id"]), client["Name"] ?? "Connector",
                RequireHttps(client["Redirect"]))).ToArray();
        if (clients.Length == 0)
            throw new InvalidOperationException("Configure at least one approved trial OAuth client.");

        return new TrialOptions(origin, password, trial["Database"] ?? "trial.db",
            trial.GetValue<bool>("BehindTlsProxy"), clients);
    }

    private static string RequireHttps(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 ? value :
        throw new InvalidOperationException("Configure HTTPS client metadata and redirect URLs.");
}
