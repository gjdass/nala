using Microsoft.EntityFrameworkCore;
using Nala.Api.Account;
using Nala.Api.Admin;
using Nala.Api.Auth;
using Nala.Api.Babies;
using Nala.Api.Email;
using Nala.Api.Families;
using Nala.Api.Feeds;
using Nala.Api.Sleeps;
using Nala.Api.Diapers;
using Nala.Api.Pumps;
using Nala.Api.GrowthEntries;
using Nala.Api.HealthEntries;
using Nala.Api.Health;
using Nala.Api.Invitations;
using Nala.Api.Integrations;
using Nala.Api.Live;
using Nala.Api.Members;
using Nala.Api.Sections;
using Nala.Api.Trends;
using Nala.Core.Entries;
using Nala.Sql;
using Nala.Sql.Auth;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Nala")
    ?? throw new InvalidOperationException(
        "Missing database connection string: set the ConnectionStrings__Nala environment variable.");

builder.Services.AddNalaSql(connectionString);
builder.Services.AddNalaHealth();
builder.AddNalaApplication();
var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var database = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
    database.Database.Migrate();
    if (!app.Services.GetRequiredService<AuthentikOptions>().Enabled)
    {
        database.Set<AuthentikLinkIntent>().ExecuteDelete();
        database.Set<AuthentikRecovery>().ExecuteDelete();
    }
}

app.MapNalaApplication();
app.Run();

public partial class Program;

public static class NalaApplication
{
    public static void AddNalaApplication(this WebApplicationBuilder builder)
    {
        builder.Services.AddNalaEmail(builder.Configuration);
        builder.Services.AddNalaAuth(builder.Environment);
        builder.Services.AddNalaAccount();
        builder.Services.AddNalaAdmin();
        builder.Services.AddNalaFamilies();
        builder.Services.AddNalaBabies();
        builder.Services.AddNalaFeeds();
        builder.Services.AddNalaSleeps();
        builder.Services.AddNalaDiapers();
        builder.Services.AddNalaPumps();
        builder.Services.AddScoped<LiveService>();
        builder.Services.AddNalaGrowthEntries();
        builder.Services.AddNalaHealthEntries();
        builder.Services.AddNalaInvitations();
        builder.Services.AddNalaMembers();
        builder.Services.AddNalaSectionPreferences();
        builder.Services.AddNalaTrends();
        builder.Services.AddSingleton(TimeProvider.System);

        var authentik = AuthentikOptions.Load(builder.Configuration);
        builder.Services.AddAuthentik(authentik);
        if (authentik.Enabled)
        {
            builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication.OpenIdConnect", LogLevel.None);
        }

        var mcp = McpOptions.Load(builder.Configuration);
        builder.Services.AddSingleton(mcp);
        if (mcp.Enabled)
        {
            builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
            builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
            builder.Logging.AddFilter("ModelContextProtocol", LogLevel.Warning);
            builder.Services.AddMcpOAuth(mcp);
            builder.Services.AddMcpTransport();
        }
    }

    public static void MapNalaApplication(this WebApplication app)
    {
        var authentik = app.Services.GetRequiredService<AuthentikOptions>();
        var mcp = app.Services.GetRequiredService<McpOptions>();
        if (mcp.Enabled)
        {
            app.UseMcpTransport(mcp);
        }

        app.UseAuthentik(authentik);
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseExpectedNalaAccount();

        app.MapNalaHealth();
        app.MapNalaAuth();
        if (authentik.Enabled)
        {
            app.MapAuthentikLink();
            app.MapAuthentikRecovery();
            app.MapAuthentikSignIn();
        }
        app.MapNalaAccount();
        app.MapNalaAdmin();
        app.MapNalaFamilies();
        app.MapNalaBabies();
        app.MapNalaFeeds();
        app.MapNalaSleeps();
        app.MapNalaDiapers();
        app.MapNalaPumps();
        app.MapNalaGrowthEntries();
        app.MapNalaHealthEntries();
        app.MapNalaLive();
        app.MapNalaInvitations();
        app.MapNalaMembers();
        app.MapNalaSectionPreferences();
        app.MapNalaTrends();
        if (mcp.Enabled)
        {
            app.MapIntegrations();
        }
    }
}
