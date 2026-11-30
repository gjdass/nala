using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nala.Core.Account;
using Nala.Core.Auth;
using Nala.Core.Babies;
using Nala.Core.Diapers;
using Nala.Core.Families;
using Nala.Core.Feeds;
using Nala.Core.GrowthEntries;
using Nala.Core.Invitations;
using Nala.Core.Integrations;
using Nala.Sql.Integrations;
using Nala.Core.HealthEntries;
using Nala.Core.Pumps;
using Nala.Core.Sections;
using Nala.Core.Sleeps;
using Nala.Core.Users;
using Nala.Sql.Account;
using Nala.Sql.Auth;
using Nala.Sql.Babies;
using Nala.Sql.Diapers;
using Nala.Sql.Families;
using Nala.Sql.Feeds;
using Nala.Sql.GrowthEntries;
using Nala.Sql.Invitations;
using Nala.Sql.HealthEntries;
using Nala.Sql.Pumps;
using Nala.Sql.Sections;
using Nala.Sql.Sleeps;
using Nala.Sql.Users;

namespace Nala.Sql;

public static class SqlServiceCollectionExtensions
{
    public static IServiceCollection AddNalaSql(this IServiceCollection services, string connectionString) =>
        services
            .AddDbContext<NalaDbContext>(options => options.UseNpgsql(connectionString))
            .AddScoped<IUserRepository, UserRepository>()
            .AddScoped<IIntegrationGrantRepository, IntegrationGrantRepository>()
            .AddScoped<ISessionRepository, SessionRepository>()
            .AddScoped<ILoginFailureRepository, LoginFailureRepository>()
            .AddScoped<IInvitationRepository, InvitationRepository>()
            .AddScoped<IAccountRepository, AccountRepository>()
            .AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>()
            .AddScoped<IFamilyRepository, FamilyRepository>()
            .AddScoped<IBabyRepository, BabyRepository>()
            .AddScoped<IFeedRepository, FeedRepository>()
            .AddScoped<ISleepRepository, SleepRepository>()
            .AddScoped<IDiaperRepository, DiaperRepository>()
            .AddScoped<IPumpRepository, PumpRepository>()
            .AddScoped<IHealthEntryRepository, HealthEntryRepository>()
            .AddScoped<IGrowthEntryRepository, GrowthEntryRepository>()
            .AddScoped<ISectionPreferenceRepository, SectionPreferenceRepository>();
}
