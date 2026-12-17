using FinanceApp.Desktop.Controls.Charts;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class AnalyticsPresentationTests
{
    [Theory]
    [InlineData(new[] { 73_500.0, 104_640 }, false, 70_000, 110_000, 10_000)]
    [InlineData(new[] { 250.0, 1_750 }, true, 0, 2_000, 500)]
    [InlineData(new[] { -0.026, 0.0261 }, true, -0.04, 0.04, 0.02)]
    [InlineData(new[] { -300.0, -50 }, true, -300, 0, 100)]
    public void Axis_uses_round_steps_around_the_values(double[] values, bool includeZero, double min, double max, double step)
    {
        var scale = ChartScale.For(values, includeZero);

        scale.Min.Should().BeApproximately(min, 1e-9);
        scale.Max.Should().BeApproximately(max, 1e-9);
        scale.Step.Should().BeApproximately(step, 1e-9);
    }

    [Theory]
    [InlineData(new double[0], true)]
    [InlineData(new double[0], false)]
    [InlineData(new[] { 0.0, 0 }, true)]
    [InlineData(new[] { 5.0, 5 }, false)]
    [InlineData(new[] { -5.0, -5 }, true)]
    [InlineData(new[] { -5.0 }, false)]
    [InlineData(new[] { double.NaN, 3 }, true)]
    public void Axis_is_usable_for_any_series(double[] values, bool includeZero)
    {
        var scale = ChartScale.For(values, includeZero);

        scale.Max.Should().BeGreaterThan(scale.Min);
        scale.Ticks.Should().HaveCountGreaterThan(1).And.HaveCountLessThan(10);
        foreach (var value in values.Where(double.IsFinite))
            scale.PositionOf(value).Should().BeInRange(0, 1);
    }

    [Fact]
    public void Money_shows_the_sign_and_hides_the_amount_on_request()
    {
        AnalyticsText.Money(104_640.49m).Should().Be(NoBreak("R$ 104.640"));
        AnalyticsText.Money(-0.4m).Should().Be(NoBreak("R$ 0"));
        AnalyticsText.SignedMoney(640m).Should().Be(NoBreak("+ R$ 640"));
        AnalyticsText.SignedMoney(-180m).Should().Be(NoBreak("− R$ 180"));
        AnalyticsText.SignedMoney(0m).Should().Be(NoBreak("R$ 0"));
        AnalyticsText.SignedMoney(640m, hide: true).Should().NotContain("640");
        AnalyticsText.AxisMoney(90_000, hide: true).Should().NotContain("90");
    }

    [Fact]
    public void Rates_are_fractions_and_a_missing_rate_is_a_dash()
    {
        AnalyticsText.SignedPercent(0.102).Should().Be("+10,20%");
        AnalyticsText.SignedPercent(-0.0225).Should().Be("−2,25%");
        AnalyticsText.SignedPercent(-0.00001).Should().Be("+0,00%");
        AnalyticsText.Points(0.006).Should().Be(NoBreak("+0,60 p.p."));
        AnalyticsText.Points(null).Should().Be(NoBreak("—"));
        AnalyticsText.Percent(null).Should().Be("—");
    }

    [Fact]
    public void Axis_and_month_labels_are_short()
    {
        AnalyticsText.AxisMoney(110_000).Should().Be("110 mil");
        AnalyticsText.AxisMoney(2_500).Should().Be("2,5 mil");
        AnalyticsText.AxisMoney(1_000_000).Should().Be("1 mi");
        AnalyticsText.AxisMoney(500).Should().Be("500");
        AnalyticsText.AxisPercent(-0.015).Should().Be("−1,5%");
        AnalyticsText.Month(new DateOnly(2026, 12, 1)).Should().Be("Dez");
        AnalyticsText.Month(new DateOnly(2026, 2, 1), year: true).Should().Be("Fev 26");
    }

    [Fact]
    public void The_window_names_the_real_start_of_a_short_history()
    {
        DateOnly[] twoMonths = [new(2026, 11, 14), new(2026, 12, 1)];
        AnalyticsText.Window(12, twoMonths).Should().Be("desde nov 26");
        AnalyticsText.Window(2, twoMonths).Should().Be("em 2 meses");
        AnalyticsText.Window(12, []).Should().Be("em 12 meses");
        AnalyticsText.Window(1, twoMonths).Should().Be("no mês");
        AnalyticsText.Window(0, twoMonths).Should().Be("desde o início");
    }

    /// <summary>A line never breaks between the sign, the symbol and the figure.</summary>
    private static string NoBreak(string text) => text.Replace(' ', '\u00A0');
}
