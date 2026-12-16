using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>The Carteira and the analytics read one price, in reais (FI00 findings FIN-07, FIN-08, MKT-01, MKT-02; TG-10).</summary>
public sealed class OnePriceTests
{
    private static readonly Guid Bia = Guid.NewGuid();
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero));

    [PostgresFact]
    public async Task A_dollar_asset_is_worth_the_same_in_the_carteira_and_the_analytics()
    {
        await using var database = await TestDatabase.CreateAsync();
        Guid apple;
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var account = new Account(Bia, "Corretora", "checking", "BRL", 10_000m, true, true);
            // The desktop registers every asset in BRL and the old worker stored US$ 210 as the price.
            var asset = new Investment(Bia, Guid.NewGuid(), "Apple", "AAPL", "stock", 10, 500m, 210m, "BRL", "moderate", accountId: account.Id);
            db.AddRange(account, asset, Buy(account.Id, asset.Id, new(2026, 11, 2), 10, 500m));
            Price(db, "AAPL", "USD", (new(2026, 11, 2), 190m), (Clock.Today(), 200m));
            Price(db, "USDBRL=X", "BRL", (new(2026, 11, 2), 5m), (Clock.Today(), 5m));
            await db.SaveChangesAsync();
            apple = asset.Id;
        }

        await using (var db = database.CreateContext())
        {
            var listed = (await Investments(db).ListAsync(Bia, null, false, default)).Single();
            (listed.CurrentPrice, listed.CurrentValue).Should().Be((1_000m, 10_000m));
            (await Investments(db).GetPortfolioSummaryAsync(Bia, default)).CurrentValue.Should().Be(10_000m);
            (await Analytics(db).GetOverviewAsync(Bia, 12, default)).Invested.Should().Be(10_000m);
        }

        await using (var db = database.CreateContext())
            (await Prices(db).StoreAsync(null, default)).Should().Be(1);
        await using var check = database.CreateContext();
        (await check.Investments.SingleAsync(x => x.Id == apple)).CurrentPrice.Should().Be(1_000m);
    }

    [PostgresFact]
    public async Task The_summary_keeps_the_profit_of_a_sale_and_matches_performance()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var account = new Account(Bia, "Corretora", "checking", "BRL", 1_000m, true, true);
            var asset = new Investment(Bia, Guid.NewGuid(), "Petro", "PETR4", "stock", 0, 0, 15m, "BRL", "moderate", accountId: account.Id);
            db.AddRange(account, asset,
                Buy(account.Id, asset.Id, new(2026, 11, 2), 10, 10m),
                new Transaction(Bia, TransactionTypes.InvestmentSell, "teste", TransactionStatuses.Confirmed, new(2026, 12, 1), null, 150m, "BRL",
                    account.Id, investmentId: asset.Id, investmentQuantity: 10, unitPrice: 15m));
            Price(db, "PETR4.SA", "BRL", (new(2026, 11, 2), 10m), (new(2026, 12, 1), 15m));
            await db.SaveChangesAsync();
        }

        await using var read = database.CreateContext();
        var summary = await Investments(read).GetPortfolioSummaryAsync(Bia, default);
        summary.TotalReturn.Should().Be(50m, "bought 10 at 10 and sold them at 15");
        summary.TotalReturn.Should().Be((await Analytics(read).GetPerformanceAsync(Bia, new(0), default)).Period.NetGain);
    }

    private static QuotedPrices Prices(FinanceDbContext db) => new(db, new PortfolioHistoryLoader(db, Clock), Clock);
    private static AnalyticsService Analytics(FinanceDbContext db) => new(db, new PortfolioHistoryLoader(db, Clock), Clock);
    private static InvestmentService Investments(FinanceDbContext db) =>
        new(db, null!, new CustodyService(db, Clock), Clock, Prices(db), Analytics(db));

    private static Transaction Buy(Guid account, Guid asset, DateOnly date, decimal units, decimal price) =>
        new(Bia, TransactionTypes.InvestmentBuy, "teste", TransactionStatuses.Confirmed, date, null, units * price, "BRL",
            account, investmentId: asset, investmentQuantity: units, unitPrice: price);

    private static void Price(FinanceDbContext db, string symbol, string currency, params (DateOnly Date, decimal Close)[] closes) =>
        db.MarketPrices.AddRange(closes.Select(x => new MarketPrice(symbol, x.Date, x.Close, x.Close, x.Close, x.Close, 1, currency)));
}
