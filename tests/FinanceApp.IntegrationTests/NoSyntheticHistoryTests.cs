using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>No history is made up where there is no data (FI00 findings FIN-12, FIN-13, FIN-14, SIM-02; TG-11).</summary>
public sealed class NoSyntheticHistoryTests
{
    private static readonly Guid Bia = Guid.NewGuid();
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero));

    [PostgresFact]
    public async Task An_asset_without_ticker_has_no_candles_and_no_snapshots_give_no_history()
    {
        await using var database = await TestDatabase.CreateAsync();
        Guid cdb;
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var asset = new Investment(Bia, Guid.Empty, "CDB", null, "cdb", 1, 1_000m, 1_100m, "BRL", "low",
                indexerType: "cdi", indexerRate: 100m, purchaseDate: new DateOnly(2026, 6, 1));
            db.Add(asset);
            await db.SaveChangesAsync();
            cdb = asset.Id;
        }

        await using var check = database.CreateContext();
        var service = new InvestmentService(check, null!, new CustodyService(check, Clock), Clock, new QuotedPrices(check, new PortfolioHistoryLoader(check, Clock), Clock), null!);
        (await service.GetInvestmentCandlesticksAsync(Bia, cdb, new DateOnly(2026, 6, 1), Clock.Today(), default)).Should().BeEmpty();
        (await service.GetHistoryAsync(Bia, null, null, default)).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task A_dollar_quote_without_the_exchange_rate_stays_at_cost_and_says_why()
    {
        await using var database = await SeededAsync(withExchangeRate: false, withQuote: true);
        var overview = await Overview(database);

        overview.Invested.Should().Be(5_000m, "R$ 5.000 paid; the US$ 200 close is never read as R$ 200");
        overview.Warnings.Should().ContainSingle(x => x.Code == "fx_unavailable").Which.Message.Should().Contain("USD");
        overview.Warnings.Should().NotContain(x => x.Code == "quote_unavailable");
    }

    [PostgresFact]
    public async Task A_dollar_asset_without_quotes_is_converted_and_marked_as_flat()
    {
        await using var database = await SeededAsync(withExchangeRate: true, withQuote: false);
        var overview = await Overview(database);

        overview.Invested.Should().Be(10m * 210m * 6m, "the last known price in dollars times today's dollar");
        overview.Warnings.Should().ContainSingle(x => x.Code == "quote_unavailable").Which.Message.Should().Contain("histórico plano");
    }

    private static async Task<FinanceApp.Contracts.Analytics.AnalyticsOverviewDto> Overview(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return await new AnalyticsService(db, new PortfolioHistoryLoader(db, Clock), Clock).GetOverviewAsync(Bia, 12, default);
    }

    /// <summary>Bia pays R$ 5.000 for 10 AAPL on 2 Nov; the last price she knows is US$ 210.</summary>
    private static async Task<TestDatabase> SeededAsync(bool withExchangeRate, bool withQuote)
    {
        var database = await TestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();
        var account = new Account(Bia, "Corretora", "checking", "BRL", 10_000m, true, true);
        var asset = new Investment(Bia, Guid.NewGuid(), "Apple", "AAPL", "stock", 10, 500m, 210m, "USD", "moderate", accountId: account.Id);
        db.AddRange(account, asset,
            new Transaction(Bia, TransactionTypes.InvestmentBuy, "teste", TransactionStatuses.Confirmed, new DateOnly(2026, 11, 2), null, 5_000m, "BRL",
                account.Id, investmentId: asset.Id, investmentQuantity: 10, unitPrice: 500m));
        if (withQuote)
            Price(db, "AAPL", "USD", (new(2026, 11, 2), 190m), (Clock.Today(), 200m));
        if (withExchangeRate)
            Price(db, "USDBRL=X", "BRL", (new(2026, 11, 2), 5m), (Clock.Today(), 6m));
        await db.SaveChangesAsync();
        return database;
    }

    private static void Price(FinanceDbContext db, string symbol, string currency, params (DateOnly Date, decimal Close)[] closes) =>
        db.MarketPrices.AddRange(closes.Select(x => new MarketPrice(symbol, x.Date, x.Close, x.Close, x.Close, x.Close, 1, currency)));
}
