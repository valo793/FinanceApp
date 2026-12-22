using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FinanceApp.Contracts.FinanceSync;

namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>
/// The meaning rules of import batch v1 (CONVENTIONS.md 1-4) that the server re-checks instead of trusting the
/// pipeline: identity hashes, signs, counters and the derived status. Pure code.
/// </summary>
public static partial class BatchRules
{
    public static readonly string[] Kinds =
        ["income", "expense", "refund", "transfer_internal", "card_payment", "investment_contribution", "investment_withdrawal", "investment_income", "adjustment"];

    private static readonly string[] ReviewReasons =
        ["reconciliation_mismatch", "unclassified_entry", "duplicate_conflict", "ambiguous_transfer", "rejected_rows"];

    private static readonly string[] AccountTypes = ["checking", "savings", "credit_card", "cash", "investment", "other"];

    /// <summary>Required sign per kind: 1 positive, -1 negative, 0 any non-zero; card_payment depends on the account.</summary>
    private static int Sign(string kind, bool creditCard) => kind switch
    {
        "income" or "refund" or "investment_withdrawal" or "investment_income" => 1,
        "expense" or "investment_contribution" => -1,
        "card_payment" => creditCard ? 1 : -1,
        _ => 0,
    };

    public static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormKD);
        var kept = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
                kept.Append(c);
        return string.Join(' ', kept.ToString().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static string Fingerprint(Guid account, DateOnly posted, long amountMinor, string currency, string normalized) =>
        Sha256Hex($"v1|{Id(account)}|{Date(posted)}|{amountMinor}|{currency}|{normalized}");

    public static string EntryId(Guid account, string dedupeKey) => "ent_" + Sha256Hex($"v1|{Id(account)}|{dedupeKey}")[..32];

    public static string IdempotencyKey(string fileSha, string adapter, string adapterVersion, Guid account) =>
        Sha256Hex($"v1|{fileSha}|{adapter}|{adapterVersion}|{Id(account)}");

    public static string Id(Guid id) => id.ToString("D");

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A declared period covers each of its days; rows only prove the days strictly between the first and the last.</summary>
    public static bool CoversFullDay(ImportStatement statement, DateOnly day) =>
        statement.PeriodSource == "declared"
            ? statement.PeriodStart <= day && day <= statement.PeriodEnd
            : statement.PeriodStart < day && day < statement.PeriodEnd;

    /// <summary>Everything wrong with the batch as a document; empty means it may be planned.</summary>
    public static List<string> Errors(ImportBatchDocument b)
    {
        var errors = new List<string>();
        void Check(bool ok, string message) { if (!ok) errors.Add(message); }

        Check(b.SchemaVersion == 1, "schema_version must be 1");
        Check(b.Format == "financeapp.import-batch", "format");
        Check(b.Currency == "BRL", "currency must be BRL");
        Check(b.MinorUnitExponent == 2, "minor_unit_exponent must be 2");
        Check(b.Timezone == "America/Sao_Paulo", "timezone");
        Check(b.GeneratedAt is not null, "generated_at");
        Check(b.OwnerUserId is not null && b.AccountId is not null, "owner_user_id and account_id");
        Check(b.AccountType is not null && AccountTypes.Contains(b.AccountType), "account_type");
        Check(b.ProposedStatus is "ready" or "needs_review", "proposed_status");
        Check(b.ReviewReasons is not null && b.ReviewReasons.All(ReviewReasons.Contains) && b.ReviewReasons.Distinct().Count() == b.ReviewReasons.Count, "review_reasons");
        var src = b.Source;
        Check(src is not null && IsSha(src.FileSha256) && Slug().IsMatch(src.Adapter ?? "") && Version().IsMatch(src.AdapterVersion ?? "")
              && BindingSlug().IsMatch(src.BindingId ?? "") && Slug().IsMatch(src.Institution ?? "")
              && (src.MessageRef is null || IsSha(src.MessageRef)), "source");
        var st = b.Statement;
        Check(st is { PeriodStart: not null, PeriodEnd: not null } && st.PeriodStart <= st.PeriodEnd && st.PeriodSource is "declared" or "inferred_from_rows", "statement period");
        Check(b.Quality is { RowsRead: >= 0, RowsAccepted: >= 0, RowsRejected: >= 0 }, "quality");
        Check(b.Reconciliation is { Status: "reconciled" or "mismatch" or "not_available", SumMinor: not null }, "reconciliation");
        Check(b.Entries is not null, "entries");
        if (errors.Count > 0)
            return errors;

        var account = b.AccountId!.Value;
        var creditCard = b.AccountType == "credit_card";
        Check(IsSha(b.IdempotencyKey) && b.IdempotencyKey == IdempotencyKey(src!.FileSha256!, src.Adapter!, src.AdapterVersion!, account), "idempotency_key");
        Check(b.Quality!.RowsAccepted == b.Entries!.Count && b.Quality.RowsRead == b.Quality.RowsAccepted + b.Quality.RowsRejected,
            "quality counters do not match the entries");

        var keys = new HashSet<string>();
        foreach (var e in b.Entries)
        {
            var where = e.EntryId ?? "entry";
            if (e is not { PostedDate: not null, AmountMinor: not null and not 0, Occurrence: >= 1, DescriptionRaw: not null, DescriptionNormalized: not null, Kind: not null }
                || !Kinds.Contains(e.Kind) || e.Classification?.Method is not ("rule" or "default" or "manual") || e.Provenance is null)
            {
                errors.Add($"{where}: incomplete entry");
                continue;
            }
            if (e.DescriptionRaw.Length > 500 || e.ExternalId is { Length: 0 or > 128 })
                errors.Add($"{where}: field too long");
            if (Normalize(e.DescriptionRaw) != e.DescriptionNormalized)
                errors.Add($"{where}: description_normalized");
            var fingerprint = Fingerprint(account, e.PostedDate.Value, e.AmountMinor.Value, b.Currency!, e.DescriptionNormalized);
            if (e.Fingerprint != fingerprint)
                errors.Add($"{where}: fingerprint");
            var key = e.ExternalId is not null ? $"ext:{e.ExternalId}" : $"fp:{fingerprint}:{e.Occurrence}";
            if (e.DedupeKey != key || e.EntryId != EntryId(account, key))
                errors.Add($"{where}: dedupe_key/entry_id");
            if (!keys.Add(key))
                errors.Add($"{where}: duplicate dedupe_key in batch");
            var sign = Sign(e.Kind, creditCard);
            if (sign != 0 && Math.Sign(e.AmountMinor.Value) != sign)
                errors.Add($"{where}: sign of {e.Kind}{(e.Kind == "card_payment" ? $" on a {b.AccountType} account" : "")}");
            if ((e.Kind == "transfer_internal") != (e.CounterpartyAccountId is not null))
                errors.Add($"{where}: counterparty_account_id only and always for transfer_internal");
            if (e.CounterpartyAccountId == account)
                errors.Add($"{where}: transfer to the same account");
            if (e.ReversesEntryId is not null && !EntryRef().IsMatch(e.ReversesEntryId))
                errors.Add($"{where}: reverses_entry_id");
            if (e.Provenance.FileSha256 != src!.FileSha256 || e.Provenance.RowNumber is null or < 1 || !IsSha(e.Provenance.RowSha256))
                errors.Add($"{where}: provenance");
        }

        var (status, reasons) = Expected(b);
        if (b.ProposedStatus != status || !b.ReviewReasons!.SequenceEqual(reasons))
            errors.Add($"proposed_status: expected {status} (review_reasons [{string.Join(",", reasons)}])");
        var rec = b.Reconciliation!;
        var total = b.Entries.Sum(x => x.AmountMinor ?? 0);
        var (opening, closing) = (b.Statement!.OpeningBalanceMinor, b.Statement.ClosingBalanceMinor);
        var expectedRec = opening is null || closing is null
            ? ("not_available", total, (long?)null, closing, (long?)null)
            : (opening + total == closing ? "reconciled" : "mismatch", total, opening + total, closing, closing - (opening + total));
        if ((rec.Status, rec.SumMinor!.Value, rec.ComputedClosingMinor, rec.ExpectedClosingMinor, rec.DifferenceMinor) != expectedRec)
            errors.Add($"reconciliation: expected {expectedRec.Item1}");
        return errors;
    }

    /// <summary>proposed_status and review_reasons as CONVENTIONS.md 4 derives them.</summary>
    public static (string Status, List<string> Reasons) Expected(ImportBatchDocument b)
    {
        var total = b.Entries!.Sum(x => x.AmountMinor ?? 0);
        var (opening, closing) = (b.Statement!.OpeningBalanceMinor, b.Statement.ClosingBalanceMinor);
        var reasons = new List<string>();
        if (opening is not null && closing is not null && opening + total != closing)
            reasons.Add("reconciliation_mismatch");
        if (b.Entries.Any(x => x.Classification?.Method == "default"))
            reasons.Add("unclassified_entry");
        if (b.Quality!.RowsRejected > 0)
            reasons.Add("rejected_rows");
        return (reasons.Count > 0 ? "needs_review" : "ready", reasons);
    }

    private static bool IsSha(string? value) => value is not null && Sha().IsMatch(value);

    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex Sha();
    [GeneratedRegex("^[a-z0-9_]{2,60}$")] private static partial Regex Slug();
    [GeneratedRegex("^[a-z0-9_-]{2,60}$")] private static partial Regex BindingSlug();
    [GeneratedRegex(@"^[0-9]+\.[0-9]+\.[0-9]+$")] private static partial Regex Version();
    [GeneratedRegex("^ent_[0-9a-f]{32}$")] private static partial Regex EntryRef();
}
