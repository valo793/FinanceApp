using FinanceApp.Domain.Analytics;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.Analytics;

/// <summary>Expected values come from docs/design/figma/analytics/Dashboard · Projeções.png.</summary>
public sealed class GoalProjectionTests
{
    private static readonly GoalProjection Reference = new(104_640m, 3_500m, 144, 0.04, 0.04);

    [Theory]
    [InlineData(0.02, 0.0608, 701_162, 1_122_583, 2_337, 4_109)]
    [InlineData(0.04, 0.0816, 810_104, 1_297_002, 2_700, 3_445)]
    [InlineData(0.06, 0.1024, 938_374, 1_502_366, 3_128, 2_835)]
    public void Scenarios_match_the_reference_screen(double real, double nominal, int realBalance, int nominalBalance, int income, int minimum)
    {
        var result = Reference.Run(real, 800_000m);

        result.NominalReturn.Should().BeApproximately(nominal, 1e-9);
        Math.Round(result.RealBalance).Should().Be(realBalance);
        Math.Round(result.NominalBalance).Should().Be(nominalBalance);
        Math.Round(result.RealMonthlyIncome).Should().Be(income);
        Math.Round(result.MinimumMonthlyContribution!.Value).Should().BeInRange(minimum - 1, minimum + 1);
    }

    [Fact]
    public void Trajectory_has_one_point_per_year_and_ends_at_the_balance()
    {
        var result = Reference.Run(0.04, null);

        result.RealBalancesByYear.Should().HaveCount(13);
        result.RealBalancesByYear[0].Should().Be(104_640m);
        result.RealBalancesByYear[^1].Should().Be(result.RealBalance);
        result.MinimumMonthlyContribution.Should().BeNull();
    }

    [Fact]
    public void Zero_return_only_adds_contributions()
    {
        var result = new GoalProjection(1_000m, 100m, 18, 0, 0.04).Run(0, 5_000m);

        result.RealBalancesByYear.Should().Equal(1_000m, 2_200m, 2_800m);
    }

    [Fact]
    public void Goal_already_reached_needs_no_contribution() =>
        Reference.Run(0.04, 50_000m).MinimumMonthlyContribution.Should().Be(0);
}
