using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Nala.Sql;
using Nala.Tests.Postgres;
using Npgsql;

namespace Nala.Tests.Support;

/// <summary>One disposable application database per run. Never use a configured connection string.</summary>
public static class TestDatabase
{
    private static string? _connectionString;
    private static string? _resetSql;

    public static string ConnectionString => _connectionString
        ?? throw new InvalidOperationException("Database tests must run in the Postgres namespace.");

    internal static async Task InitializeAsync()
    {
        _connectionString = PostgresContainer.FreshDatabase(SharedPostgres.Container);
        await using var db = Open();
        await db.Database.MigrateAsync();

        // Discover all application tables once, including provider tables. Keep EF's migration history.
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var tables = new NpgsqlCommand("""
            SELECT 'TRUNCATE ' || string_agg(format('%I.%I', schemaname, tablename), ', ') || ' RESTART IDENTITY'
            FROM pg_tables WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'
            """, connection);
        _resetSql = (string?)await tables.ExecuteScalarAsync();
    }

    private static NalaDbContext Open() =>
        new(new DbContextOptionsBuilder<NalaDbContext>().UseNpgsql(ConnectionString).Options);

    public static async Task<Func<NalaDbContext>> CreateAsync()
    {
        await ResetAsync();
        return Open;
    }

    internal static async Task ResetAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var reset = new NpgsqlCommand(_resetSql ?? throw new InvalidOperationException("Missing reset SQL."), connection);
        await reset.ExecuteNonQueryAsync();
    }

    /// <summary>Only migration tests need a separate database with an empty or historical schema.</summary>
    public static async Task<Func<NalaDbContext>> MigrateAsync(string? migration = null)
    {
        var options = new DbContextOptionsBuilder<NalaDbContext>()
            .UseNpgsql(PostgresContainer.FreshDatabase(SharedPostgres.Container)).Options;
        await using var db = new NalaDbContext(options);
        await db.GetService<IMigrator>().MigrateAsync(migration);
        return () => new NalaDbContext(options);
    }
}

public abstract class PostgresApiTest
{
    [SetUp]
    public Task ResetDatabaseAsync() => TestDatabase.ResetAsync();
}
