using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>A split published by the quote source waits for the person to confirm it (FI00 finding MKT-09; TG-18).</summary>
public sealed class SplitWarningTests
{
    private static readonly Guid Bia = Guid.NewGuid();
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero));

    [PostgresFact]
    public async Task A_published_split_is_reported_until_the_person_registers_it()
    {
        await using var database = await TestDatabase.CreateAsync();
        Guid petro;
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var account = new Account(Bia, "Corretora", "checking", "BRL", 1_000m, true, true);
            var asset = new Investment(Bia, Guid.NewGuid(), "Petro", "PETR4", "stock", 0, 0, 15m, "BRL", "moderate", accountId: account.Id);
            db.AddRange(account, asset,
                new Transaction(Bia, TransactionTypes.InvestmentBuy, "teste", TransactionStatuses.Confirmed, new(2026, 11, 2), null, 300m, "BRL",
                    account.Id, investmentId: asset.Id, investmentQuantity: 10, unitPrice: 30m),
                new MarketPrice("PETR4.SA", new(2026, 11, 2), 15m, 15m, 15m, 15m, 1, "BRL"),
                new MarketPrice("PETR4.SA", Clock.Today(), 16m, 16m, 16m, 16m, 1, "BRL"),
                new MarketSplit("PETR4.SA", new(2026, 12, 1), 2m),
                new MarketSplit("PETR4.SA", new(2026, 10, 1), 0.1m)); // before the purchase: not this person's
            await db.SaveChangesAsync();
            petro = asset.Id;
        }

        await using (var db = database.CreateContext())
        {
            var warning = (await Analytics(db).GetOverviewAsync(Bia, 12, default)).Warnings.Should()
                .ContainSingle(x => x.Code == "split_unconfirmed").Which;
            warning.InvestmentId.Should().Be(petro);
            warning.Message.Should().Contain("desdobramento de 1 para 2 em 01/12/2026");
        }

        await using (var db = database.CreateContext())
        {
            // Registered by hand a day off the ex-date.
            db.InvestmentEvents.Add(InvestmentEvent.Split(Bia, petro, new(2026, 12, 2), 2m));
            await db.SaveChangesAsync();
        }

        await using (var db = database.CreateContext())
            (await Analytics(db).GetOverviewAsync(Bia, 12, default)).Warnings.Should().NotContain(x => x.Code == "split_unconfirmed");
    }

    private static AnalyticsService Analytics(FinanceDbContext db) => new(db, new PortfolioHistoryLoader(db, Clock), Clock);
}
