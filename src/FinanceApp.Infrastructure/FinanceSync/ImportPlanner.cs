using FinanceApp.Contracts.FinanceSync;

namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>A line already imported for the batch's account, as the planner needs it.</summary>
public sealed record StoredEntry(string Kind, DateOnly PostedDate, long AmountMinor, Guid? Counterparty, string? Reverses,
    bool HasExternalId, bool FullDay, string FileSha256);

/// <summary>A transfer created from one statement whose leg in <see cref="OpenFor"/>'s statement has not arrived.</summary>
public sealed record OpenTransfer(Guid TransactionId, Guid Source, Guid Destination, long AmountMinor, DateOnly Date, Guid OpenFor);

/// <summary>An income or expense the user typed for the batch's account that no statement has claimed yet.</summary>
public sealed record TypedEntry(Guid TransactionId, string Kind, DateOnly Date, long AmountMinor, string Description);

/// <summary>A line to write: a new transaction, or (LinkTo) the missing leg of a transfer or an entry the user already typed.</summary>
public sealed record PlannedEntry(ImportBatchEntry Entry, Guid? LinkTo);

public sealed record ImportPlan(string Status, IReadOnlyList<string> Reasons, IReadOnlyList<PlannedEntry> Entries, int Skipped)
{
    public int Inserted => Entries.Count(x => x.LinkTo is null);
    public int Linked => Entries.Count(x => x.LinkTo is not null);

    public static ImportPlan Held(params string[] reasons) => new("pending_review", reasons, [], 0);
}

/// <summary>
/// Decides what a valid batch does to the books (CONVENTIONS.md 3-4, D-03, D-04, D-10): skip what is already there,
/// hold the whole batch on any conflict or ambiguity, pair internal transfer legs. Pure: the service loads the inputs
/// and applies the plan.
/// </summary>
public static class ImportPlanner
{
    /// <summary>How far the bank's date may be from the day the user typed.</summary>
    public const int TypedDays = 3;

    public static ImportPlan Plan(ImportBatchDocument batch, IReadOnlyDictionary<string, StoredEntry> stored, IReadOnlyList<OpenTransfer> open,
        IReadOnlyList<TypedEntry>? typed = null)
    {
        if (batch.ProposedStatus != "ready")
            return ImportPlan.Held([.. batch.ReviewReasons!]);

        var account = batch.AccountId!.Value;
        var fileSha = batch.Source!.FileSha256!;
        var planned = new List<PlannedEntry>();
        var claims = new Dictionary<Guid, int>();
        var skipped = 0;
        foreach (var e in batch.Entries!)
        {
            if (stored.TryGetValue(e.DedupeKey!, out var known))
            {
                if ((known.Kind, known.PostedDate, known.AmountMinor, known.Counterparty, known.Reverses)
                    != (e.Kind!, e.PostedDate!.Value, e.AmountMinor!.Value, e.CounterpartyAccountId, e.ReversesEntryId))
                    return ImportPlan.Held("duplicate_conflict");
                // Without a bank id, "the same occurrence" is only provable when both files cover the whole day.
                if (e.ExternalId is null && known.FileSha256 != fileSha
                    && !(known.FullDay && BatchRules.CoversFullDay(batch.Statement!, e.PostedDate.Value)))
                    return ImportPlan.Held("ambiguous_overlap");
                skipped++;
                continue;
            }

            Guid? link = null;
            if (e.Kind == "transfer_internal")
            {
                var candidates = open.Where(t => Settles(t, account, e)).ToList();
                if (candidates.Count > 1)
                    return ImportPlan.Held("ambiguous_transfer");
                if (candidates.Count == 1)
                {
                    link = candidates[0].TransactionId;
                    claims[link.Value] = claims.GetValueOrDefault(link.Value) + 1;
                }
            }
            // The payment the account's statement already took to this card (ImportBatchService.MirrorCardPaymentsAsync).
            else if (e.Kind == "card_payment" && e.AmountMinor > 0
                && open.Where(t => PaysCard(t, account, e) && !claims.ContainsKey(t.TransactionId))
                    .MinBy(t => Math.Abs(t.Date.DayNumber - e.PostedDate!.Value.DayNumber)) is { } payment)
            {
                link = payment.TransactionId;
                claims[link.Value] = 1;
            }
            planned.Add(new PlannedEntry(e, link));
        }

        // Two legs of this batch may not both settle one pending transfer.
        if (claims.Values.Any(x => x > 1))
            return ImportPlan.Held("ambiguous_transfer");
        return new ImportPlan("imported", [], ClaimTyped(planned, typed ?? []), skipped);
    }

    private static bool PaysCard(OpenTransfer t, Guid card, ImportBatchEntry e) =>
        t.OpenFor == card && t.Destination == card && t.AmountMinor == e.AmountMinor && SamePayment(t.Date, e.PostedDate!.Value);

    /// <summary>The two sides of an invoice payment may be dated a few days apart.</summary>
    public static bool SamePayment(DateOnly a, DateOnly b) => Math.Abs(a.DayNumber - b.DayNumber) <= 3;

    /// <summary>
    /// A purchase typed by hand before its statement arrived is the same purchase: same kind and amount on the same day, or
    /// with the same text up to <see cref="TypedDays"/> days away. The line claims it instead of creating a second one.
    /// Each typed entry is claimed once, and the closest match goes first.
    /// </summary>
    private static List<PlannedEntry> ClaimTyped(List<PlannedEntry> planned, IReadOnlyList<TypedEntry> typed)
    {
        var free = typed.ToList();
        foreach (var (days, sameText) in new[] { (0, true), (0, false), (TypedDays, true) })
            for (var i = 0; i < planned.Count && free.Count > 0; i++)
            {
                var e = planned[i].Entry;
                if (planned[i].LinkTo is not null)
                    continue;
                var match = free.Where(t => IsSame(t, e, days) && (!sameText || BatchRules.Normalize(t.Description) == BatchRules.Normalize(e.DescriptionRaw!)))
                    .MinBy(t => (Math.Abs(t.Date.DayNumber - e.PostedDate!.Value.DayNumber), Math.Abs(t.AmountMinor - Math.Abs(e.AmountMinor!.Value))));
                if (match is null)
                    continue;
                planned[i] = new PlannedEntry(e, match.TransactionId);
                free.Remove(match);
            }
        return planned;
    }

    // The card app rounds each IOF on its own; the invoice may charge one cent more or less.
    private static bool IsSame(TypedEntry t, ImportBatchEntry e, int days) =>
        t.Kind == e.Kind && Math.Abs(t.Date.DayNumber - e.PostedDate!.Value.DayNumber) <= days
        && Math.Abs(t.AmountMinor - Math.Abs(e.AmountMinor!.Value)) <= (BatchRules.Normalize(e.DescriptionRaw!).StartsWith("iof ", StringComparison.Ordinal) ? 1 : 0);

    /// <summary>The leg (account, entry) is the missing side of the transfer: accounts swapped, opposite signs, same amount, ≤ 3 days.</summary>
    public static bool Settles(OpenTransfer t, Guid account, ImportBatchEntry e)
    {
        var amount = e.AmountMinor!.Value;
        var counterparty = e.CounterpartyAccountId!.Value;
        var direction = amount < 0 ? t.Source == account && t.Destination == counterparty : t.Destination == account && t.Source == counterparty;
        return t.OpenFor == account && direction && t.AmountMinor == Math.Abs(amount)
            && Math.Abs(t.Date.DayNumber - e.PostedDate!.Value.DayNumber) <= 3;
    }
}
