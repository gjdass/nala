using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nala.Core.Account;
using Nala.Core.Auth;
using Nala.Core.Babies;
using Nala.Core.Diapers;
using Nala.Core.Email;
using Nala.Core.Families;
using Nala.Core.Feeds;
using Nala.Core.GrowthEntries;
using Nala.Core.HealthEntries;
using Nala.Core.Invitations;
using Nala.Core.Pumps;
using Nala.Core.Sections;
using Nala.Core.Sleeps;
using Nala.Core.Users;

namespace Nala.Tests.Support;

/// <summary>One in-memory application per case. All requests share its repositories and real cookie middleware.</summary>
public sealed class ComponentApiFactory(string environment = "Development") : NalaApiFactory(null, environment)
{
    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = HostEnvironment });
        host.Configuration.Sources.Clear();
        host.Logging.ClearProviders();
        host.Configuration.AddInMemoryCollection(Settings);
        host.Configuration["Mcp:Enabled"] = "false";
        host.WebHost.UseTestServer();
        host.Services.AddHealthChecks();
        host.AddNalaApplication();
        AddRepositories(host.Services);
        host.Services.AddSingleton<IEmailSender, CapturingEmailSender>();
        host.Services.AddSingleton<IPasswordHasher, FakePasswordHasher>();
        ConfigureOverrides(host.Services);
        var app = host.Build();
        app.MapNalaApplication();
        app.Start();
        return app;
    }

    private static void AddRepositories(IServiceCollection services)
    {
        var users = new FakeUserRepository();
        var families = new FakeFamilyRepository(users);
        var sessions = new FakeSessionRepository();
        services.AddSingleton(users).AddSingleton<IUserRepository>(users);
        services.AddSingleton(families).AddSingleton<IFamilyRepository>(families);
        services.AddSingleton(sessions).AddSingleton<ISessionRepository>(sessions);
        services.AddSingleton<IBabyRepository>(new FakeBabyRepository(families));
        services.AddSingleton<IInvitationRepository>(new FakeInvitationRepository(users, families));
        services.AddSingleton<IAccountRepository, FakeAccountRepository>();
        services.AddSingleton<ILoginFailureRepository, FakeLoginFailureRepository>();
        services.AddSingleton<IPasswordResetTokenRepository, FakePasswordResetTokenRepository>();
        services.AddSingleton<ISectionPreferenceRepository, FakeSectionPreferenceRepository>();
        services.AddSingleton<IFeedRepository>(new FakeFeedRepository { Names = users.Names });
        services.AddSingleton<ISleepRepository>(new FakeSleepRepository { Names = users.Names });
        services.AddSingleton<IPumpRepository>(new FakePumpRepository { Names = users.Names });
        services.AddSingleton<IDiaperRepository>(new FakeDiaperRepository { Names = users.Names });
        services.AddSingleton<IGrowthEntryRepository>(new FakeGrowthEntryRepository { Names = users.Names });
        services.AddSingleton<IHealthEntryRepository>(new FakeHealthEntryRepository { Names = users.Names });
    }
}
