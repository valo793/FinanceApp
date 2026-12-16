using FinanceApp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>Dates of a recurrence (FI00 finding FIN-19, and "daily" that ran monthly).</summary>
public sealed class RecurringScheduleTests
{
    [Fact]
    public void A_monthly_series_on_the_31st_falls_on_the_last_day_of_shorter_months_and_comes_back()
    {
        Dates(Series("monthly", new DateOnly(2028, 1, 31)), 5).Should().Equal(
            new DateOnly(2028, 1, 31), new DateOnly(2028, 2, 29), new DateOnly(2028, 3, 31), new DateOnly(2028, 4, 30), new DateOnly(2028, 5, 31));
    }

    [Fact]
    public void A_yearly_series_on_29_february_uses_the_28th_in_other_years()
    {
        Dates(Series("yearly", new DateOnly(2028, 2, 29)), 3).Should().Equal(
            new DateOnly(2028, 2, 29), new DateOnly(2029, 2, 28), new DateOnly(2030, 2, 28));
    }

    [Theory]
    [InlineData("daily", 1, 2)]
    [InlineData("daily", 3, 4)]
    [InlineData("weekly", 1, 8)]
    [InlineData("biweekly", 2, 29)]
    public void Day_based_series_move_by_their_step(string frequency, int interval, int secondDay)
    {
        Dates(Series(frequency, new DateOnly(2027, 1, 1), interval), 2)[1].Should().Be(new DateOnly(2027, 1, secondDay));
    }

    [Fact]
    public void Every_three_months_counts_from_the_start()
    {
        Dates(Series("monthly", new DateOnly(2027, 1, 31), 3), 3).Should().Equal(
            new DateOnly(2027, 1, 31), new DateOnly(2027, 4, 30), new DateOnly(2027, 7, 31));
    }

    [Fact]
    public void A_series_moved_off_its_day_by_an_older_version_goes_back_within_the_same_month()
    {
        var series = Series("monthly", new DateOnly(2027, 1, 31));
        series.Advance();
        series.Advance();
        typeof(RecurringTransaction).GetProperty(nameof(RecurringTransaction.NextRunDate))!.SetValue(series, new DateOnly(2027, 3, 28));
        typeof(RecurringTransaction).GetProperty(nameof(RecurringTransaction.DayOfMonth))!.SetValue(series, null);

        series.AlignToSchedule();

        series.NextRunDate.Should().Be(new DateOnly(2027, 3, 31));
    }

    [Fact]
    public void Editing_the_amount_keeps_the_next_date_and_changing_the_schedule_moves_it()
    {
        var series = Series("monthly", new DateOnly(2027, 1, 10));
        series.Advance(); // 10/02 is next

        series.Update(series.AccountId, "expense", "Luz", "monthly", 1, new DateOnly(2027, 1, 10), null, 150m, "BRL", null, null, false);
        series.NextRunDate.Should().Be(new DateOnly(2027, 2, 10));

        series.Update(series.AccountId, "expense", "Luz", "monthly", 1, new DateOnly(2027, 1, 20), null, 150m, "BRL", null, null, false);
        series.NextRunDate.Should().Be(new DateOnly(2027, 2, 20));
    }

    [Fact]
    public void Nothing_runs_after_the_end_date_but_missed_dates_before_it_still_do()
    {
        var series = new RecurringTransaction(Guid.NewGuid(), Guid.NewGuid(), "expense", "x", "monthly",
            new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 5), 10m, "BRL", endDate: new DateOnly(2027, 2, 5));

        series.ShouldRunOn(new DateOnly(2027, 6, 1)).Should().BeTrue("01/2027 was missed");
        series.Advance();
        series.Advance();
        series.ShouldRunOn(new DateOnly(2027, 6, 1)).Should().BeFalse();
    }

    [Theory]
    [InlineData("daily", 1)]
    [InlineData("daily", 3)]
    [InlineData("weekly", 2)]
    [InlineData("biweekly", 1)]
    [InlineData("monthly", 1)]
    [InlineData("monthly", 3)]
    [InlineData("yearly", 1)]
    public void The_desktop_preview_shows_the_dates_the_server_will_create(string frequency, int interval)
    {
        foreach (var start in new[] { new DateOnly(2027, 1, 31), new DateOnly(2028, 2, 29), new DateOnly(2027, 3, 15) })
        {
            var server = Dates(Series(frequency, start, interval), 40);
            var dto = new FinanceApp.Contracts.Recurring.RecurringDto
            {
                Frequency = frequency, IntervalValue = interval, StartDate = start, NextRunDate = start
            };
            FinanceApp.Desktop.Services.RecurrenceDates.Upcoming(dto, server[^1]).Should().Equal(server);
        }
    }

    private static RecurringTransaction Series(string frequency, DateOnly start, int interval = 1) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "expense", "x", frequency, start, start, 10m, "BRL", intervalValue: interval);

    private static List<DateOnly> Dates(RecurringTransaction series, int count)
    {
        var dates = new List<DateOnly>();
        for (var i = 0; i < count; i++)
        {
            dates.Add(series.NextRunDate);
            series.Advance();
        }
        return dates;
    }
}
