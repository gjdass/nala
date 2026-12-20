using Testcontainers.PostgreSql;

using Nala.Tests.Support;

namespace Nala.Tests.Postgres;

/// <summary>Only the Postgres namespace starts a server. Ordinary cases share one migrated database.</summary>
[SetUpFixture, NonParallelizable]
public class SharedPostgres
{
    private static PostgreSqlContainer? _container;

    public static PostgreSqlContainer Container =>
        _container ?? throw new InvalidOperationException("Shared PostgreSQL container is not started.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _container = await PostgresContainer.StartAsync();
        await TestDatabase.InitializeAsync();
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}
