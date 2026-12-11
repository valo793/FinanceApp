using FinanceApp.Domain.Analytics;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.Analytics;

public sealed class PriceIndicatorsTests
{
    private static readonly DateOnly Start = new(2025, 1, 1);

    [Fact]
    public void Short_history_is_not_evaluated() =>
        Calculate(Enumerable.Repeat(10m, 199)).Should().BeNull();

    [Fact]
    public void Steady_rise_is_an_up_trend_above_its_range()
    {
        var result = Calculate(Enumerable.Range(0, 250).Select(x => 100m + x))!;

        result.Trend.Should().Be(PriceTrend.Up);
        result.DistanceFromHigh.Should().Be(0);
        result.MaxDrawdown.Should().Be(0);
        result.Average50.Should().Be(349 - 24.5m);
        result.Alerts.Should().ContainSingle().Which.Should().Be(new PriceAlert(PriceAlertKind.AboveRange, 349, 344));
    }

    [Fact]
    public void Drawdown_is_the_worst_fall_from_a_peak()
    {
        var closes = Enumerable.Repeat(100m, 150).Concat(Enumerable.Repeat(80m, 50)).Concat(Enumerable.Repeat(90m, 50));

        var result = Calculate(closes)!;

        result.MaxDrawdown.Should().BeApproximately(-0.20, 1e-9);
        result.DistanceFromHigh.Should().BeApproximately(-0.10, 1e-9);
    }

    [Fact]
    public void Volatility_is_yearly()
    {
        var closes = Enumerable.Range(0, 366).Select(x => x % 2 == 0 ? 100m : 101m);

        // Alternating daily moves of ln(1.01), one session per calendar day.
        Calculate(closes)!.YearlyVolatility.Should().BeApproximately(Math.Log(1.01) * Math.Sqrt(365.25), 1e-3);
    }

    [Fact]
    public void Average_crossing_is_reported()
    {
        var closes = Enumerable.Repeat(100m, 200).Concat(Enumerable.Repeat(99m, 50)).Concat(Enumerable.Repeat(130m, 4));

        Calculate(closes)!.Alerts.Select(x => x.Kind).Should().Contain(PriceAlertKind.AveragesCrossedUp);
    }

    private static PriceIndicators? Calculate(IEnumerable<decimal> closes) =>
        PriceIndicators.Calculate(new PriceSeries(closes.Select((x, i) => (Start.AddDays(i), x))), Start);
}
