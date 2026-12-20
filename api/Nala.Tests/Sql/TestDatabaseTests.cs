using Microsoft.EntityFrameworkCore;
using Nala.Sql;
using Nala.Tests.Support;

namespace Nala.Tests.Sql;

public class TestDatabaseTests
{
    [Test]
    public async Task Fresh_databases_have_the_current_schema_and_isolate_writes()
    {
        await using var first = Open();
        Assert.That(await first.Database.GetAppliedMigrationsAsync(), Is.Not.Empty);
        Assert.That(await first.Database.GetPendingMigrationsAsync(), Is.Empty);
        await first.Database.ExecuteSqlRawAsync("CREATE TABLE isolation_probe (id int)");

        await using var second = Open();
        Assert.That(await second.Database.GetAppliedMigrationsAsync(), Is.Not.Empty);
        await second.Database.ExecuteSqlRawAsync("CREATE TABLE isolation_probe (id int)");
    }

    private static NalaDbContext Open() => new(new DbContextOptionsBuilder<NalaDbContext>()
        .UseNpgsql(PostgresContainer.FreshDatabase(SharedPostgres.Container)).Options);
}
