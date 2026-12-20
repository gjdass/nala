using Nala.Tests.Support;
using Testcontainers.PostgreSql;

namespace Nala.Tests;

/// <summary>Root-namespace setup fixture: one PostgreSQL server shared by the whole test run. Tests isolate themselves with a fresh database each.</summary>
[SetUpFixture]
public class SharedPostgres
{
    private static PostgreSqlContainer? _container;

    public static PostgreSqlContainer Container =>
        _container ?? throw new InvalidOperationException("Shared PostgreSQL container is not started.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        using (TestTimings.Measure("PostgreSQL startup"))
        {
            _container = await PostgresContainer.StartAsync();
        }

        using var template = TestTimings.Measure("Template setup");
        await TestDatabase.CreateTemplateAsync(_container);
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_container is not null)
        {
            using var timing = TestTimings.Measure("PostgreSQL teardown");
            await _container.DisposeAsync();
        }

        TestTimings.Write();
    }
}
