using Microsoft.EntityFrameworkCore;
using Nala.Core.Users;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Sql;

[Category("Postgres")]
public class DatabaseResetTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Reset_recovers_committed_state_after_failure_in_either_order(bool deleteFirst)
    {
        var open = await TestDatabase.CreateAsync();
        async Task AddAsync(string email)
        {
            await using var writer = open();
            writer.Add(new User
            {
                Id = Guid.NewGuid(), Email = email, DisplayName = "Example",
                PreferredLanguage = "en", CreatedAt = DateTimeOffset.UtcNow,
            });
            await writer.SaveChangesAsync();
        }

        async Task InterruptedCase()
        {
            await AddAsync("delete@example.com");
            if (!deleteFirst)
            {
                await AddAsync("keep@example.com");
            }

            await using var other = open();
            var deleted = await other.Set<User>().Where(u => u.Email == "delete@example.com").ExecuteDeleteAsync();
            Assert.That(deleted, Is.EqualTo(1));
            if (deleteFirst)
            {
                await AddAsync("keep@example.com");
            }

            throw new InvalidOperationException("Simulated interrupted case");
        }

        Assert.That(InterruptedCase, Throws.InvalidOperationException.With.Message.EqualTo("Simulated interrupted case"));
        await using var before = open();
        Assert.That(await before.Set<User>().CountAsync(), Is.EqualTo(1));
        var next = await TestDatabase.CreateAsync();
        await using var after = next();
        Assert.That(after.Database.GetDbConnection().Database, Is.EqualTo(before.Database.GetDbConnection().Database));
        Assert.That(await after.Set<User>().AnyAsync(), Is.False);
        Assert.That(await after.Database.GetPendingMigrationsAsync(), Is.Empty);
    }
}
