using System.Text.RegularExpressions;

namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>
/// The publisher's own check of CONVENTIONS.md 5 before sealing (the widget checks again after opening): nothing
/// that fails here is published. Pure code.
/// </summary>
public static partial class SnapshotRules
{
    public const int MaxAccounts = 50, MaxTransactions = 5000, MaxPositions = 200;
    private static readonly string[] AccountTypes = ["checking", "savings", "credit_card", "cash", "investment", "other"];
    private static readonly string[] PositionClasses = ["fixed_income", "stock", "fund", "crypto", "other"];

    public static List<string> Errors(MobileSnapshot s)
    {
        var errors = new List<string>();
        if (s is not { SchemaVersion: 1, Currency: "BRL", MinorUnitExponent: 2, Basis: "cash_v1", Revision: >= 1 })
            errors.Add("header");
        if (s.Accounts.Count > MaxAccounts || s.Transactions.Count > MaxTransactions || s.Positions.Count > MaxPositions)
            errors.Add("snapshot too large");
        var asOf = BatchRules.Date(LocalDate(DateTimeOffset.Parse(s.DataAsOf)));
        if (DateTimeOffset.Parse(s.GeneratedAt) < DateTimeOffset.Parse(s.DataAsOf))
            errors.Add("generated_at before data_as_of");
        if (string.CompareOrdinal(s.Period.Start, s.Period.End) > 0)
            errors.Add("period start after end");

        var accounts = new Dictionary<string, SnapshotAccount>();
        foreach (var a in s.Accounts)
        {
            if (!AccountId().IsMatch(a.Id) || !AccountTypes.Contains(a.Type) || !accounts.TryAdd(a.Id, a))
                errors.Add($"{a.Id}: account");
        }

        var ids = new HashSet<string>();
        var transfers = new Dictionary<string, long>();
        foreach (var t in s.Transactions)
        {
            if (!TransactionId().IsMatch(t.Id) || !ids.Add(t.Id))
                errors.Add($"{t.Id}: id");
            if (!accounts.TryGetValue(t.AccountId, out var account))
            {
                errors.Add($"{t.Id}: unknown account");
                continue;
            }
            if (t.AmountMinor == 0 || !BatchRules.Kinds.Contains(t.Kind))
                errors.Add($"{t.Id}: amount or kind");
            if (string.CompareOrdinal(t.Date, account.OpeningDate) < 0)
                errors.Add($"{t.Id}: before opening_date");
            if (string.CompareOrdinal(t.Date, asOf) > 0)
                errors.Add($"{t.Id}: after data_as_of");
            var sign = t.Kind switch
            {
                "income" or "refund" or "investment_withdrawal" or "investment_income" => 1,
                "expense" or "investment_contribution" => -1,
                "card_payment" => account.Type == "credit_card" ? 1 : -1,
                _ => 0,
            };
            if (sign != 0 && Math.Sign(t.AmountMinor) != sign)
                errors.Add($"{t.Id}: sign of {t.Kind}");
            if (t.TransferId is not null)
            {
                if (t.Kind is not ("transfer_internal" or "card_payment") || !TransferId().IsMatch(t.TransferId))
                    errors.Add($"{t.Id}: transfer_id on {t.Kind}");
                transfers[t.TransferId] = transfers.GetValueOrDefault(t.TransferId) + t.AmountMinor;
            }
        }
        errors.AddRange(transfers.Where(x => x.Value != 0).Select(x => $"{x.Key}: legs sum {x.Value}"));

        foreach (var p in s.Positions)
            if (!PositionId().IsMatch(p.Id) || !PositionClasses.Contains(p.Class) || string.CompareOrdinal(p.AsOf, asOf) > 0)
                errors.Add($"{p.Id}: position");
        if (s.PositionsComplete && s.Positions.Any(x => x.Stale))
            errors.Add("positions_complete with a stale position");

        var sources = new Dictionary<string, SnapshotSource>();
        foreach (var source in s.Coverage.Sources)
        {
            if (!accounts.ContainsKey(source.AccountId) || !sources.TryAdd(source.AccountId, source))
                errors.Add($"coverage source {source.AccountId}: unknown or repeated account");
            if (string.CompareOrdinal(source.CoveredThrough, asOf) > 0)
                errors.Add($"coverage source {source.AccountId}: source ahead of data_as_of");
        }
        if (s.Coverage.Complete && !CoverageIsComplete(s, sources, asOf))
            errors.Add("coverage complete without proof");
        return errors;
    }

    /// <summary>
    /// coverage.complete is a claim: every account has a reconciled source up to data_as_of, and every card payment
    /// outside a card account has its other leg in a credit_card account of the snapshot.
    /// </summary>
    public static bool CoverageIsComplete(MobileSnapshot s, IReadOnlyDictionary<string, SnapshotSource> sources, string asOf)
    {
        foreach (var account in s.Accounts)
        {
            if (!sources.TryGetValue(account.Id, out var source) || !account.Reconciled || source.Status == "unreconciled"
                || source.CoveredThrough != asOf)
                return false;
        }
        var types = s.Accounts.ToDictionary(x => x.Id, x => x.Type);
        var cardLegs = s.Transactions.Where(x => x.TransferId is not null && types.GetValueOrDefault(x.AccountId) == "credit_card")
            .Select(x => x.TransferId!).ToHashSet();
        return s.Transactions.All(t => t.Kind != "card_payment" || types.GetValueOrDefault(t.AccountId) == "credit_card"
            || (t.TransferId is not null && cardLegs.Contains(t.TransferId)));
    }

    public static DateOnly LocalDate(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).DateTime);

    [GeneratedRegex("^acc_[0-9a-z]{2,32}$")] private static partial Regex AccountId();
    [GeneratedRegex("^tx_[0-9a-z]{8,32}$")] private static partial Regex TransactionId();
    [GeneratedRegex("^trf_[0-9a-z]{8,32}$")] private static partial Regex TransferId();
    [GeneratedRegex("^pos_[0-9a-z]{8,32}$")] private static partial Regex PositionId();
}
