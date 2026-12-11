using FinanceApp.Domain.Analytics;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.Analytics;

public sealed class PerformanceTests
{
    private static readonly DateOnly Jan1 = new(2026, 1, 1);

    [Fact]
    public void Contributions_change_the_value_but_not_the_return()
    {
        // 10% up, then a contribution nine times larger, then 10% up again.
        var timeline = Build([Buy(0, 10, 100), Buy(10, 90, 110)], 20, (0, 100), (10, 110), (20, 121));

        var result = Performance.Summarize(timeline, Jan1, Day(20));

        result.Return.Should().BeApproximately(0.21, 1e-9);
        result.Gain.Should().Be(100m + 1100m);
        result.NetContribution.Should().Be(1000m + 9900m);
        result.EndValue.Should().Be(result.StartValue + result.NetContribution + result.Gain);
    }

    [Fact]
    public void Gain_splits_into_realized_and_unrealized_net_of_costs()
    {
        var ledger = new[]
        {
            Buy(0, 100, 10, costs: 5),
            new LedgerEntry(Day(5), default, LedgerEntryKind.Yield, 0, 100, Cash: 85, Costs: 15),
            new LedgerEntry(Day(10), default, LedgerEntryKind.Sell, 50, 600, Cash: 590, Costs: 10)
        };
        var result = Performance.Summarize(Build(ledger, 10, (0, 10), (10, 12)), Jan1, Day(10));

        // Sale: 590 received for units that cost 500. Still held: 50 units, +2 each, minus the purchase fee.
        result.Realized.Should().Be(85 + 90);
        result.Unrealized.Should().Be(100 - 5);
        result.Costs.Should().Be(30);
        result.GrossGain.Should().Be(200 + 100, "the price rose 2 on 100 units and the gross yield was 100");
    }

    [Fact]
    public void Monthly_returns_chain_to_the_period_return()
    {
        var timeline = Build([Buy(0, 1, 100)], 89, (0, 100), (20, 104), (45, 97), (80, 130));

        var months = Performance.ByMonth(timeline, Jan1, Day(89));
        var period = Performance.Summarize(timeline, Jan1, Day(89));

        months.Should().HaveCount(3);
        months.Aggregate(1.0, (level, x) => level * (1 + x.Return!.Value)).Should().BeApproximately(1 + period.Return!.Value, 1e-9);
        months.Sum(x => x.Gain).Should().Be(period.Gain);
    }

    [Fact]
    public void Registering_a_position_the_user_already_had_is_not_a_gain()
    {
        var opening = new LedgerEntry(Day(3), default, LedgerEntryKind.Opening, 100, 1000);

        var result = Performance.Summarize(Build([opening], 10, (0, 30), (10, 33)), Jan1, Day(10));

        result.Gain.Should().Be(300);
        result.Return.Should().BeApproximately(0.10, 1e-9);
    }

    [Fact]
    public void Split_keeps_value_and_return()
    {
        // The source already divided the old close by the 4-for-1 split.
        var ledger = new[] { Buy(0, 10, 100), new LedgerEntry(Day(5), default, LedgerEntryKind.Split, 0, 0, SplitFactor: 4) };
        var timeline = Build(ledger, 10, (0, 25), (5, 25), (10, 27.5m));

        timeline.On(Day(4)).Value.Should().Be(1000);
        timeline.On(Day(5)).Value.Should().Be(1000);
        Performance.Summarize(timeline, Jan1, Day(10)).Return.Should().BeApproximately(0.10, 1e-9);
    }

    [Fact]
    public void Fixed_income_accrues_each_deposit_from_its_own_date()
    {
        var accrual = GrowthCurve.FromYearlyRate(0.10, Jan1, Day(365));

        var timeline = AssetTimeline.Build([Buy(0, 1, 1000), Buy(365, 1, 1000)], new AssetPricing(Accrual: accrual), Day(365));

        timeline.On(Day(365)).Value.Should().BeApproximately(2100m, 0.01m);
        Performance.Summarize(timeline, Jan1, Day(365)).Gain.Should().BeApproximately(100m, 0.01m);
    }

    [Fact]
    public void Price_informed_by_the_user_replaces_the_estimate()
    {
        var marks = new Dictionary<DateOnly, decimal> { [Day(10)] = 1080 };
        var timeline = AssetTimeline.Build([Buy(0, 2, 1000)], new AssetPricing(Marks: marks), Day(12));

        timeline.On(Day(9)).Value.Should().Be(2000);
        timeline.On(Day(12)).Value.Should().Be(2160);
    }

    [Fact]
    public void Closed_position_keeps_its_gain_and_later_income()
    {
        var ledger = new[]
        {
            Buy(0, 10, 10),
            new LedgerEntry(Day(5), default, LedgerEntryKind.Sell, 10, 120, Cash: 120),
            new LedgerEntry(Day(8), default, LedgerEntryKind.Yield, 0, 7, Cash: 7)
        };
        var result = Performance.Summarize(Build(ledger, 10, (0, 10), (5, 12)), Jan1, Day(10));

        result.EndValue.Should().Be(0);
        result.Realized.Should().Be(27);
        result.Unrealized.Should().Be(0);
        result.Return.Should().BeApproximately(0.20, 1e-9);
    }

    [Fact]
    public void Portfolio_return_weighs_assets_by_value()
    {
        var up = Build([Buy(0, 1, 900)], 10, (0, 900), (10, 990));
        var flat = Build([Buy(0, 1, 100)], 10, (0, 100));

        var result = Performance.Summarize(AssetTimeline.Combine([up, flat], Day(10)), Jan1, Day(10));

        result.Return.Should().BeApproximately(0.09, 1e-9);
    }

    [Fact]
    public void Money_weighted_return_matches_a_yearly_deposit()
    {
        var timeline = Build([Buy(0, 1, 1000)], 365, (0, 1000), (365, 1100));

        Performance.MoneyWeightedReturn(timeline, Jan1, Day(365)).Should().BeApproximately(0.10, 1e-3);
        Performance.MoneyWeightedReturn(Build([], 10), Jan1, Day(10)).Should().BeNull();
    }

    [Fact]
    public void Real_return_matches_the_reference_screen() =>
        Math.Round(Performance.RealReturn(0.1020, 0.04), 4).Should().Be(0.0596);

    private static DateOnly Day(int offset) => Jan1.AddDays(offset);

    private static LedgerEntry Buy(int day, decimal quantity, decimal price, decimal costs = 0) =>
        new(Day(day), default, LedgerEntryKind.Buy, quantity, quantity * price, quantity * price + costs, costs);

    private static AssetTimeline Build(LedgerEntry[] ledger, int lastDay, params (int Day, decimal Close)[] closes) =>
        AssetTimeline.Build(ledger, new AssetPricing(new PriceSeries(closes.Select(x => (Day(x.Day), x.Close)))), Day(lastDay));
}
