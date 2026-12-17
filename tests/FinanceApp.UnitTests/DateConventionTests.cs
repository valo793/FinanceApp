using FinanceApp.Domain.Analytics;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>Business days, the 252 convention and gaps in the IPCA (FI00 finding FIN-15, decision D-05; TG-16).</summary>
public sealed class DateConventionTests
{
    [Theory]
    [InlineData(2024, 3, 31)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 5)]
    [InlineData(2027, 3, 28)]
    public void Easter_is_computed_for_any_year(int year, int month, int day) =>
        BusinessDays.Easter(year).Should().Be(new DateOnly(year, month, day));

    [Fact]
    public void The_2026_calendar_has_the_holidays_published_by_anbima()
    {
        var holidays = Year(2026).Where(BusinessDays.IsHoliday).ToList();
        holidays.Should().Contain([
            new(2026, 1, 1), new(2026, 2, 16), new(2026, 2, 17), new(2026, 4, 3), new(2026, 4, 21), new(2026, 5, 1),
            new(2026, 6, 4), new(2026, 9, 7), new(2026, 10, 12), new(2026, 11, 2), new(2026, 11, 15), new(2026, 11, 20), new(2026, 12, 25)]);
        holidays.Should().HaveCount(13);
        Year(2026).Count(BusinessDays.IsBusinessDay).Should().Be(249);
        BusinessDays.IsHoliday(new(2023, 11, 20)).Should().BeFalse("it became a national holiday in 2024");
    }

    [Fact]
    public void A_fixed_rate_accrues_only_on_business_days_at_one_252nd_of_the_year()
    {
        var curve = GrowthCurve.FromYearlyRateOnBusinessDays(0.12, new(2026, 2, 13), new(2026, 2, 19));

        // Friday 13 to Thursday 19: Carnival Monday and Tuesday and the weekend earn nothing; Wednesday and Thursday do.
        curve.Growth(new(2026, 2, 13), new(2026, 2, 17)).Should().Be(0);
        curve.Growth(new(2026, 2, 13), new(2026, 2, 19)).Should().BeApproximately(Math.Pow(1.12, 2.0 / 252) - 1, 1e-12);
    }

    [Fact]
    public void A_full_year_of_252_business_days_earns_exactly_the_yearly_rate()
    {
        // Count from 2024: 252 business days from 2 Jan 2024 inclusive end on a known date.
        var start = new DateOnly(2024, 1, 1);
        var end = start;
        for (var counted = 0; counted < 252;)
        {
            end = end.AddDays(1);
            if (BusinessDays.IsBusinessDay(end)) counted++;
        }
        GrowthCurve.FromYearlyRateOnBusinessDays(0.1, start, end).Growth(start, end).Should().BeApproximately(0.1, 1e-12);
    }

    [Fact]
    public void A_missing_ipca_month_in_the_middle_repeats_the_previous_month_and_is_reported()
    {
        var rates = new Dictionary<DateOnly, decimal> { [new(2026, 8, 1)] = 0.01m, [new(2026, 10, 1)] = 0.02m };
        var curve = GrowthCurve.FromMonthlyRates(rates, new(2026, 7, 31), new(2026, 10, 31))!;

        curve.MissingMonths.Should().Equal(new DateOnly(2026, 9, 1));
        curve.Growth(new(2026, 8, 31), new(2026, 9, 30)).Should().BeApproximately(0.01, 1e-12, "September is not 0%");
        curve.EstimatedFrom.Should().BeNull();
    }

    [Fact]
    public void Months_before_the_series_and_after_the_last_publication_are_not_gaps()
    {
        var rates = new Dictionary<DateOnly, decimal> { [new(2026, 8, 1)] = 0.01m };
        var curve = GrowthCurve.FromMonthlyRates(rates, new(2026, 6, 30), new(2026, 9, 30))!;

        curve.MissingMonths.Should().BeEmpty();
        curve.EstimatedFrom.Should().Be(new DateOnly(2026, 9, 1));
    }

    [Fact]
    public void Server_code_reads_the_day_only_through_the_clock()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "FinanceApp.sln")))
            root = root.Parent;
        root.Should().NotBeNull();

        var offenders = new[] { "FinanceApp.Api", "FinanceApp.Application", "FinanceApp.Domain", "FinanceApp.Infrastructure", "FinanceApp.Worker" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root!.FullName, "src", project), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(file => File.ReadAllText(file) is var code && (code.Contains("DateTime.Today") || code.Contains("DateTime.Now")))
            .Select(file => Path.GetRelativePath(root!.FullName, file));
        offenders.Should().BeEmpty("the server's own time zone is not the person's (FIN-22); use IClock.Today or IClock.DateOf");
    }

    private static IEnumerable<DateOnly> Year(int year)
    {
        for (var day = new DateOnly(year, 1, 1); day.Year == year; day = day.AddDays(1))
            yield return day;
    }
}
