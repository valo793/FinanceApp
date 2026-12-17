namespace FinanceApp.Domain.Analytics;

/// <summary>
/// The national financial calendar used by ANBIMA for the 252 business-day convention: weekends, national holidays,
/// Carnival Monday and Tuesday and Corpus Christi are not business days. Black Consciousness Day (20 November) is a
/// national holiday from 2024 (Lei 14.759/2023).
/// </summary>
public static class BusinessDays
{
    public const int PerYear = 252;

    public static bool IsBusinessDay(DateOnly day) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(day);

    public static bool IsHoliday(DateOnly day)
    {
        switch (day.Month, day.Day)
        {
            case (1, 1) or (4, 21) or (5, 1) or (9, 7) or (10, 12) or (11, 2) or (11, 15) or (12, 25):
                return true;
            case (11, 20) when day.Year >= 2024:
                return true;
        }

        var easter = Easter(day.Year);
        var offset = day.DayNumber - easter.DayNumber;
        return offset is -48 or -47 or -2 or 60; // Carnival Monday and Tuesday, Good Friday, Corpus Christi
    }

    /// <summary>Gregorian Easter Sunday (anonymous Gregorian algorithm).</summary>
    public static DateOnly Easter(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var dayOfMonth = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, dayOfMonth);
    }
}
