namespace FinanceApp.Domain.Services;

/// <summary>
/// Tesouro Direto bonds as quote symbols: the kind and the year of maturity, such as "TD-SELIC-2029". Since 2014 no
/// two bonds of one kind mature in the same year. Renda+ and Educa+ are named after the year the payments begin, but
/// here, as in the official file, the year is the one of the last payment.
/// </summary>
public static class TreasuryBonds
{
    public const string Prefix = "TD-";
    public const int FirstUnambiguousYear = 2014;

    private static readonly Dictionary<string, string> CodeByKind = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tesouro Selic"] = "SELIC",
        ["Tesouro Prefixado"] = "PRE",
        ["Tesouro Prefixado com Juros Semestrais"] = "PREJ",
        ["Tesouro IPCA+"] = "IPCA",
        ["Tesouro IPCA+ com Juros Semestrais"] = "IPCAJ",
        ["Tesouro IGPM+ com Juros Semestrais"] = "IGPMJ",
        ["Tesouro Renda+ Aposentadoria Extra"] = "RENDA",
        ["Tesouro Educa+"] = "EDUCA"
    };

    public static bool IsBond(string symbol) => symbol.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Null for a kind this version does not know and for the old bonds whose year is ambiguous.</summary>
    public static string? SymbolOf(string kind, DateOnly maturity) =>
        maturity.Year >= FirstUnambiguousYear && CodeByKind.TryGetValue(kind.Trim(), out var code) ? $"{Prefix}{code}-{maturity.Year}" : null;

    public static string NameOf(string symbol)
    {
        var parts = symbol.Split('-');
        var kind = parts.Length == 3 ? CodeByKind.FirstOrDefault(x => x.Value == parts[1].ToUpperInvariant()).Key : null;
        return kind is null ? symbol : $"{kind} (vencimento {parts[2]})";
    }
}
