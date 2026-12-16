using FinanceApp.Contracts.Recurring;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// The dates a recurrence will run on, by the server's rule: every date counts from the start, and a monthly or
/// yearly series keeps the start's day, or the last day of a shorter month (31/01, 28/02, 31/03...).
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
public static class RecurrenceDates
{
    /// <summary>Dates from the template's next run up to <paramref name="until"/> (and its end date), at most <paramref name="max"/>.</summary>
    public static IEnumerable<DateOnly> Upcoming(RecurringDto template, DateOnly until, int max = 400)
    {
        var date = FirstOnOrAfter(template, template.NextRunDate);
        for (var i = 0; i < max && date <= until && (template.EndDate is null || date <= template.EndDate); i++)
        {
            yield return date;
            date = FirstOnOrAfter(template, date.AddDays(1));
        }
    }

    public static DateOnly FirstOnOrAfter(RecurringDto template, DateOnly date)
    {
        var start = template.StartDate;
        var interval = Math.Max(1, template.IntervalValue);
        if (date <= start)
            return start;

        var stepDays = template.Frequency switch { "daily" => 1, "weekly" => 7, "biweekly" => 14, _ => 0 } * interval;
        if (stepDays > 0)
            return start.AddDays((date.DayNumber - start.DayNumber + stepDays - 1) / stepDays * stepDays);

        var stepMonths = (template.Frequency == "yearly" ? 12 : 1) * interval;
        var k = Math.Max(0, ((date.Year - start.Year) * 12 + date.Month - start.Month) / stepMonths);
        while (OnMonth(start, k * stepMonths) < date)
            k++;
        return OnMonth(start, k * stepMonths);
    }

    private static DateOnly OnMonth(DateOnly start, int monthsAfterStart)
    {
        var first = new DateOnly(start.Year, start.Month, 1).AddMonths(monthsAfterStart);
        return first.AddDays(Math.Min(start.Day, DateTime.DaysInMonth(first.Year, first.Month)) - 1);
    }
}
