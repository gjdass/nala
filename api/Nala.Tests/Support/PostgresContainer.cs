using Npgsql;
using Testcontainers.PostgreSql;

namespace Nala.Tests.Support;

/// <summary>A disposable PostgreSQL server for tests that need a real database.</summary>
public static class PostgresContainer
{
    public const string Image = "postgres:18-alpine";

    public static async Task<PostgreSqlContainer> StartAsync()
    {
        var container = new PostgreSqlBuilder(Image).Build();
        await container.StartAsync();
        return container;
    }

    /// <summary>
    /// Generate a disposable database name for the shared schema or an isolated migration.
    /// Disable pooling so no idle sessions outlive the test server.
    /// </summary>
    public static string FreshDatabase(PostgreSqlContainer container) =>
        new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Database = $"nala_{Guid.NewGuid():N}",
            Pooling = false,
        }.ConnectionString;
}
