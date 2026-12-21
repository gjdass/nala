using Microsoft.Extensions.DependencyInjection;
using Nala.Core.Users;
using Nala.Sql;
using Nala.Tests.Support;

namespace Nala.Tests.Api;

[Category("Component")]
public class ComponentHostTests
{
    [Test]
    public async Task Hosts_have_isolated_repositories_and_no_SQL_context()
    {
        await using var first = new ComponentApiFactory();
        await using var second = new ComponentApiFactory();
        using var firstClient = first.Start();
        using var secondClient = second.Start();
        using var scope = first.Services.CreateScope();

        Assert.That(scope.ServiceProvider.GetService<NalaDbContext>(), Is.Null);
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        Assert.That(users, Is.InstanceOf<FakeUserRepository>());
        Assert.That(second.Services.GetRequiredService<IUserRepository>(), Is.Not.SameAs(users));
    }
}
