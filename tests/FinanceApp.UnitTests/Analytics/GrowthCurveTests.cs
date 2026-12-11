using FinanceApp.Domain.Analytics;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.Analytics;

public sealed class GrowthCurveTests
{
    [Fact]
    public void Daily_rates_compound_only_on_published_days()
    {
        var friday = new DateOnly(2026, 1, 2);
        var rates = new Dictionary<DateOnly, decimal> { [friday] = 0.01m, [friday.AddDays(3)] = 0.02m };

        var curve = GrowthCurve.FromDailyRates(rates, friday.AddDays(-1), friday.AddDays(3))!;

        curve.LevelOn(friday.AddDays(2)).Should().BeApproximately(1.01, 1e-12);
        curve.LevelOn(friday.AddDays(3)).Should().BeApproximately(1.01 * 1.02, 1e-12);
        curve.EstimatedFrom.Should().BeNull();
    }

    [Fact]
    public void Days_not_published_yet_repeat_the_last_rate_and_are_flagged()
    {
        var thursday = new DateOnly(2026, 1, 1);

        var curve = GrowthCurve.FromDailyRates(new Dictionary<DateOnly, decimal> { [thursday] = 0.01m }, thursday.AddDays(-1), thursday.AddDays(3))!;

        curve.LevelOn(thursday.AddDays(3)).Should().BeApproximately(1.01 * 1.01, 1e-12, "the weekend does not accrue");
        curve.EstimatedFrom.Should().Be(thursday.AddDays(1));
    }

    [Fact]
    public void Percentage_of_the_index_multiplies_the_daily_rate()
    {
        var day = new DateOnly(2026, 1, 5);

        var curve = GrowthCurve.FromDailyRates(new Dictionary<DateOnly, decimal> { [day] = 0.0005m }, day.AddDays(-1), day, multiplier: 1.1)!;

        curve.LevelOn(day).Should().BeApproximately(1.00055, 1e-12);
    }

    [Fact]
    public void Monthly_rate_is_exact_at_the_end_of_the_month()
    {
        var rates = new Dictionary<DateOnly, decimal> { [new(2026, 1, 1)] = 0.0033m, [new(2026, 2, 1)] = 0.0050m };

        var curve = GrowthCurve.FromMonthlyRates(rates, new(2025, 12, 31), new(2026, 2, 28))!;

        curve.Growth(new(2025, 12, 31), new(2026, 1, 31)).Should().BeApproximately(0.0033, 1e-12);
        curve.Growth(new(2026, 1, 31), new(2026, 2, 28)).Should().BeApproximately(0.0050, 1e-12);
    }
}
