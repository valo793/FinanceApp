namespace FinanceApp.Desktop.Services;

/// <summary>
/// The "Período padrão" of Configurações as months of the Visão geral (FI16, finding F7). No WinUI dependencies:
/// the unit tests compile this file.
/// </summary>
public static class DefaultPeriod
{
    /// <summary>Months to show, or null for a value this version does not know (the screen keeps its own default).</summary>
    public static int? Months(string? preference) => preference switch
    {
        "current_month" => 1,
        "last_3_months" => 3,
        "last_6_months" => 6,
        "last_12_months" => 12,
        _ => null
    };
}
