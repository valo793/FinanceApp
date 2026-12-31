using System;
using System.Collections.Generic;
using System.Linq;
using FinanceApp.Contracts.Transactions;

namespace FinanceApp.Desktop.Services;

/// <summary>What an entry is called and how it moves the accounts, for the Extrato. Pure: no figure is changed.</summary>
public static class EntryFigures
{
    private static readonly string[] Investment = ["aplicação", "aplicacao", "resgate", "compra de bdr", "venda de bdr", "compra de etf", "venda de etf"];

    /// <summary>
    /// Name of an adjustment. The import records as adjustments what moves a balance without being income or
    /// expense: invoice payments (both sides), money put into investments, and refunds.
    /// </summary>
    public static string AdjustmentLabel(string? description)
    {
        var text = (description ?? "").Trim().ToLowerInvariant();
        if (text.StartsWith("pagamento")) return "Pagamento de fatura";
        if (Investment.Any(text.StartsWith)) return "Investimento";
        return text.StartsWith("estorno") ? "Estorno" : "Ajuste";
    }

    /// <summary>How much the entry changes the sum of the accounts, by the server's rule; planned entries change nothing.</summary>
    public static decimal BalanceEffect(TransactionDto entry, Guid? account = null) => IsConfirmed(entry) ? SignedAmount(entry, account) : 0m;

    private static bool IsConfirmed(TransactionDto entry) => string.Equals(entry.Status, "confirmed", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the entry belongs to an account: made in it, or a transfer that arrives in it.</summary>
    public static bool Touches(TransactionDto entry, Guid account) => entry.AccountId == account || entry.DestinationAccountId == account;

    /// <summary>
    /// The amount with its direction, whatever the status. Seen from one account, a transfer leaves or enters it; seen
    /// from all of them, it moves nothing.
    /// </summary>
    public static decimal SignedAmount(TransactionDto entry, Guid? account = null)
    {
        var amount = entry.AmountActual ?? entry.AmountExpected ?? 0m;
        return entry.TransactionType?.ToLowerInvariant() switch
        {
            "income" or "investment_sell" or "investment_yield" or "adjustment" => amount,
            "expense" or "investment_buy" => -amount,
            "transfer" when account is { } id && entry.AccountId != entry.DestinationAccountId =>
                entry.AccountId == id ? -amount : entry.DestinationAccountId == id ? amount : 0m,
            _ => 0m // a transfer leaves one account and enters another
        };
    }

    /// <summary>Change of the accounts in a period, or null when it is only income minus expenses, already on screen.</summary>
    public static decimal? BalanceChange(IEnumerable<TransactionDto> entries, DateOnly from, DateOnly to, Guid? account = null)
    {
        var period = entries.Where(e => e.CompetenceDate >= from && e.CompetenceDate <= to).ToList();
        var other = period.Any(e => e.TransactionType?.ToLowerInvariant() is not ("income" or "expense") && BalanceEffect(e, account) != 0m);
        return other ? period.Sum(e => BalanceEffect(e, account)) : null;
    }

    /// <summary>What came in and went out in a stretch of time.</summary>
    public sealed record Flow(DateOnly From, DateOnly To, decimal Income, decimal Expenses);

    /// <summary>Confirmed income and expenses per day, or per month, with the empty stretches kept as zero.</summary>
    public static IReadOnlyList<Flow> FlowOf(IEnumerable<TransactionDto> entries, DateOnly from, DateOnly to, bool monthly)
    {
        DateOnly Start(DateOnly day) => monthly ? new DateOnly(day.Year, day.Month, 1) : day;
        DateOnly Next(DateOnly start) => monthly ? start.AddMonths(1) : start.AddDays(1);
        var byStart = entries.Where(e => IsConfirmed(e) && e.CompetenceDate >= from && e.CompetenceDate <= to)
            .ToLookup(e => Start(e.CompetenceDate));
        var flows = new List<Flow>();
        for (var start = Start(from); start <= to; start = Next(start))
            flows.Add(new Flow(start, Next(start).AddDays(-1), Of(start, "income"), Of(start, "expense")));
        return flows;

        decimal Of(DateOnly start, string type) => byStart[start]
            .Where(e => string.Equals(e.TransactionType, type, StringComparison.OrdinalIgnoreCase)).Sum(e => e.AmountActual ?? e.AmountExpected ?? 0m);
    }
}
