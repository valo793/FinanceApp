using FinanceApp.Contracts.Investments;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>An asset registered with a quantity must keep it when transactions arrive later.</summary>
public sealed class PositionIntegrityTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public async Task Yield_on_an_asset_registered_with_a_quantity_keeps_the_position()
    {
        await using var db = CreateDbContext();
        var (investments, transactions) = CreateServices(db);
        var asset = await investments.CreateAsync(UserId, NewAsset(100m, 10m), default);

        await transactions.CreateAsync(UserId, Operation("investment_yield", asset.Id, amount: 50m), default);

        var after = await investments.GetAsync(UserId, asset.Id, default);
        after.Quantity.Should().Be(100m);
        after.AveragePrice.Should().Be(10m);
    }

    [Fact]
    public async Task Buy_adds_to_the_registered_position_even_when_dated_before_the_registration()
    {
        await using var db = CreateDbContext();
        var (investments, transactions) = CreateServices(db);
        var asset = await investments.CreateAsync(UserId, NewAsset(100m, 10m), default);

        await transactions.CreateAsync(UserId, Operation("investment_buy", asset.Id, quantity: 100m, price: 20m, date: new DateOnly(2026, 1, 5)), default);

        var after = await investments.GetAsync(UserId, asset.Id, default);
        after.Quantity.Should().Be(200m);
        after.AveragePrice.Should().Be(15m);
    }

    [Fact]
    public async Task Old_sale_reduces_the_registered_position()
    {
        await using var db = CreateDbContext();
        var (investments, transactions) = CreateServices(db);
        var asset = await investments.CreateAsync(UserId, NewAsset(100m, 10m), default);

        await transactions.CreateAsync(UserId, Operation("investment_sell", asset.Id, quantity: 40m, price: 20m, date: new DateOnly(2026, 1, 5)), default);

        var after = await investments.GetAsync(UserId, asset.Id, default);
        after.Quantity.Should().Be(60m);
        after.AveragePrice.Should().Be(10m);
    }

    [Fact]
    public async Task Manual_correction_survives_the_next_transaction()
    {
        await using var db = CreateDbContext();
        var (investments, transactions) = CreateServices(db);
        var asset = await investments.CreateAsync(UserId, NewAsset(100m, 10m), default);

        await investments.UpdateAsync(UserId, asset.Id, new UpdateInvestmentRequest
        {
            Name = "Ativo", Ticker = "TEST3", Quantity = 80m, AveragePrice = 12.5m, CurrentPrice = 10m, LockVersion = 1
        }, default);
        await transactions.CreateAsync(UserId, Operation("investment_yield", asset.Id, amount: 5m), default);

        var after = await investments.GetAsync(UserId, asset.Id, default);
        after.Quantity.Should().Be(80m);
        after.AveragePrice.Should().Be(12.5m);
    }

    [Fact]
    public async Task Update_without_costs_keeps_the_stored_ones()
    {
        await using var db = CreateDbContext();
        var (investments, transactions) = CreateServices(db);
        var asset = await investments.CreateAsync(UserId, NewAsset(1m, 10m), default);
        var created = await transactions.CreateAsync(UserId, new UpsertTransactionRequest
        {
            TransactionType = "investment_yield", Description = "JCP", Status = "confirmed", AmountActual = 85m,
            InvestmentId = asset.Id, TaxesAmount = 15m, CompetenceDate = new DateOnly(2026, 5, 1)
        }, default);

        var updated = await transactions.UpdateAsync(UserId, created.Id, Operation("investment_yield", asset.Id, amount: 85m), default);

        updated.TaxesAmount.Should().Be(15m);
    }

    [Fact]
    public async Task Backfill_explains_legacy_positions_once()
    {
        await using var db = CreateDbContext();
        var (investments, transactions) = CreateServices(db);
        var stock = new Investment(UserId, Guid.Empty, "Ação", "TEST3", "stock", 100m, 10m, 12m, "BRL", "low", purchaseDate: new DateOnly(2025, 3, 1));
        var cdb = new Investment(UserId, Guid.Empty, "CDB", null, "cdb", 1m, 1000m, 1080m, "BRL", "low");
        var watched = new Investment(UserId, Guid.Empty, "Seguido", "WATC3", "stock", 5m, 1m, 1m, "BRL", "low", isWatchlist: true);
        db.Investments.AddRange(stock, cdb, watched);
        await db.SaveChangesAsync();
        var backfill = new AnalyticsBackfill(db, new CustodyService(db, new SystemClock()), new SystemClock());

        var first = await backfill.RunAsync(dryRun: false, default);
        var second = await backfill.RunAsync(dryRun: false, default);

        first.Select(x => (x.InvestmentId, x.Kind)).Should().BeEquivalentTo(new[]
        {
            (stock.Id, "opening"), (cdb.Id, "opening"), (cdb.Id, "price_mark")
        });
        first[0].Date.Should().Be(new DateOnly(2025, 3, 1));
        second.Should().BeEmpty();

        await transactions.CreateAsync(UserId, Operation("investment_yield", stock.Id, amount: 5m), default);
        (await investments.GetAsync(UserId, stock.Id, default)).Quantity.Should().Be(100m);
    }

    internal static CreateInvestmentRequest NewAsset(decimal quantity, decimal averagePrice) => new()
    {
        Name = "Ativo",
        Ticker = "TEST3",
        Quantity = quantity,
        AveragePrice = averagePrice,
        CurrentPrice = averagePrice
    };

    internal static UpsertTransactionRequest Operation(string type, Guid investmentId, decimal? amount = null, decimal? quantity = null, decimal? price = null, DateOnly? date = null) => new()
    {
        TransactionType = type,
        Description = type,
        Status = "confirmed",
        CompetenceDate = date ?? DateOnly.FromDateTime(DateTime.Today),
        AmountActual = amount ?? quantity * price,
        InvestmentId = investmentId,
        InvestmentQuantity = quantity,
        UnitPrice = price
    };

    internal static (InvestmentService Investments, TransactionService Transactions) CreateServices(FinanceDbContext db)
    {
        var clock = new SystemClock();
        var custody = new CustodyService(db, clock);
        var prices = new QuotedPrices(db, new PortfolioHistoryLoader(db, clock), clock);
        return (new InvestmentService(db, null!, custody, clock, prices, null!), new TransactionService(db, custody));
    }

    internal static FinanceDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase($"positions-{Guid.NewGuid()}").Options);
}
