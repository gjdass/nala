using Microsoft.AspNetCore.Authentication.Cookies;
using OpenIddict.Validation.AspNetCore;

namespace Nala.McpCompatibility;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
        // The trial consent endpoint always asks for the password. Authenticate its browser
        // cookie only on revocation, so cross-site navigation cannot change the form's identity.
        builder.Services.AddAuthentication()
            .AddCookie(SyntheticAuthorizationEndpoints.Cookie, options =>
            {
                options.Cookie.Name = "__Host-nala-trial";
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.Path = "/";
                options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
                options.SlidingExpiration = false;
                options.Events = new CookieAuthenticationEvents
                {
                    OnRedirectToLogin = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    },
                };
            });
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(SyntheticAuthorizationEndpoints.Cookie, policy => policy
                .AddAuthenticationSchemes(SyntheticAuthorizationEndpoints.Cookie).RequireAuthenticatedUser())
            .AddPolicy("TrialRead", policy => policy
                .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => OpenIddict.Abstractions.OpenIddictExtensions.HasScope(
                    context.User, OAuthConfiguration.Scope)));
        builder.Services.AddMcpServer().WithHttpTransport().WithTools<SyntheticRecordTool>();

        // Defer configuration until the host has applied any test configuration sources.
        OAuthConfiguration.Add(builder.Services);
        var app = builder.Build();
        var trial = app.Services.GetRequiredService<TrialOptions>();
        await OAuthConfiguration.Seed(app.Services, trial);

        app.Use(async (context, next) =>
        {
            // TLS terminates at the trial proxy. In proxy mode bind Kestrel to a private
            // network and expose only the HTTPS proxy. The issuer is fixed by configuration.
            if (trial.BehindTlsProxy)
                context.Request.Scheme = "https";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next();
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
        SyntheticAuthorizationEndpoints.Map(app);
        app.MapMcp(OAuthConfiguration.McpPath).RequireAuthorization("TrialRead");
        await app.RunAsync();
    }
}
