using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Analytics;
using FinanceApp.Contracts.Investments;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>
/// A write leaves the stored balance and position whole (FI00 findings FIN-04, FIN-23, SEC-10, SEC-11).
/// </summary>
public sealed class BalanceConsistencyTests
{
    private static readonly Guid Bia = Guid.NewGuid();

    [PostgresFact]
    public async Task Entries_written_at_the_same_time_all_count_in_the_balance()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database, 1_000m);

        var writes = Enumerable.Range(1, 8).Select(async i =>
        {
            await using var db = database.CreateContext();
            await Transactions(db).CreateAsync(Bia, Expense(account, i * 10m), default);
        });
        await Task.WhenAll(writes);

        await using var check = database.CreateContext();
        (await check.Transactions.CountAsync()).Should().Be(8);
        (await check.Accounts.SingleAsync()).CurrentBalanceCached.Should().Be(1_000m - 360m);
    }

    [PostgresFact]
    public async Task A_failure_after_the_entry_is_saved_leaves_nothing_behind()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database, 1_000m);
        Guid asset;
        await using (var db = database.CreateContext())
        {
            var investment = new Investment(Bia, Guid.Empty, "Ação", null, "stock", 0, 0, 10, "BRL", "moderate");
            db.Add(investment);
            await db.SaveChangesAsync();
            asset = investment.Id;
        }

        await using (var db = database.CreateContext())
        {
            var buy = new UpsertTransactionRequest
            {
                TransactionType = "investment_buy", Description = "compra", Status = "confirmed",
                CompetenceDate = new DateOnly(2026, 12, 1), AmountActual = 100m, AccountId = account,
                InvestmentId = asset, InvestmentQuantity = 10, UnitPrice = 10
            };
            var action = () => new TransactionService(db, new FailingCustody()).CreateAsync(Bia, buy, default);
            await action.Should().ThrowAsync<TimeoutException>();
        }

        await using var check = database.CreateContext();
        (await check.Transactions.CountAsync()).Should().Be(0, "the entry rolls back with the step that failed");
        (await check.Accounts.SingleAsync()).CurrentBalanceCached.Should().Be(1_000m);
    }

    [PostgresFact]
    public async Task Changing_the_opening_balance_changes_the_current_balance()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database, 0m);
        await using (var db = database.CreateContext())
            await Transactions(db).CreateAsync(Bia, Expense(account, 50m), default);

        AccountDto updated;
        await using (var db = database.CreateContext())
        {
            var stored = await db.Accounts.SingleAsync();
            updated = await new AccountService(db).UpdateAsync(Bia, account, Account(stored.LockVersion, opening: 5_000m), default);
        }

        updated.CurrentBalanceCached.Should().Be(4_950m);
        await using var check = database.CreateContext();
        (await check.Accounts.SingleAsync()).CurrentBalanceCached.Should().Be(4_950m);
    }

    [PostgresFact]
    public async Task Saving_over_a_newer_version_is_refused()
    {
        await using var database = await TestDatabase.CreateAsync();
        var account = await SeedAccountAsync(database, 0m);
        long seen;
        await using (var db = database.CreateContext())
            seen = (await db.Accounts.SingleAsync()).LockVersion;
        await using (var db = database.CreateContext())
            await new AccountService(db).UpdateAsync(Bia, account, Account(seen, name: "Primeira edição"), default);

        await using (var db = database.CreateContext())
        {
            var stale = () => new AccountService(db).UpdateAsync(Bia, account, Account(seen, name: "Edição atrasada"), default);
            await stale.Should().ThrowAsync<DbUpdateConcurrencyException>();
        }

        await using var check = database.CreateContext();
        (await check.Accounts.SingleAsync()).Name.Should().Be("Primeira edição");
    }

    [PostgresFact]
    public async Task An_investment_edit_over_a_newer_version_is_refused()
    {
        await using var database = await TestDatabase.CreateAsync();
        Guid id;
        long seen;
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var investment = new Investment(Bia, Guid.Empty, "Ação", null, "stock", 0, 0, 10, "BRL", "moderate");
            db.Add(investment);
            await db.SaveChangesAsync();
            (id, seen) = (investment.Id, investment.LockVersion);
            investment.UpdateCurrentPrice(11);
            await db.SaveChangesAsync();
        }

        await using var edit = database.CreateContext();
        var service = new InvestmentService(edit, new NoPrices(), new CustodyService(edit, AnalyticsServiceTests.Clock), AnalyticsServiceTests.Clock,
            new QuotedPrices(edit, new PortfolioHistoryLoader(edit, AnalyticsServiceTests.Clock), AnalyticsServiceTests.Clock), null!);
        var stale = () => service.UpdateAsync(Bia, id, new UpdateInvestmentRequest { Name = "Ação renomeada", LockVersion = seen }, default);

        await stale.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    private static async Task<Guid> SeedAccountAsync(TestDatabase database, decimal opening)
    {
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();
        var account = new Account(Bia, "Conta", "checking", "BRL", opening, true, true);
        db.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private static UpsertTransactionRequest Expense(Guid account, decimal amount) => new()
    {
        TransactionType = "expense", Description = "gasto", Status = "confirmed",
        CompetenceDate = new DateOnly(2026, 12, 1), AmountActual = amount, AccountId = account
    };

    private static UpdateAccountRequest Account(long version, decimal opening = 0m, string name = "Conta") => new()
    {
        Name = name, AccountType = "checking", CurrencyCode = "BRL", OpeningBalance = opening, LockVersion = version
    };

    private static TransactionService Transactions(FinanceDbContext db) =>
        new(db, new CustodyService(db, AnalyticsServiceTests.Clock));

    private sealed class NoPrices : IAssetPriceService
    {
        public Task<Dictionary<string, decimal>> GetPricesAsync(IEnumerable<string> tickers, CancellationToken cancellationToken) => Task.FromResult(new Dictionary<string, decimal>());
        public Task<TickerValidationResultDto?> ValidateTickerAsync(string ticker, CancellationToken cancellationToken) => Task.FromResult<TickerValidationResultDto?>(null);
        public Task<Dictionary<DateOnly, decimal>> GetHistoricalPricesAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken) => Task.FromResult(new Dictionary<DateOnly, decimal>());
        public Task<IReadOnlyCollection<CandlestickPointDto>> GetHistoricalCandlesticksAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<CandlestickPointDto>>([]);
    }

    private sealed class FailingCustody : ICustodyService
    {
        public Task RecalculatePositionAsync(Guid userId, Guid investmentId, CancellationToken ct) => throw new TimeoutException("database dropped");
        public Task RecalculateAllPositionsAsync(Guid userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<InvestmentEvent?> AddMissingPositionEventAsync(Investment investment, CancellationToken ct) => throw new NotSupportedException();
        public Task ClosePositionAsync(Investment investment, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<InvestmentEventDto>> ListEventsAsync(Guid userId, Guid investmentId, CancellationToken ct) => throw new NotSupportedException();
        public Task<InvestmentEventDto> AddSplitAsync(Guid userId, Guid investmentId, CreateSplitRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteSplitAsync(Guid userId, Guid investmentId, Guid eventId, CancellationToken ct) => throw new NotSupportedException();
        public Task<decimal> GetAccumulatedYieldAsync(Guid userId, Guid investmentId, CancellationToken ct) => throw new NotSupportedException();
    }
}
