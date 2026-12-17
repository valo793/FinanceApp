using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>Deleting an asset keeps its past and the day is the person's day (FI00 findings FIN-16, FIN-22; TG-15, TG-17).</summary>
public sealed class DeletedAssetHistoryTests
{
    private static readonly Guid Bia = Guid.NewGuid();

    // 22:30 in São Paulo on the 31st, already 1 January in UTC.
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 31, 22, 30, 0, TimeSpan.FromHours(-3)));

    [PostgresFact]
    public async Task A_deleted_asset_with_a_position_keeps_its_value_until_the_deletion()
    {
        await using var database = await TestDatabase.CreateAsync();
        Guid petro;
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var account = new Account(Bia, "Corretora", "checking", "BRL", 1_000m, true, true);
            var asset = new Investment(Bia, Guid.NewGuid(), "Petro", "PETR4", "stock", 0, 0, 12m, "BRL", "moderate", accountId: account.Id);
            db.AddRange(account, asset,
                new Transaction(Bia, TransactionTypes.InvestmentBuy, "teste", TransactionStatuses.Confirmed, new(2026, 11, 2), null, 100m, "BRL",
                    account.Id, investmentId: asset.Id, investmentQuantity: 10, unitPrice: 10m),
                new MarketPrice("PETR4.SA", new(2026, 11, 2), 10m, 10m, 10m, 10m, 1, "BRL"),
                new MarketPrice("PETR4.SA", new(2026, 12, 30), 12m, 12m, 12m, 12m, 1, "BRL"));
            await db.SaveChangesAsync();
            petro = asset.Id;
        }

        await using (var db = database.CreateContext())
        {
            var custody = new CustodyService(db, Clock);
            await custody.RecalculatePositionAsync(Bia, petro, default);
            await new InvestmentService(db, null!, custody, Clock, new QuotedPrices(db, new PortfolioHistoryLoader(db, Clock), Clock), null!)
                .DeleteAsync(Bia, petro, default);
        }

        await using (var db = database.CreateContext())
        {
            var history = await new PortfolioHistoryLoader(db, Clock).LoadAsync(Bia, default);
            var timeline = history.Assets.Should().ContainSingle(x => x.Investment.Id == petro).Which.Timeline;
            history.Today.Should().Be(new DateOnly(2026, 12, 31), "22:30 in São Paulo is still the 31st");
            timeline.On(new(2026, 12, 30)).Value.Should().Be(120m);
            timeline.On(history.Today).Value.Should().Be(0m);
            timeline.On(history.Today).Outflow.Should().Be(120m, "it leaves at the value of the day, not as a loss");
            (await db.InvestmentEvents.SingleAsync(x => x.InvestmentId == petro && x.EventType == InvestmentEventTypes.Adjustment))
                .EventDate.Should().Be(new DateOnly(2026, 12, 31));
            (await new AnalyticsService(db, new PortfolioHistoryLoader(db, Clock), Clock).GetPerformanceAsync(Bia, new(0), default))
                .Period.NetGain.Should().Be(20m, "bought at 10, worth 12 when deleted");
        }
    }

    [Xunit.Fact]
    public void An_instant_is_dated_where_the_person_lives() =>
        ((FinanceApp.Application.Abstractions.IClock)Clock).DateOf(Clock.UtcNow).Should().Be(new DateOnly(2026, 12, 31));
}
