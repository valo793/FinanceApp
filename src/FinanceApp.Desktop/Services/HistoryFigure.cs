using System.Globalization;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// The "Histórico" figure of the Carteira card: the portfolio's time-weighted return from analytics/performance.
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
public static class HistoryFigure
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Months of the analytics window for a range chip (calendar months, the current one included); 0 is the whole history.</summary>
    public static int MonthsOf(string range) => range switch
    {
        "3M" => 3,
        "1Y" => 12,
        "ALL" => 0,
        _ => 1
    };

    /// <param name="value">The return as a fraction (0.0038 = 0.38%), or null when unknown.</param>
    /// <param name="unavailable">The return could not be read (for example, an API without analytics).</param>
    public static string Caption(double? value, bool unavailable) => value is { } r
        ? $"Histórico {(r >= 0 ? "+" : "−")}{Math.Abs(r * 100).ToString("N2", PtBr)}% ·"
        : unavailable ? "Histórico indisponível ·" : "Histórico em formação ·";
}
