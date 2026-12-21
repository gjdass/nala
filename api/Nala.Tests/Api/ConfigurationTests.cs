using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nala.Sql;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Api;

[Category("Postgres")]
public class ConfigurationTests : PostgresApiTest
{
    [Test]
    public async Task Connection_string_is_read_from_environment_variable()
    {
        // NalaApiFactory only provides the connection string through the environment variable.
        await using var factory = new NalaApiFactory(TestDatabase.ConnectionString);
        var client = factory.Start();

        var response = await client.GetAsync("/api/health");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Password_never_stored_or_logged()
    {
        const string password = "correct horse battery";
        await using var factory = new NalaApiFactory(TestDatabase.ConnectionString);
        using var client = factory.Start();
        var response = await client.PostAsJsonAsync("/api/auth/setup",
            new { email = "admin@example.com", displayName = "Admin", password, language = "fr", familyName = "Family" });
        response.EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        var stored = await db.Database.SqlQueryRaw<string>("SELECT password_hash AS \"Value\" FROM users").SingleAsync();
        Assert.That(stored, Is.Not.Empty.And.Not.Contains(password));
        Assert.That(factory.Logs, Is.Not.Empty);
        Assert.That(factory.Logs, Has.None.Contains(password));
    }
}
