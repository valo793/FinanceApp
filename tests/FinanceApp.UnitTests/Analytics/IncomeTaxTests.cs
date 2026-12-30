using FinanceApp.Domain.Analytics;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.Analytics;

public sealed class IncomeTaxTests
{
    private static readonly DateOnly Day0 = new(2025, 1, 2);

    private static LedgerEntry Buy(int day, decimal units, decimal amount) =>
        new(Day0.AddDays(day), DateTimeOffset.MinValue, LedgerEntryKind.Buy, units, amount, amount);

    private static LedgerEntry Sell(int day, decimal units, decimal amount) =>
        new(Day0.AddDays(day), DateTimeOffset.MinValue, LedgerEntryKind.Sell, units, amount, amount);

    [Theory]
    [InlineData(0, .225), InlineData(180, .225), InlineData(181, .20), InlineData(360, .20)]
    [InlineData(361, .175), InlineData(720, .175), InlineData(721, .15), InlineData(5000, .15)]
    public void The_rate_falls_with_the_days_of_the_application(int days, double rate) =>
        IncomeTax.RateFor(days).Should().Be((decimal)rate);

    [Theory]
    [InlineData(0, 1.0), InlineData(1, .96), InlineData(10, .66), InlineData(29, .03), InlineData(30, 0.0), InlineData(400, 0.0)]
    public void Iof_applies_only_in_the_first_30_days(int days, double rate) =>
        IncomeTax.IofRateFor(days).Should().Be((decimal)rate);

    [Theory]
    [InlineData("cdb", true), InlineData("Tesouro", true), InlineData("stock", false), InlineData("fii", false), InlineData("lca", false)]
    [InlineData("crypto", false), InlineData("fund", false), InlineData("lci", false), InlineData("lca", false)]
    public void Only_taxed_fixed_income_is_estimated(string type, bool taxed) =>
        IncomeTax.IsTaxedFixedIncome(type).Should().Be(taxed);

    [Fact]
    public void A_single_application_pays_its_bracket_on_the_gain()
    {
        var estimate = IncomeTax.Estimate([Buy(0, 1, 1_000m)], 1_100m, Day0.AddDays(400));

        estimate.IncomeTax.Should().Be(17.5m);
        estimate.Iof.Should().Be(0);
        estimate.Net.Should().Be(1_082.5m);
        estimate.NextRateCut.Should().Be(Day0.AddDays(721));
        estimate.NextRate.Should().Be(.15m);
    }

    [Fact]
    public void Iof_comes_first_and_income_tax_takes_the_rest_of_the_gain()
    {
        var estimate = IncomeTax.Estimate([Buy(0, 1, 1_000m)], 1_010m, Day0.AddDays(10));

        estimate.Iof.Should().Be(6.6m);
        estimate.IncomeTax.Should().Be(3.4m * .225m);
    }

    [Fact]
    public void A_sale_takes_the_oldest_units_and_each_lot_keeps_its_own_bracket()
    {
        // 10 units for 1000 on day 0, 10 for 1500 on day 200, 5 sold on day 300: 5 old and 10 new units are left.
        var ledger = new[] { Buy(0, 10, 1_000m), Buy(200, 10, 1_500m), Sell(300, 5, 600m) };

        IncomeTax.OpenLots(ledger).Should().Equal(new TaxLot(Day0, 5, 500m), new TaxLot(Day0.AddDays(200), 10, 1_500m));

        var estimate = IncomeTax.Estimate(ledger, 15 * 160m, Day0.AddDays(400));
        estimate.IncomeTax.Should().Be(300m * .175m + 100m * .20m);
        estimate.NextRateCut.Should().Be(Day0.AddDays(561), "the newer lot reaches 361 days on day 561, the older 721 on day 721");
    }

    [Fact]
    public void A_lot_at_a_loss_pays_nothing_and_does_not_offset_the_others()
    {
        var ledger = new[] { Buy(0, 10, 1_000m), Buy(400, 10, 2_000m) };

        var estimate = IncomeTax.Estimate(ledger, 20 * 150m, Day0.AddDays(800));

        estimate.IncomeTax.Should().Be(500m * .15m, "only the older lot has a gain");
    }

    [Fact]
    public void An_indexed_value_is_shared_by_the_growth_of_each_application()
    {
        var asOf = Day0.AddDays(730);
        var curve = GrowthCurve.FromYearlyRate(.10, Day0, asOf);
        var ledger = new[] { Buy(0, 1, 1_000m), Buy(365, 1, 1_000m) };
        decimal older = 1_000m * (decimal)curve.Growth(Day0, asOf), newer = 1_000m * (decimal)curve.Growth(Day0.AddDays(365), asOf);

        var estimate = IncomeTax.Estimate(ledger, 2_000m + older + newer, asOf, curve);

        estimate.IncomeTax.Should().BeApproximately(older * .15m + newer * .175m, 0.0001m, "730 days pay 15% and 365 days 17.5%");
    }

    [Fact]
    public void Nothing_held_pays_nothing()
    {
        var estimate = IncomeTax.Estimate([Buy(0, 10, 1_000m), Sell(10, 10, 1_050m)], 0m, Day0.AddDays(20));

        estimate.Should().Be(new TaxEstimate(0, 0, 0, null, null));
    }
}
