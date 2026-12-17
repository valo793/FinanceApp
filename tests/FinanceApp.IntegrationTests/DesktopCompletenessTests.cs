using FinanceApp.Contracts.Recurring;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>What the desktop needs from the server to show everything (FI16, findings F8, F11 and the missing CRUD).</summary>
public sealed class DesktopCompletenessTests
{
    private static readonly Guid Bia = Guid.NewGuid();

    [PostgresFact]
    public async Task Pages_of_a_user_with_250_entries_saved_together_hold_each_entry_once()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database);
        await using (var db = database.CreateContext())
        {
            // Same date and same creation time: only a tie-breaker keeps the pages apart.
            db.AddRange(Enumerable.Range(1, 250).Select(i =>
                new Transaction(Bia, TransactionTypes.Expense, $"Gasto {i}", TransactionStatuses.Confirmed, new DateOnly(2026, 12, 1), null, i, "BRL", account)));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""UPDATE transactions SET "CreatedAt" = '2026-12-01T12:00:00Z' WHERE "UserId" = {0}""", Bia);
        }

        var seen = new List<Guid>();
        await using (var db = database.CreateContext())
        {
            var service = new TransactionService(db, null!); // listing never reaches the custody
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.ListAsync(Bia, page, 100, default);
                result.TotalCount.Should().Be(250);
                seen.AddRange(result.Items.Select(x => x.Id));
            }
        }

        seen.Should().HaveCount(250).And.OnlyHaveUniqueItems();
    }

    [PostgresFact]
    public async Task Occurrences_follow_the_server_schedule_from_the_next_run_and_skip_paused_rules()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database);
        await using (var db = database.CreateContext())
        {
            // On the 31st: shorter months use their last day. The January run already happened.
            var rent = new RecurringTransaction(Bia, account, "expense", "Aluguel", "monthly", new DateOnly(2027, 1, 31), new DateOnly(2027, 1, 31), 2_000m, "BRL");
            rent.Advance();
            var gym = new RecurringTransaction(Bia, account, "expense", "Academia", "weekly", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 1), 50m, "BRL",
                endDate: new DateOnly(2027, 2, 15));
            var paused = new RecurringTransaction(Bia, account, "income", "Freela", "monthly", new DateOnly(2027, 2, 5), new DateOnly(2027, 2, 5), 900m, "BRL");
            paused.Pause();
            db.AddRange(rent, gym, paused);
            await db.SaveChangesAsync();
        }

        await using var read = database.CreateContext();
        var service = new RecurringService(read);
        var occurrences = await service.OccurrencesAsync(Bia, new DateOnly(2027, 1, 1), new DateOnly(2027, 4, 30), default);

        occurrences.Select(x => (x.Description, x.Date)).Should().Equal(
            ("Academia", new DateOnly(2027, 2, 1)),
            ("Academia", new DateOnly(2027, 2, 8)),
            ("Academia", new DateOnly(2027, 2, 15)),
            ("Aluguel", new DateOnly(2027, 2, 28)),
            ("Aluguel", new DateOnly(2027, 3, 31)),
            ("Aluguel", new DateOnly(2027, 4, 30)));
        occurrences.Should().OnlyContain(x => x.CurrencyCode == "BRL" && x.AccountId == account);

        var tooLong = () => service.OccurrencesAsync(Bia, new DateOnly(2027, 1, 1), new DateOnly(2028, 6, 1), default);
        await tooLong.Should().ThrowAsync<ValidationException>();
    }

    [PostgresFact]
    public async Task An_account_with_entries_or_recurrences_is_not_deleted_and_an_unused_one_is()
    {
        await using var database = await TestDatabase.CreateAsync();
        var used = await SeedAccountAsync(database);
        Guid planned, empty;
        await using (var db = database.CreateContext())
        {
            db.Add(new Transaction(Bia, TransactionTypes.Income, "Salário", TransactionStatuses.Confirmed, new DateOnly(2026, 12, 5), null, 5_000m, "BRL", used));
            var second = new Account(Bia, "Reserva", "savings", "BRL", 0m, true, true);
            var third = new Account(Bia, "Antiga", "checking", "BRL", 0m, true, true);
            db.AddRange(second, third,
                new RecurringTransaction(Bia, second.Id, "expense", "Seguro", "monthly", new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 10), 80m, "BRL"));
            await db.SaveChangesAsync();
            (planned, empty) = (second.Id, third.Id);
        }

        await using var context = database.CreateContext();
        var service = new AccountService(context);
        await FluentActions.Awaiting(() => service.DeleteAsync(Bia, used, default)).Should().ThrowAsync<ValidationException>();
        await FluentActions.Awaiting(() => service.DeleteAsync(Bia, planned, default)).Should().ThrowAsync<ValidationException>();
        await service.DeleteAsync(Bia, empty, default);

        context.ChangeTracker.Clear();
        (await context.Accounts.Where(x => x.UserId == Bia && !x.IsDeleted).Select(x => x.Id).ToListAsync())
            .Should().BeEquivalentTo([used, planned]);
    }

    private static async Task<Guid> SeedAccountAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();
        var account = new Account(Bia, "Conta", "checking", "BRL", 1_000m, true, true);
        db.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }
}
