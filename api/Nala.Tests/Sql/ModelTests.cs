using Microsoft.EntityFrameworkCore;
using Nala.Sql;

namespace Nala.Tests.Sql;

[Category("Unit")]
public class ModelTests
{
    [Test]
    public void Initial_migration_exists()
    {
        var options = new DbContextOptionsBuilder<NalaDbContext>().UseNpgsql("Host=unused").Options;
        using var db = new NalaDbContext(options);

        var migrations = db.Database.GetMigrations().ToArray();

        Assert.That(migrations, Is.Not.Empty);
        Assert.That(migrations[0], Does.EndWith("_InitialCreate"));
    }

    [Test]
    public void Model_has_no_pending_changes()
    {
        var options = new DbContextOptionsBuilder<NalaDbContext>().UseNpgsql("Host=unused").Options;
        using var db = new NalaDbContext(options);

        Assert.That(db.Database.HasPendingModelChanges(), Is.False);
    }
}
