using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Analytics;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>
/// Ana buys 100 units at R$ 10 (plus R$ 5 of fees) on 2 Nov, which close at 11 in November and at 12 today,
/// 11 Dec, and receives R$ 20 net of R$ 5 of tax. Bia has her own account and the same ticker.
/// </summary>
public sealed class AnalyticsServiceTests
{
    internal static readonly Guid Ana = Guid.NewGuid();
    private static readonly Guid Bia = Guid.NewGuid();
    internal static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero));

    private const double November = 1100.0 / 1005 - 1;
    private const double December = 1120.0 / 1100 * 1200 / 1100 - 1;
    private const double Period = (1 + November) * (1 + December) - 1;

    [PostgresFact]
    public async Task Overview_separates_contributions_from_gains()
    {
        await using var database = await SeededAsync();
        var overview = await Run(database, x => x.GetOverviewAsync(Ana, 12, default));

        overview.From.Should().Be(new DateOnly(2026, 10, 1), "empty months before the first record are left out");
        overview.NetWorth.Should().Be(10_915m);
        overview.Cash.Should().Be(9_715m);
        overview.Invested.Should().Be(1_200m);
        overview.NetContributions.Should().Be(10_700m);
        overview.Performance.Should().BeEquivalentTo(new { NetGain = 215m, GrossGain = 225m, Costs = 10m, Realized = 20m, Unrealized = 195m });
        overview.Performance.Return.Should().BeApproximately(Period, 1e-6);
        overview.Performance.RealReturn.Should().BeLessThan(overview.Performance.Return!.Value);
        overview.Warnings.Should().ContainSingle(x => x.Code == "inflation_estimated");
        overview.Movers.Should().ContainSingle().Which.NetGain.Should().Be(120m);
        overview.Months.Select(x => (x.NetWorth, x.NetCapital, x.Income, x.Expenses, x.NetContributions, x.NetGain)).Should().Equal(
            (11_000m, 11_000m, 1_000m, 0m, 11_000m, 0m),
            (11_095m, 11_000m, 0m, 0m, 0m, 95m),
            (10_915m, 10_700m, 0m, 300m, -300m, 120m));
    }

    [PostgresFact]
    public async Task Performance_brings_the_months_the_ranking_and_the_shares()
    {
        await using var database = await SeededAsync();
        var performance = await Run(database, x => x.GetPerformanceAsync(Ana, new(12), default));

        performance.CurrentMonth.NetGain.Should().Be(120m);
        performance.CurrentMonth.Return.Should().BeApproximately(December, 1e-6);
        performance.Months.Select(x => x.Return).Should().HaveCount(2);
        performance.Months[^1].CumulativeReturn.Should().BeApproximately(Period, 1e-6);
        performance.Months[^1].CumulativeNetGain.Should().Be(215m);
        var asset = performance.Assets.Should().ContainSingle().Subject;
        asset.Should().BeEquivalentTo(new { Name = "Petro da Ana", Institution = "Corretora Sol", PriceSource = "market", Value = 1_200m, ReturnRank = 1 });
        performance.ByInstitution.Should().ContainSingle().Which.Should().Be(new GainShareDto("Corretora Sol", 215m, 1));
    }

    [PostgresFact]
    public async Task A_cdb_shows_the_income_tax_and_iof_of_a_redemption_today()
    {
        await using var database = await SeededAsync();
        await using (var db = database.CreateContext())
        {
            var account = new Account(Ana, "Banco", "checking", "BRL", 2_000m, true, true, "Banco Lua");
            var cdb = new Investment(Ana, Guid.NewGuid(), "CDB Lua", null, "cdb", 2, 750, 750, "BRL", "low", indexerType: "cdi", indexerRate: 100m, accountId: account.Id);
            db.AddRange(account, cdb,
                Confirmed(Ana, TransactionTypes.InvestmentBuy, new(2026, 11, 2), 1_000m, account.Id, cdb.Id, 1, 1_000m),
                Confirmed(Ana, TransactionTypes.InvestmentBuy, new(2026, 12, 1), 500m, account.Id, cdb.Id, 1, 500m));
            await db.SaveChangesAsync();
        }

        var performance = await Run(database, x => x.GetPerformanceAsync(Ana, new(12), default));

        await using var read = database.CreateContext();
        var cdi = (await read.IndexRates.Where(x => x.IndexCode == IndexCodes.Cdi).ToListAsync()).ToDictionary(x => x.RefDate, x => x.Rate);
        var curve = Domain.Analytics.GrowthCurve.FromDailyRates(cdi, new(2026, 11, 2), Clock.Today())!;
        var older = 1_000m * (decimal)curve.Growth(new(2026, 11, 2), Clock.Today());
        var newer = 500m * (decimal)curve.Growth(new(2026, 12, 1), Clock.Today());
        var iof = newer * .66m;
        var expectedTax = older * .225m + (newer - iof) * .225m;

        var asset = performance.Assets.Single(x => x.Name == "CDB Lua");
        asset.Tax.Should().NotBeNull("a CDB pays income tax on redemption");
        var tax = asset.Tax!;
        tax.Iof.Should().BeApproximately(iof, 0.01m, "the December application is 10 days old");
        tax.IncomeTax.Should().BeApproximately(expectedTax, 0.01m, "both applications are in the 22.5% bracket");
        tax.NetValue.Should().Be(asset.Value - tax.IncomeTax - tax.Iof);
        tax.NextRateCut.Should().Be(new DateOnly(2027, 5, 2), "the November application reaches 181 days then");
        tax.NextRate.Should().Be(.20m);
        performance.Assets.Single(x => x.Name == "Petro da Ana").Tax.Should().BeNull("stocks follow other rules");
    }

    [PostgresFact]
    public async Task Comparison_measures_references_over_the_days_with_money_invested()
    {
        await using var database = await SeededAsync();
        var comparison = await Run(database, x => x.GetComparisonAsync(Ana, new(12), default));

        // 29 business days after the purchase.
        var cdi = Math.Pow(1.0005, 29) - 1;
        var reference = comparison.References.Single(x => x.Code == "cdi");
        reference.Return.Should().BeApproximately(cdi, 1e-6);
        reference.Excess.Should().BeApproximately(Period - cdi, 2e-6);
        comparison.Assets.Single().ExcessOverCdi.Should().BeApproximately(Period - cdi, 2e-6);
        comparison.References.Single(x => x.Code == "ibovespa").Return.Should().BeApproximately(0.10, 1e-6);
        comparison.References.Single(x => x.Code == "sp500_brl").Return.Should().BeApproximately(1.10 * 1.20 - 1, 1e-6, "the index and the dollar both moved");
        comparison.References.Single(x => x.Code == "personal_target").Return.Should().BeNull("no target was informed");
    }

    [PostgresFact]
    public async Task A_split_keeps_value_and_gain()
    {
        await using var database = await SeededAsync();
        await using (var db = database.CreateContext())
        {
            var asset = await db.Investments.SingleAsync(x => x.UserId == Ana && !x.IsWatchlist);
            await new CustodyService(db, Clock).AddSplitAsync(Ana, asset.Id, new(new DateOnly(2026, 12, 7), 2), default);
            (asset.Quantity, asset.AveragePrice).Should().Be((200m, 5m));
            // The quote source divides the whole past when a split happens.
            await db.Database.ExecuteSqlRawAsync("""UPDATE market_prices SET "Close" = "Close" / 2 WHERE "Symbol" = 'PETR4.SA'""");
        }

        var overview = await Run(database, x => x.GetOverviewAsync(Ana, 12, default));
        overview.Invested.Should().Be(1_200m);
        overview.Months.Select(x => x.NetGain).Should().Equal(0m, 95m, 120m);

        await using (var db = database.CreateContext())
        {
            var custody = new CustodyService(db, Clock);
            var asset = await db.Investments.SingleAsync(x => x.UserId == Ana && !x.IsWatchlist);
            var split = (await custody.ListEventsAsync(Ana, asset.Id, default)).Single();
            await custody.DeleteSplitAsync(Ana, asset.Id, split.Id, default);
            (asset.Quantity, asset.AveragePrice).Should().Be((100m, 10m));
        }
    }

    [PostgresFact]
    public async Task Nobody_sees_or_changes_data_of_another_user()
    {
        await using var database = await SeededAsync();
        await using var db = database.CreateContext();
        var anas = await db.Investments.SingleAsync(x => x.UserId == Ana && !x.IsWatchlist);
        var custody = new CustodyService(db, Clock);

        var overview = await Run(database, x => x.GetOverviewAsync(Bia, 12, default));
        overview.NetWorth.Should().Be(500m + 120m);
        overview.Movers.Should().OnlyContain(x => x.Name == "Petro da Bia");
        var performance = await Run(database, x => x.GetPerformanceAsync(Bia, new(12, InvestmentId: anas.Id), default));
        performance.Assets.Should().BeEmpty();
        performance.Filters.Assets.Should().OnlyContain(x => x.Name == "Petro da Bia");
        (await Run(database, x => x.GetWatchlistAsync(Bia, 12, default))).Assets.Should().BeEmpty();

        await Run(database, x => x.SaveProjectionSettingsAsync(Ana, new(800_000m, new DateOnly(2038, 12, 11), 3_500m, 4_000m, 0.11), default));
        (await Run(database, x => x.GetProjectionSettingsAsync(Bia, default))).TargetAmount.Should().BeNull();

        var day = new DateOnly(2026, 12, 1);
        await FluentActions.Awaiting(() => custody.ListEventsAsync(Bia, anas.Id, default)).Should().ThrowAsync<KeyNotFoundException>();
        await FluentActions.Awaiting(() => custody.AddSplitAsync(Bia, anas.Id, new(day, 2), default)).Should().ThrowAsync<KeyNotFoundException>();
        var split = await custody.AddSplitAsync(Ana, anas.Id, new(day, 2), default);
        await FluentActions.Awaiting(() => custody.DeleteSplitAsync(Bia, anas.Id, split.Id, default)).Should().ThrowAsync<KeyNotFoundException>();
    }

    [PostgresFact]
    public async Task Projection_starts_from_the_net_worth_and_uses_the_saved_goal()
    {
        await using var database = await SeededAsync();
        var initial = await Run(database, x => x.GetProjectionAsync(Ana, default));
        initial.StartingAmount.Should().Be(10_915m);
        initial.ContributionIsEstimated.Should().BeTrue();
        initial.MonthlyContribution.Should().Be(500m, "R$ 1,000 over October and November");
        initial.Scenarios.Should().OnlyContain(x => x.MinimumMonthlyContribution == null);

        await Run(database, x => x.SaveProjectionSettingsAsync(Ana, new(800_000m, new DateOnly(2038, 12, 11), 3_500m, 4_000m, 0.11), default));
        var planned = await Run(database, x => x.GetProjectionAsync(Ana, default));
        planned.Months.Should().Be(144);
        planned.Checkpoints.Should().HaveCount(13);
        planned.CapitalForDesiredIncome.Should().Be(1_200_000m);
        planned.Scenarios.Select(x => x.Code).Should().Equal("pessimistic", "base", "optimistic");
        planned.Scenarios.Should().OnlyContain(x => x.RealBalances.Count == 13 && x.MinimumMonthlyContribution > 0);

        var comparison = await Run(database, x => x.GetComparisonAsync(Ana, new(12), default));
        comparison.References.Single(x => x.Code == "personal_target").Return.Should().BeApproximately(Math.Pow(1.11, 39 / 365.0) - 1, 1e-6);
    }

    [PostgresFact]
    public async Task Invalid_settings_periods_and_splits_are_refused()
    {
        await using var database = await SeededAsync();
        var valid = new ProjectionSettingsDto(null, null, null, null, null);
        foreach (var invalid in new[] { valid with { TargetAmount = -1 }, valid with { WithdrawalRate = 0 }, valid with { BaseRealReturn = 0.5 }, valid with { InflationRate = double.NaN }, valid with { TargetDate = new DateOnly(2020, 1, 1) } })
            await FluentActions.Awaiting(() => Run(database, x => x.SaveProjectionSettingsAsync(Ana, invalid, default))).Should().ThrowAsync<ValidationException>();
        await FluentActions.Awaiting(() => Run(database, x => x.GetOverviewAsync(Ana, -1, default))).Should().ThrowAsync<ValidationException>();

        await using var db = database.CreateContext();
        var asset = await db.Investments.SingleAsync(x => x.UserId == Ana && !x.IsWatchlist);
        foreach (var split in new CreateSplitRequest[] { new(new(2026, 12, 1), 0), new(new(2026, 12, 1), 1), new(new(2027, 1, 1), 2) })
            await FluentActions.Awaiting(() => new CustodyService(db, Clock).AddSplitAsync(Ana, asset.Id, split, default)).Should().ThrowAsync<ValidationException>();
    }

    [PostgresFact]
    public async Task Watchlist_ranks_only_assets_with_enough_history()
    {
        await using var database = await SeededAsync();
        var watchlist = await Run(database, x => x.GetWatchlistAsync(Ana, 12, default));

        watchlist.Assets.Select(x => (x.Name, x.Rank)).Should().Equal(("Com histórico", 1), ("Sem histórico", null));
        var ranked = watchlist.Assets[0];
        ranked.Indicators!.Trend.Should().Be("up");
        ranked.Indicators.DistanceFromHigh.Should().Be(0);
        ranked.Months.Should().HaveCount(12).And.OnlyContain(x => x.Average200 != null);
        watchlist.Assets[1].Indicators.Should().BeNull();
        (await Run(database, x => x.GetOverviewAsync(Ana, 12, default))).Invested.Should().Be(1_200m, "watched assets are not owned");
    }

    [PostgresFact]
    public async Task An_empty_account_gets_empty_answers()
    {
        await using var database = await SeededAsync();
        var nobody = Guid.NewGuid();
        (await Run(database, x => x.GetOverviewAsync(nobody, 0, default))).NetWorth.Should().Be(0);
        (await Run(database, x => x.GetPerformanceAsync(nobody, new(12), default))).Period.Return.Should().BeNull();
        (await Run(database, x => x.GetComparisonAsync(nobody, new(0), default))).Assets.Should().BeEmpty();
        (await Run(database, x => x.GetWatchlistAsync(nobody, 12, default))).Assets.Should().BeEmpty();
        (await Run(database, x => x.GetProjectionAsync(nobody, default))).StartingAmount.Should().Be(0);
    }

    private static async Task<T> Run<T>(TestDatabase database, Func<IAnalyticsService, Task<T>> query)
    {
        await using var db = database.CreateContext();
        return await query(new AnalyticsService(db, new PortfolioHistoryLoader(db, Clock), Clock));
    }

    internal static async Task<TestDatabase> SeededAsync()
    {
        var database = await TestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();

        SeedUser(db, Ana, "Ana", 10_000m, units: 100, fees: 5m, income: 1_000m);
        SeedUser(db, Bia, "Bia", 600m, units: 10, fees: 0m, income: 0m);
        var watched = new Investment(Ana, Guid.NewGuid(), "Com histórico", "AAAA3", "stock", 0, 0, 0, "BRL", "low", isWatchlist: true);
        db.Investments.AddRange(watched, new Investment(Ana, Guid.NewGuid(), "Sem histórico", "BBBB3", "stock", 0, 0, 0, "BRL", "low", isWatchlist: true));

        var today = Clock.Today();
        Price(db, "PETR4.SA", "BRL", (new(2026, 11, 2), 10m), (new(2026, 11, 30), 11m), (today, 12m));
        Price(db, "^BVSP", "BRL", (new(2026, 11, 2), 100_000m), (today, 110_000m));
        Price(db, "^GSPC", "USD", (new(2026, 11, 2), 5_000m), (today, 5_500m));
        Price(db, "USDBRL=X", "BRL", (new(2026, 11, 2), 5m), (today, 6m));
        Price(db, "AAAA3.SA", "BRL", Enumerable.Range(0, 700).Select(x => (today.AddDays(x - 699), 10m + x * 0.01m)).ToArray());
        for (var day = new DateOnly(2026, 10, 1); day <= today; day = day.AddDays(1))
        {
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                db.IndexRates.Add(new IndexRate(IndexCodes.Cdi, day, 0.0005m));
        }
        db.IndexRates.AddRange(new IndexRate(IndexCodes.Ipca, new(2026, 10, 1), 0.004m), new IndexRate(IndexCodes.Ipca, new(2026, 11, 1), 0.005m));
        await db.SaveChangesAsync();
        return database;
    }

    private static void SeedUser(FinanceDbContext db, Guid user, string name, decimal opening, decimal units, decimal fees, decimal income)
    {
        var account = new Account(user, "Conta", "checking", "BRL", opening, true, true, "Corretora Sol");
        var asset = new Investment(user, Guid.NewGuid(), $"Petro da {name}", "PETR4", "stock", units, 10, 12, "BRL", "low", accountId: account.Id);
        db.AddRange(account, asset);
        var buy = Confirmed(user, TransactionTypes.InvestmentBuy, new(2026, 11, 2), units * 10 + fees, account.Id, asset.Id, units, 10m);
        buy.SetCosts(fees, null);
        db.Add(buy);
        if (income == 0)
            return;
        var dividend = Confirmed(user, TransactionTypes.InvestmentYield, new(2026, 12, 1), 20m, account.Id, asset.Id);
        dividend.SetCosts(null, 5m);
        db.AddRange(
            dividend,
            Confirmed(user, TransactionTypes.Income, new(2026, 10, 5), income, account.Id),
            Confirmed(user, TransactionTypes.Expense, new(2026, 12, 3), 300m, account.Id));
    }

    private static Transaction Confirmed(Guid user, string type, DateOnly date, decimal amount, Guid accountId, Guid? investmentId = null, decimal? units = null, decimal? price = null) =>
        new(user, type, "teste", TransactionStatuses.Confirmed, date, null, amount, "BRL", accountId, investmentId: investmentId, investmentQuantity: units, unitPrice: price);

    private static void Price(FinanceDbContext db, string symbol, string currency, params (DateOnly Date, decimal Close)[] closes) =>
        db.MarketPrices.AddRange(closes.Select(x => new MarketPrice(symbol, x.Date, x.Close, x.Close, x.Close, x.Close, 1, currency)));
}
