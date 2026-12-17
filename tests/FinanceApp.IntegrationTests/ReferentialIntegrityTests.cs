using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace FinanceApp.IntegrationTests;

/// <summary>The database refuses references to rows that do not exist, and /health sees the database (FI00 SEC-09, SEC-14; TG-05, AC-14).</summary>
public sealed class ReferentialIntegrityTests
{
    private static readonly Guid Ana = Guid.NewGuid();

    [PostgresFact]
    public async Task A_transaction_in_an_account_that_does_not_exist_is_refused_by_the_database()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();

        db.Transactions.Add(Expense(Guid.NewGuid()));
        var failure = await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
    }

    [PostgresFact]
    public async Task An_account_in_use_cannot_be_removed_and_a_deleted_category_leaves_the_transaction()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = new Account(Ana, "Conta", "checking", "BRL", 0m, true, true);
        var category = new ExpenseCategory(Ana, "Mercado");
        var spent = Expense(account.Id, category.Id);
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            db.AddRange(account, category, spent);
            await db.SaveChangesAsync();
        }

        await using (var db = database.CreateContext())
        {
            await FluentActions.Awaiting(() => db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM accounts WHERE "Id" = {account.Id}"""))
                .Should().ThrowAsync<PostgresException>().Where(x => x.SqlState == PostgresErrorCodes.ForeignKeyViolation);
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM expense_categories WHERE "Id" = {category.Id}""");
            (await db.Transactions.AsNoTracking().SingleAsync(x => x.Id == spent.Id)).ExpenseCategoryId.Should().BeNull();
        }
    }

    [PostgresFact]
    public async Task Rows_that_were_already_orphans_survive_the_migration_and_are_found_by_the_inventory()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        var all = db.Database.GetMigrations().ToList();
        var target = all.Single(x => x.EndsWith("_AddReferentialIntegrity", StringComparison.Ordinal));
        await migrator.MigrateAsync(all[all.IndexOf(target) - 1]);
        var orphan = Expense(Guid.NewGuid());
        db.Transactions.Add(orphan);
        await db.SaveChangesAsync();

        await migrator.MigrateAsync(target);

        (await db.Transactions.AsNoTracking().CountAsync(x => x.Id == orphan.Id)).Should().Be(1);
        var counts = await InventoryAsync(db);
        counts.Should().Contain(("FK_transactions_accounts_AccountId", 1L));
        counts.Where(x => x.Constraint != "FK_transactions_accounts_AccountId").Should().OnlyContain(x => x.Orphans == 0);
    }

    [PostgresFact]
    public async Task Health_is_healthy_with_the_database_and_unhealthy_without_it()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var db = database.CreateContext())
            (await Check(db)).Should().Be(HealthStatus.Healthy);

        var nowhere = new NpgsqlConnectionStringBuilder(database.ConnectionString) { Port = 1, Timeout = 2 }.ConnectionString;
        await using var stopped = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(nowhere).Options);
        (await Check(stopped)).Should().Be(HealthStatus.Unhealthy);
    }

    private static async Task<HealthStatus> Check(FinanceDbContext db)
    {
        var registration = new HealthCheckRegistration("database", _ => new DatabaseHealthCheck(db), HealthStatus.Unhealthy, null);
        return (await new DatabaseHealthCheck(db).CheckHealthAsync(new HealthCheckContext { Registration = registration })).Status;
    }

    /// <summary>Runs deploy/release/inventario-orfaos.sql, the script the owner runs on the real database.</summary>
    private static async Task<List<(string Constraint, long Orphans)>> InventoryAsync(FinanceDbContext db)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "deploy", "release", "inventario-orfaos.sql"));
        var query = script[(script.IndexOf("-- query", StringComparison.Ordinal))..script.IndexOf("-- end", StringComparison.Ordinal)];
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        await using var command = new NpgsqlCommand(query, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(string, long)>();
        while (await reader.ReadAsync())
            rows.Add((reader.GetString(0), reader.GetInt64(1)));
        return rows;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FinanceApp.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static Transaction Expense(Guid account, Guid? category = null) =>
        new(Ana, TransactionTypes.Expense, "teste", TransactionStatuses.Confirmed, new DateOnly(2026, 12, 1), null, 10m, "BRL", account,
            expenseCategoryId: category);
}
