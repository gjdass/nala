using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Nala.Sql;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Nala.Tests.Support;

/// <summary>A fresh, migrated database on the shared PostgreSQL server.</summary>
public static class TestDatabase
{
    public static async Task CreateTemplateAsync(PostgreSqlContainer container)
    {
        // PostgreSQL requires the template to have no active sessions when copied.
        var template = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Database = PostgresContainer.Template,
            Pooling = false,
        };
        await MigrateAsync(template.ConnectionString, null);
    }

    public static Task<Func<NalaDbContext>> CreateAsync() =>
        MigrateAsync(PostgresContainer.FreshDatabase(SharedPostgres.Container), null);

    /// <summary>Exercise the real migration chain, optionally stopping at a historical schema.</summary>
    public static Task<Func<NalaDbContext>> MigrateFromEmptyAsync(string? migration = null) =>
        MigrateAsync(PostgresContainer.UncreatedDatabase(SharedPostgres.Container), migration);

    private static async Task<Func<NalaDbContext>> MigrateAsync(string connectionString, string? migration)
    {
        var builder = new DbContextOptionsBuilder<NalaDbContext>().UseNpgsql(connectionString);
        TestTimings.ObserveSql(builder);
        var options = builder.Options;
        await using var db = new NalaDbContext(options);
        await db.GetService<IMigrator>().MigrateAsync(migration);
        return () => new NalaDbContext(options);
    }
}
