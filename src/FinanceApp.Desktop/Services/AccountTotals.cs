using System.Globalization;
using FinanceApp.Contracts.Accounts;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// The consolidated balance of the wallet in Movimentos (FI16, SIM-17): reais are added up, and each other currency is kept
/// apart, never added to reais as if it were the same money. No WinUI dependencies: the unit tests compile this file.
/// </summary>
public static class AccountTotals
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    public sealed record Total(string CurrencyCode, decimal Amount);

    /// <summary>Active accounts counted in the net worth: reais first, then every other currency by its code.</summary>
    public static (decimal Reais, IReadOnlyList<Total> Others) Of(IEnumerable<AccountDto> accounts)
    {
        var counted = accounts.Where(a => a.IsActive && a.IncludeInNetWorth).ToList();
        var reais = counted.Where(a => IsReais(a.CurrencyCode)).Sum(a => a.CurrentBalanceCached);
        var others = counted.Where(a => !IsReais(a.CurrencyCode))
            .GroupBy(a => a.CurrencyCode.Trim().ToUpperInvariant())
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Total(g.Key, g.Sum(a => a.CurrentBalanceCached)))
            .ToList();
        return (reais, others);
    }

    /// <summary>"+ USD 1.234,56 · + EUR 10,00 sem conversão", or empty when every counted account is in reais.</summary>
    public static string OthersText(IReadOnlyList<Total> others, bool hide)
    {
        if (others.Count == 0) return string.Empty;
        var parts = others.Select(t => hide ? $"+ {t.CurrencyCode} —" : $"{(t.Amount < 0 ? "– " : "+ ")}{t.CurrencyCode} {Math.Abs(t.Amount).ToString("N2", PtBr)}");
        return string.Join("  ·  ", parts) + " sem conversão";
    }

    /// <summary>A balance in its own currency: "R$ 1.250,00" for reais, "USD 1.250,00" for any other.</summary>
    public static string Balance(decimal amount, string? currencyCode, bool hide)
    {
        var code = IsReais(currencyCode) ? "R$" : currencyCode!.Trim().ToUpperInvariant();
        if (hide) return $"{code} —";
        return IsReais(currencyCode) ? amount.ToString("C2", PtBr) : $"{(amount < 0 ? "-" : "")}{code} {Math.Abs(amount).ToString("N2", PtBr)}";
    }

    private static bool IsReais(string? code) => string.IsNullOrWhiteSpace(code) || code.Trim().Equals("BRL", StringComparison.OrdinalIgnoreCase);
}
