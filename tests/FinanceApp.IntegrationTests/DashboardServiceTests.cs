using FinanceApp.Contracts.Dashboards;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.IntegrationTests;

/// <summary>
/// The Dashboard shows the same figures as the analytics overview (FI00 findings FIN-01, FIN-02, FIN-03).
/// Today is 11 Dec 2026 (<see cref="AnalyticsServiceTests.Clock"/>).
/// </summary>
public sealed class DashboardServiceTests
{
    private static readonly FixedClock Clock = AnalyticsServiceTests.Clock;
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly DateOnly EndOfDecember = new(2026, 12, 31);

    [PostgresFact]
    public async Task Without_investments_the_month_shows_only_what_was_confirmed()
    {
        await using var database = await TestDatabase.CreateAsync();
        var caio = Guid.NewGuid();
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            var account = new Account(caio, "Conta", "checking", "BRL", 0m, includeInNetWorth: true, isManual: true);
            var card = new Account(caio, "Cartão", "credit_card", "BRL", 1_000m, includeInNetWorth: false, isManual: true);
            var house = new ExpenseCategory(caio, "Casa");
            db.AddRange(account, card, house,
                Entry(caio, TransactionTypes.Income, TransactionStatuses.Confirmed, new(2026, 12, 2), 8_000m, account.Id),
                Entry(caio, TransactionTypes.Expense, TransactionStatuses.Confirmed, new(2026, 12, 3), 2_000m, account.Id, house.Id),
                Entry(caio, TransactionTypes.Expense, TransactionStatuses.Planned, new(2026, 12, 20), 3_000m, account.Id));
            await db.SaveChangesAsync();
        }

        var overview = await Run(database, caio, December, EndOfDecember);

        overview.MonthIncome.Should().Be(8_000m);
        overview.MonthExpenses.Should().Be(2_000m);
        overview.NetResult.Should().Be(6_000m);
        overview.CurrentBalance.Should().Be(6_000m, "the card is kept out of the net worth");
        overview.InvestedNetWorth.Should().Be(0m);
        overview.ProjectedBalance.Should().Be(3_000m);
        overview.AvailableBalance.Should().Be(6_000m, "the available balance is the cash, without investments (FI16)");
        overview.ProjectedAvailableBalance.Should().Be(3_000m);
        overview.PendingRecurrences.Should().Be(1);
        overview.ExpenseByCategory.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { Name = "Casa", Amount = 2_000m, Percentage = 100m });
        overview.WaterfallSeries.Should().NotContain(x => x.Label.Contains("Mercado"));
        overview.CashflowSeries.Sum(x => x.Expense).Should().Be(2_000m, "planned expenses are not spending yet");
    }

    [PostgresFact]
    public async Task With_investments_the_dashboard_matches_the_analytics_overview()
    {
        await using var database = await AnalyticsServiceTests.SeededAsync();
        var ana = AnalyticsServiceTests.Ana;

        var overview = await Run(database, ana, December, EndOfDecember);
        FinanceApp.Contracts.Analytics.AnalyticsOverviewDto analytics;
        await using (var db = database.CreateContext())
            analytics = await new AnalyticsService(db, new PortfolioHistoryLoader(db, Clock), Clock).GetOverviewAsync(ana, 12, default);

        overview.CurrentBalance.Should().Be(analytics.NetWorth);
        overview.InvestedNetWorth.Should().Be(analytics.Invested);
        overview.AvailableBalance.Should().Be(analytics.Cash);
        overview.MonthIncome.Should().Be(analytics.Months[^1].Income);
        overview.MonthExpenses.Should().Be(analytics.Months[^1].Expenses);
        overview.ExpenseByCategory.Should().NotContain(x => x.Name.StartsWith("Investimentos"));
        Waterfall(overview).Should().Be(overview.WaterfallSeries.Single(x => x.Type == "end").Value);
        overview.WaterfallSeries.Single(x => x.Label == "Investimentos").Value.Should().Be(analytics.Months[^1].NetGain);
    }

    [PostgresFact]
    public async Task A_past_month_is_shown_as_it_ended()
    {
        await using var database = await AnalyticsServiceTests.SeededAsync();

        var november = await Run(database, AnalyticsServiceTests.Ana, new(2026, 11, 1), new(2026, 11, 30));

        november.CurrentBalance.Should().Be(11_095m, "the net worth on 30 Nov, not today's");
        november.InvestedNetWorth.Should().Be(1_100m);
        november.MonthIncome.Should().Be(0m);
        november.MonthExpenses.Should().Be(0m);
        november.WaterfallSeries.Single(x => x.Label == "Investimentos").Value.Should().Be(95m);
        Waterfall(november).Should().Be(11_095m);
    }

    private static decimal Waterfall(DashboardOverviewDto overview) =>
        overview.WaterfallSeries.Where(x => x.Type != "end").Sum(x => x.Type == "decrease" ? -x.Value : x.Value);

    private static async Task<DashboardOverviewDto> Run(TestDatabase database, Guid user, DateOnly from, DateOnly to)
    {
        await using var db = database.CreateContext();
        return await new DashboardService(db, new PortfolioHistoryLoader(db, Clock)).GetOverviewAsync(user, from, to, default);
    }

    private static Transaction Entry(Guid user, string type, string status, DateOnly date, decimal amount, Guid accountId, Guid? category = null) =>
        new(user, type, "teste", status, date, amount, null, "BRL", accountId, expenseCategoryId: category);
}
