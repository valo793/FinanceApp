using System.Text.Json;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.FinanceSync;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>
/// Imports one canonical batch (contract v1) for the signed-in user, all or nothing, inside the user's database
/// transaction (<see cref="UserWrites.InUserTransactionAsync{T}"/>). The idempotency key answers every resend with the
/// stored result. Imported lines become ordinary transactions with OriginType "import" (D-15).
/// </summary>
public sealed class ImportBatchService(FinanceDbContext db) : IImportBatchService
{
    public const string Origin = "import";
    public static readonly string[] Modes = ["dry_run", "import", "replay"];

    public Task<ImportResultDto> SubmitAsync(Guid userId, ImportBatchDocument batch, string mode, CancellationToken ct)
    {
        if (!Modes.Contains(mode))
            throw new ValidationException([new ValidationFailure("mode", "mode must be dry_run, import or replay.")]);
        if (batch.IdempotencyKey is not { Length: 64 })
            throw new ValidationException([new ValidationFailure("idempotency_key", "idempotency_key is required.")]);
        return db.InUserTransactionAsync(userId, () => SubmitCoreAsync(userId, batch, mode, ct), ct);
    }

    public async Task<ImportResultDto> StatusAsync(Guid userId, string idempotencyKey, CancellationToken ct)
    {
        var stored = await db.ImportBatches.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && x.IdempotencyKey == idempotencyKey, ct);
        return stored is null ? throw new KeyNotFoundException("Lote não encontrado.") : Result(stored, "status", replayed: true);
    }

    private async Task<ImportResultDto> SubmitCoreAsync(Guid userId, ImportBatchDocument batch, string mode, CancellationToken ct)
    {
        var existing = await db.ImportBatches.AsNoTracking().FirstOrDefaultAsync(x => x.IdempotencyKey == batch.IdempotencyKey, ct);
        if (existing is not null)
            return existing.UserId == userId ? Result(existing, mode, replayed: true) : throw new UnauthorizedAccessException();
        if (mode == "replay")
            throw new KeyNotFoundException("Lote não encontrado.");

        // Scope comes from the configured binding: the batch must name the caller and one of the caller's accounts.
        if (batch.OwnerUserId != userId)
            throw new UnauthorizedAccessException();
        var account = await db.Accounts.FirstOrDefaultAsync(x => x.Id == batch.AccountId && x.UserId == userId && !x.IsDeleted, ct)
            ?? throw new UnauthorizedAccessException();

        var errors = BatchRules.Errors(batch);
        if (errors.Count == 0)
            errors.AddRange(await ScopeErrorsAsync(userId, account, batch, ct));
        if (errors.Count > 0)
        {
            // Nothing is stored: the same document is rejected the same way again. Only the audit entry is kept.
            var rejected = Rejected(batch, mode, errors);
            if (mode == "import")
            {
                Audit(userId, rejected);
                await db.SaveChangesAsync(ct);
            }
            return rejected;
        }

        var plan = await PlanAsync(account.Id, batch, ct);
        if (mode == "dry_run")
            return new ImportResultDto
            {
                IdempotencyKey = batch.IdempotencyKey!, Mode = mode, Status = plan.Status == "imported" ? "validated" : plan.Status,
                Inserted = plan.Inserted, Skipped = plan.Skipped, Linked = plan.Linked, Reasons = plan.Reasons,
            };

        var stored = Store(userId, batch, plan);
        if (plan.Status == "imported")
            await ApplyAsync(userId, batch, stored.Id, plan, ct);
        var result = Result(stored, mode, replayed: false);
        Audit(userId, result); // same transaction as the batch: a stored batch always has its audit entry
        await db.SaveChangesAsync(ct);
        if (plan.Status == "imported")
        {
            await MirrorCardPaymentsAsync(userId, ct);
            await db.RecalculateBalancesAsync(userId, ct);
        }
        return result;
    }

    private void Audit(Guid userId, ImportResultDto result) =>
        db.AuditLogs.Add(new AuditLog(userId, "sync.import", "import_batch", result.BatchId ?? Guid.Empty, result.Status, "info",
            Guid.NewGuid().ToString("N"),
            JsonSerializer.Serialize(new { result.Status, result.Inserted, result.Skipped, result.Linked, Reasons = result.Reasons.Count })));

    private async Task<List<string>> ScopeErrorsAsync(Guid userId, Account account, ImportBatchDocument batch, CancellationToken ct)
    {
        var errors = new List<string>();
        if (!account.IsActive)
            errors.Add("account is inactive");
        if ((batch.AccountType == "credit_card") != (account.AccountType == "credit_card"))
            errors.Add($"account_type {batch.AccountType} does not match the account");
        var counterparties = batch.Entries!.Where(x => x.CounterpartyAccountId is not null).Select(x => x.CounterpartyAccountId!.Value).Distinct().ToList();
        var owned = await db.Accounts.Where(x => x.UserId == userId && !x.IsDeleted && counterparties.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        errors.AddRange(counterparties.Except(owned).Select(x => $"counterparty account {x} is not an account of the owner"));
        return errors;
    }

    private async Task<ImportPlan> PlanAsync(Guid accountId, ImportBatchDocument batch, CancellationToken ct)
    {
        var keys = batch.Entries!.Select(x => x.DedupeKey!).ToList();
        var stored = await db.ImportEntries.AsNoTracking()
            .Where(x => x.AccountId == accountId && keys.Contains(x.DedupeKey))
            .ToDictionaryAsync(x => x.DedupeKey, x => new StoredEntry(x.Kind, x.PostedDate, x.AmountMinor, x.CounterpartyAccountId,
                x.ReversesEntryId, x.HasExternalId, x.FullDay, x.FileSha256), ct);

        var open = new List<OpenTransfer>();
        if (batch.Entries!.Any(x => x.Kind is "transfer_internal" or "card_payment"))
        {
            var from = batch.Statement!.PeriodStart!.Value.AddDays(-3);
            var to = batch.Statement.PeriodEnd!.Value.AddDays(3);
            var rows = await db.Transactions.AsNoTracking()
                .Where(t => t.TransactionType == TransactionTypes.Transfer && t.OriginType == Origin && !t.IsDeleted
                    && (t.AccountId == accountId || t.DestinationAccountId == accountId)
                    && t.CompetenceDate >= from && t.CompetenceDate <= to
                    && !db.ImportEntries.Any(e => e.TransactionId == t.Id && e.AccountId == accountId))
                .Select(t => new { t.Id, t.AccountId, t.DestinationAccountId, t.AmountActual, t.CompetenceDate })
                .ToListAsync(ct);
            open.AddRange(rows.Select(t => new OpenTransfer(t.Id, t.AccountId!.Value, t.DestinationAccountId!.Value,
                (long)(t.AmountActual!.Value * 100m), t.CompetenceDate, accountId)));
        }

        // What the user typed for this account in the days of the statement: the statement confirms it, never repeats it.
        var kinds = new[] { TransactionTypes.Income, TransactionTypes.Expense };
        var first = batch.Entries!.Min(x => x.PostedDate!.Value).AddDays(-ImportPlanner.TypedDays);
        var last = batch.Entries!.Max(x => x.PostedDate!.Value).AddDays(ImportPlanner.TypedDays);
        var typed = await db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == accountId && !t.IsDeleted && t.OriginType != Origin && kinds.Contains(t.TransactionType)
                && t.Status == TransactionStatuses.Confirmed && t.CompetenceDate >= first && t.CompetenceDate <= last
                && !db.ImportEntries.Any(e => e.TransactionId == t.Id))
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.TransactionType, t.CompetenceDate, Amount = t.AmountActual ?? t.AmountExpected ?? 0m, t.Description })
            .ToListAsync(ct);
        return ImportPlanner.Plan(batch, stored, open,
            [.. typed.Select(t => new TypedEntry(t.Id, t.TransactionType, t.CompetenceDate, (long)(t.Amount * 100m), t.Description))]);
    }

    private ImportBatch Store(Guid userId, ImportBatchDocument batch, ImportPlan plan)
    {
        var src = batch.Source!;
        var st = batch.Statement!;
        var stored = new ImportBatch(userId, batch.AccountId!.Value, batch.IdempotencyKey!, src.FileSha256!, src.Adapter!, src.AdapterVersion!,
            src.BindingId!, st.PeriodStart!.Value, st.PeriodEnd!.Value, st.PeriodSource!, batch.Reconciliation!.Status!,
            plan.Status, plan.Inserted, plan.Skipped, plan.Linked, JsonSerializer.Serialize(plan.Reasons));
        db.ImportBatches.Add(stored);
        return stored;
    }

    private async Task ApplyAsync(Guid userId, ImportBatchDocument batch, Guid batchId, ImportPlan plan, CancellationToken ct)
    {
        var account = batch.AccountId!.Value;
        var expenses = await CategoriesAsync(userId, TransactionTypes.Expense, ct);
        var incomes = await CategoriesAsync(userId, TransactionTypes.Income, ct);
        await SettleTypedAsync(plan, ct);
        foreach (var (e, link) in plan.Entries)
        {
            var transactionId = link ?? AddTransaction(userId, account, e, expenses, incomes);
            db.ImportEntries.Add(new ImportEntry(userId, account, batchId, transactionId, e.DedupeKey!, e.EntryId!, e.Kind!,
                e.PostedDate!.Value, e.AmountMinor!.Value, e.CounterpartyAccountId, e.ReversesEntryId, e.ExternalId is not null,
                BatchRules.CoversFullDay(batch.Statement!, e.PostedDate.Value), batch.Source!.FileSha256!, linked: link is not null));
        }
    }

    /// <summary>
    /// The account's statement shows an invoice payment weeks before the card's next invoice does, and until then the card
    /// would still owe what was paid. A payment newer than the last imported invoice becomes a transfer to the card, which
    /// that invoice later claims (<see cref="ImportPlanner"/>). Only with a single card: with two, nothing says which was paid.
    /// </summary>
    private async Task MirrorCardPaymentsAsync(Guid userId, CancellationToken ct)
    {
        var cards = await db.Accounts.Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive && x.AccountType == "credit_card" && x.CurrencyCode == "BRL")
            .Select(x => x.Id).Take(2).ToListAsync(ct);
        if (cards.Count != 1)
            return;
        var card = cards[0];
        var covered = await db.ImportBatches.Where(x => x.AccountId == card && x.Status == "imported").MaxAsync(x => (DateOnly?)x.PeriodEnd, ct);
        if (covered is null)
            return;

        var payments = await db.ImportEntries.Where(e => e.UserId == userId && e.Kind == "card_payment" && !e.Linked)
            .Join(db.Transactions.Where(t => !t.IsDeleted && t.TransactionType == TransactionTypes.Adjustment), e => e.TransactionId, t => t.Id,
                (e, t) => new { e.AccountId, e.PostedDate, e.AmountMinor, Transaction = t })
            .OrderBy(x => x.PostedDate).ToListAsync(ct);
        var onCard = payments.Where(x => x.AccountId == card).ToList();
        foreach (var p in payments.Where(x => x.AccountId != card))
        {
            if (onCard.Find(x => x.AmountMinor == -p.AmountMinor && ImportPlanner.SamePayment(x.PostedDate, p.PostedDate)) is { } seen)
            {
                onCard.Remove(seen);
                continue;
            }
            // An invoice that covers the day and does not show the payment says it was not for this card. An entry the user
            // changed stays as it is.
            var t = p.Transaction;
            if (p.PostedDate <= covered || t.AccountId != p.AccountId || t.EffectiveAmount != p.AmountMinor / 100m)
                continue;
            var paid = -p.AmountMinor / 100m;
            t.Update(TransactionTypes.Transfer, t.Description, t.Status, t.CompetenceDate, t.AmountExpected is null ? null : paid, paid,
                t.CurrencyCode, t.AccountId, card, null, null, t.DueDate, t.PaidAt, t.IsFixed);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A typed entry keeps its text and category; the amount becomes the bank's when they differ (the cent of an IOF).</summary>
    private async Task SettleTypedAsync(ImportPlan plan, CancellationToken ct)
    {
        var amounts = plan.Entries.Where(x => x.LinkTo is not null && x.Entry.Kind is "income" or "expense")
            .ToDictionary(x => x.LinkTo!.Value, x => Math.Abs(x.Entry.AmountMinor!.Value) / 100m);
        if (amounts.Count == 0)
            return;
        foreach (var t in await db.Transactions.Where(x => amounts.Keys.Contains(x.Id)).ToListAsync(ct))
            if (t.EffectiveAmount != amounts[t.Id])
                t.Update(t.TransactionType, t.Description, t.Status, t.CompetenceDate, amounts[t.Id], amounts[t.Id], t.CurrencyCode, t.AccountId,
                    t.DestinationAccountId, t.IncomeCategoryId, t.ExpenseCategoryId, t.DueDate, t.PaidAt, t.IsFixed, t.InvestmentId,
                    t.InvestmentQuantity, t.UnitPrice);
    }

    /// <summary>The user's own choices, newest first, limited to categories still active.</summary>
    private async Task<CategoryMemory> CategoriesAsync(Guid userId, string type, CancellationToken ct)
    {
        var expense = type == TransactionTypes.Expense;
        var active = expense
            ? await db.ExpenseCategories.Where(x => x.UserId == userId && x.IsActive).Select(x => x.Id).ToListAsync(ct)
            : await db.IncomeCategories.Where(x => x.UserId == userId && x.IsActive).Select(x => x.Id).ToListAsync(ct);
        var rows = await db.Transactions.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.TransactionType == type && x.InvestmentId == null)
            .OrderByDescending(x => x.CompetenceDate).ThenByDescending(x => x.UpdatedAt)
            .Select(x => new { x.Description, Category = expense ? x.ExpenseCategoryId : x.IncomeCategoryId })
            .Where(x => x.Category != null && active.Contains(x.Category.Value))
            .Take(5000).ToListAsync(ct);
        return new CategoryMemory(rows.Select(x => (x.Description, x.Category!.Value)));
    }

    private Guid AddTransaction(Guid userId, Guid account, ImportBatchEntry e, CategoryMemory expenses, CategoryMemory incomes)
    {
        var (type, amount, source, destination) = DomainMapping.Map(account, e.Kind!, e.AmountMinor!.Value, e.CounterpartyAccountId);
        var date = e.PostedDate!.Value;
        var description = e.DescriptionRaw!.Length > 300 ? e.DescriptionRaw[..300] : e.DescriptionRaw;
        var transaction = new Transaction(userId, type, description, TransactionStatuses.Confirmed, date, amountExpected: null,
            amountActual: amount, currencyCode: "BRL", accountId: source, destinationAccountId: destination,
            incomeCategoryId: type == TransactionTypes.Income ? incomes.For(description) : null,
            expenseCategoryId: type == TransactionTypes.Expense ? expenses.For(description) : null,
            paidAt: new DateTimeOffset(date.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero), originType: Origin); // noon in São Paulo
        db.Transactions.Add(transaction);
        return transaction.Id;
    }

    private static ImportResultDto Rejected(ImportBatchDocument batch, string mode, List<string> errors) => new()
    {
        IdempotencyKey = batch.IdempotencyKey!, Mode = mode, Status = "rejected", Reasons = errors,
    };

    private static ImportResultDto Result(ImportBatch stored, string mode, bool replayed) => new()
    {
        IdempotencyKey = stored.IdempotencyKey, Mode = mode, Status = stored.Status, Replayed = replayed,
        Inserted = stored.Inserted, Skipped = stored.Skipped, Linked = stored.Linked,
        Reasons = JsonSerializer.Deserialize<List<string>>(stored.Reasons) ?? [], BatchId = stored.Id, CreatedAt = stored.CreatedAt,
    };
}

/// <summary>
/// Contract kind → domain transaction (D-15). The domain has no refund, card-payment or cash-side investment type, and
/// income/expense there feed the desktop's flows, so those kinds become signed adjustments: the balance is right, the
/// flows are not inflated, and the contract kind stays in import_entries for the snapshot.
/// </summary>
public static class DomainMapping
{
    public static (string Type, decimal Amount, Guid Source, Guid? Destination) Map(Guid account, string kind, long amountMinor, Guid? counterparty)
    {
        var magnitude = Math.Abs(amountMinor) / 100m;
        return kind switch
        {
            "income" or "investment_income" => (TransactionTypes.Income, magnitude, account, null),
            "expense" => (TransactionTypes.Expense, magnitude, account, null),
            "transfer_internal" when amountMinor < 0 => (TransactionTypes.Transfer, magnitude, account, counterparty!.Value),
            "transfer_internal" => (TransactionTypes.Transfer, magnitude, counterparty!.Value, account),
            _ => (TransactionTypes.Adjustment, amountMinor / 100m, account, null),
        };
    }

    public static string TypeOf(string kind) => kind switch
    {
        "income" or "investment_income" => TransactionTypes.Income,
        "expense" => TransactionTypes.Expense,
        "transfer_internal" => TransactionTypes.Transfer,
        _ => TransactionTypes.Adjustment,
    };
}
