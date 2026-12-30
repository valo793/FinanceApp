using System.Globalization;

namespace FinanceApp.Desktop.Controls.Charts;

/// <summary>pt-BR text of the analytics screens. Rates arrive as fractions: 0.0062 reads 0,62%.</summary>
public static class AnalyticsText
{
    public const string Missing = "—";
    public const string HiddenMoney = "R$\u00A0•••••";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Money(decimal value, bool hide = false) =>
        hide ? HiddenMoney : (Math.Round(value) < 0 ? "−\u00A0" : "") + "R$\u00A0" + Math.Abs(value).ToString("N0", PtBr);

    public static string Price(decimal value, string currency = "BRL")
    {
        var symbol = currency switch { "BRL" => "R$", "USD" => "US$", _ => currency };
        return $"{symbol}\u00A0{value.ToString(Math.Abs(value) < 1 ? "N4" : "N2", PtBr)}";
    }

    public static string Quantity(decimal value) => value.ToString("#,##0.########", PtBr);

    public static string SignedMoney(decimal value, bool hide = false) =>
        hide ? HiddenMoney : Math.Round(value) switch
        {
            > 0 => "+\u00A0" + Money(value),
            _ => Money(value)
        };

    public static string Percent(double? value, int digits = 2) =>
        value is { } x ? Math.Abs(x * 100).ToString("N" + digits, PtBr) is var text && x < 0 && text.Any(c => c is >= '1' and <= '9') ? $"−{text}%" : $"{text}%" : Missing;

    public static string SignedPercent(double? value, int digits = 2) =>
        value is null ? Missing : Percent(value, digits) is var text && text.StartsWith('−') ? text : "+" + text;

    /// <summary>Difference between two rates, in percentage points.</summary>
    public static string Points(double? value) =>
        value is null ? Missing : SignedPercent(value).Replace("%", "\u00A0p.p.");

    public static string AxisMoney(double value, bool hide = false) => hide ? "•••" : Math.Abs(value) switch
    {
        >= 1_000_000 => $"{Number(value / 1_000_000)} mi",
        >= 1_000 => $"{Number(value / 1_000)} mil",
        _ => Number(value)
    };

    public static string AxisPercent(double value) => $"{Number(value * 100)}%";

    /// <summary>For wrapped sentences: without the joiner, WinUI may break a line between "R" and "$".</summary>
    public static string Prose(string text) => text.Replace("R$", "R\u2060$");

    public static string Number(double value) =>
        (value < -1e-9 ? "−" : "") + Math.Abs(value).ToString("#,##0.##", PtBr);

    /// <summary>"Dez", or "Dez 25" when the year matters.</summary>
    public static string Month(DateOnly date, bool year = false)
    {
        var name = Capitalize(PtBr.DateTimeFormat.GetAbbreviatedMonthName(date.Month).TrimEnd('.'));
        return year ? $"{name} {date.Year % 100:00}" : name;
    }

    public static string MonthName(DateOnly date) => PtBr.DateTimeFormat.GetMonthName(date.Month);

    /// <summary>"em 12 meses", "no mês" or "desde o início"; "desde nov 26" when the history is shorter than the window.</summary>
    public static string Window(int months, IEnumerable<DateOnly> shown)
    {
        if (months is 0 or 1) return months == 0 ? "desde o início" : "no mês";
        var dates = shown.ToList();
        return dates.Count > 0 && dates.Count < months ? $"desde {Month(dates[0], year: true).ToLower(PtBr)}" : $"em {months} meses";
    }

    public static string MonthYear(DateOnly date) => $"{Month(date).ToUpper(PtBr)} {date.Year}";

    public static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], PtBr) + text[1..];

    public static string AssetType(string type) => type.ToLowerInvariant() switch
    {
        "stock" => "Ações",
        "fii" => "FIIs",
        "cdb" => "CDB",
        "lca" or "lci" => "LCI / LCA",
        "tesouro" => "Tesouro Direto",
        "crypto" => "Cripto",
        "fund" => "Fundos",
        _ => type
    };
}
