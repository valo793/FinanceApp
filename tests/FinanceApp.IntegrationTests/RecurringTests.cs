using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanceApp.IntegrationTests;

/// <summary>Recurrences save what they are given and the worker keeps going (FI00 findings FIN-17, FIN-18, FIN-19).</summary>
public sealed class RecurringTests
{
    private static readonly Guid Bia = Guid.NewGuid();

    [PostgresFact]
    public async Task Creating_keeps_interval_end_date_and_auto_confirm_and_editing_changes_the_template()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database);

        await using var db = database.CreateContext();
        var service = new RecurringService(db);
        var created = await service.CreateAsync(Bia, Rent(account, new DateOnly(2027, 1, 10)), default);

        created.IntervalValue.Should().Be(3);
        created.EndDate.Should().Be(new DateOnly(2027, 6, 10));
        created.AutoConfirm.Should().BeTrue();

        await service.UpdateAsync(Bia, created.Id, new UpdateRecurringRequest
        {
            TransactionKind = "expense", AccountId = account, Description = "Aluguel novo", Frequency = "weekly",
            IntervalValue = 1, StartDate = new DateOnly(2027, 1, 10), DefaultAmount = 1_700m, LockVersion = created.LockVersion
        }, default);

        db.ChangeTracker.Clear();
        var read = await service.GetAsync(Bia, created.Id, default);
        (read.Description, read.DefaultAmount, read.Frequency, read.AutoConfirm, read.EndDate)
            .Should().Be(("Aluguel novo", 1_700m, "weekly", false, (DateOnly?)null));

        var stale = () => service.UpdateAsync(Bia, created.Id, new UpdateRecurringRequest
        {
            TransactionKind = "expense", AccountId = account, Description = "x", StartDate = new DateOnly(2027, 1, 10),
            DefaultAmount = 1m, LockVersion = created.LockVersion
        }, default);
        await stale.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [PostgresFact]
    public async Task A_failed_run_does_not_block_the_next_one()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database);
        var clock = new SaoPauloClock(new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero));
        var id = await SeedTemplateAsync(database, account, new DateOnly(2026, 12, 10), autoConfirm: false);

        await using (var db = database.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION refuse() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'falha simulada'; END $$;
                CREATE TRIGGER refuse BEFORE INSERT ON transactions FOR EACH ROW EXECUTE FUNCTION refuse();
                """);
            (await Materializer(db, clock).RunDueAsync(default)).Should().Be(0);
        }

        await using (var db = database.CreateContext())
        {
            (await db.Transactions.CountAsync()).Should().Be(0);
            (await db.RecurringTransactionRuns.SingleAsync()).Status.Should().Be("failed");
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse ON transactions;");
        }

        clock.UtcNow = clock.UtcNow.AddMinutes(2);
        await using (var db = database.CreateContext())
            (await Materializer(db, clock).RunDueAsync(default)).Should().Be(1);

        await using var check = database.CreateContext();
        (await check.Transactions.SingleAsync()).CompetenceDate.Should().Be(new DateOnly(2026, 12, 10));
        (await check.RecurringTransactionRuns.SingleAsync()).Status.Should().Be("completed");
        (await check.RecurringTransactions.SingleAsync(x => x.Id == id)).NextRunDate.Should().Be(new DateOnly(2027, 1, 10));
    }

    [PostgresFact]
    public async Task A_series_stuck_by_an_older_version_runs_again()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database);
        var id = await SeedTemplateAsync(database, account, new DateOnly(2026, 12, 10), autoConfirm: false);
        await using (var db = database.CreateContext())
        {
            // What the old worker left after one failure: a failed run holding the date's unique key.
            var stuck = new RecurringTransactionRun(id, new DateOnly(2026, 12, 10), $"{id:N}:20261210");
            stuck.MarkFailure("erro antigo", new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
            db.Add(stuck);
            await db.SaveChangesAsync();
        }

        await using (var db = database.CreateContext())
            (await Materializer(db, new SaoPauloClock(new DateTimeOffset(2026, 12, 16, 15, 0, 0, TimeSpan.Zero))).RunDueAsync(default))
                .Should().Be(1);
    }

    [PostgresFact]
    public async Task Missed_dates_are_all_created_on_the_31st_or_the_last_day_and_auto_confirm_moves_the_balance()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database);
        await SeedTemplateAsync(database, account, new DateOnly(2026, 1, 31), autoConfirm: true);

        await using (var db = database.CreateContext())
            (await Materializer(db, new SaoPauloClock(new DateTimeOffset(2026, 5, 31, 15, 0, 0, TimeSpan.Zero))).RunDueAsync(default))
                .Should().Be(5);

        await using var check = database.CreateContext();
        (await check.Transactions.OrderBy(x => x.CompetenceDate).Select(x => x.CompetenceDate).ToListAsync()).Should().Equal(
            new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 31), new DateOnly(2026, 4, 30), new DateOnly(2026, 5, 31));
        (await check.Accounts.SingleAsync()).CurrentBalanceCached.Should().Be(1_000m - 5 * 100m);
    }

    [PostgresFact]
    public async Task The_day_changes_at_midnight_in_Sao_Paulo_not_in_UTC()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database);
        await SeedTemplateAsync(database, account, new DateOnly(2026, 12, 12), autoConfirm: false);

        // 01:30 UTC on the 12th is 22:30 of the 11th in São Paulo.
        var clock = new SaoPauloClock(new DateTimeOffset(2026, 12, 12, 1, 30, 0, TimeSpan.Zero));
        await using (var db = database.CreateContext())
            (await Materializer(db, clock).RunDueAsync(default)).Should().Be(0);

        clock.UtcNow = clock.UtcNow.AddHours(3);
        await using (var db = database.CreateContext())
            (await Materializer(db, clock).RunDueAsync(default)).Should().Be(1);
    }

    private static CreateRecurringRequest Rent(Guid account, DateOnly start) => new()
    {
        TransactionKind = "expense", AccountId = account, Description = "Aluguel", Frequency = "monthly", IntervalValue = 3,
        StartDate = start, EndDate = new DateOnly(2027, 6, 10), DefaultAmount = 1_500m, AutoConfirm = true
    };

    private static RecurringMaterializer Materializer(FinanceDbContext db, IClock clock) =>
        new(db, clock, NullLogger<RecurringMaterializer>.Instance);

    private static async Task<Guid> SeedAccountAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();
        var account = new Account(Bia, "Conta", "checking", "BRL", 1_000m, true, true);
        db.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private static async Task<Guid> SeedTemplateAsync(TestDatabase database, Guid account, DateOnly start, bool autoConfirm)
    {
        await using var db = database.CreateContext();
        var template = new RecurringTransaction(Bia, account, "expense", "Conta de luz", "monthly", start, start, 100m, "BRL", autoConfirm: autoConfirm);
        db.Add(template);
        await db.SaveChangesAsync();
        return template.Id;
    }

    private sealed class SaoPauloClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
        public DateOnly Today(string timezone = "America/Sao_Paulo") =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(UtcNow, TimeZoneInfo.FindSystemTimeZoneById(timezone)).DateTime);
    }
}
