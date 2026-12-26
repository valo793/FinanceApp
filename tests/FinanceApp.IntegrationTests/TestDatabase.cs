using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace FinanceApp.IntegrationTests;

/// <summary>Runs only when FINANCEAPP_TEST_PG points to a disposable local server (tools/devdb).</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (TestDatabase.ServerConnection is null)
            Skip = "Set FINANCEAPP_TEST_PG or FINANCESYNC_TEST_PG, for example: Host=127.0.0.1;Port=55432;Username=postgres";
    }
}

/// <summary>A database created for one test and dropped at the end.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _name = $"financeapp_test_{Guid.NewGuid():N}";

    public static string? ServerConnection { get; } = LocalServer();

    public static async Task<TestDatabase> CreateAsync()
    {
        var database = new TestDatabase();
        await ExecuteOnServerAsync($"CREATE DATABASE {database._name}");
        return database;
    }

    public FinanceDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(ConnectionString).Options);

    public string ConnectionString => new NpgsqlConnectionStringBuilder(ServerConnection) { Database = _name, Pooling = false }.ConnectionString;

    public async ValueTask DisposeAsync() => await ExecuteOnServerAsync($"DROP DATABASE {_name} WITH (FORCE)");

    private static async Task ExecuteOnServerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(ServerConnection) { Database = "postgres", Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static string? LocalServer()
    {
        var value = Environment.GetEnvironmentVariable("FINANCEAPP_TEST_PG");
        if (string.IsNullOrWhiteSpace(value))
            value = Environment.GetEnvironmentVariable("FINANCESYNC_TEST_PG");
        if (string.IsNullOrWhiteSpace(value))
            return null;

        // These tests create and drop databases, so they must never reach a real server.
        var host = new NpgsqlConnectionStringBuilder(value).Host;
        return host is "127.0.0.1" or "localhost"
            ? value
            : throw new InvalidOperationException($"FINANCEAPP_TEST_PG must be a loopback server, not '{host}'.");
    }
}
