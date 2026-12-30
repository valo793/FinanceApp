using System.Data;
using System.Security.Cryptography;
using System.Text;
using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>
/// Builds the user's mobile snapshot (CONVENTIONS.md 5) from one consistent read of the database: the revision and
/// every row come from the same REPEATABLE READ transaction, so the snapshot of revision R holds exactly what was
/// committed up to R. Window: the current month in São Paulo; each account opens with its balance on the 1st.
/// Ids are HMAC-SHA256 pseudonyms under a server key that never leaves the server.
/// </summary>
public sealed class SnapshotBuilder(FinanceDbContext db, IClock clock, byte[] pseudonymKey, int staleDays = 5)
{
    public async Task<MobileSnapshot?> BuildAsync(Guid userId, CancellationToken ct)
    {
        await using var read = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var revision = await db.SyncStates.AsNoTracking().Where(x => x.UserId == userId).Select(x => (long?)x.Revision).FirstOrDefaultAsync(ct);
        if (revision is null)
            return null;

        var now = clock.UtcNow;
        var asOf = SnapshotRules.LocalDate(now);
        var start = new DateOnly(asOf.Year, asOf.Month, 1);
        var end = start.AddMonths(1).AddDays(-1);

        var accounts = await db.Accounts.AsNoTracking().Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.CreatedAt).ToListAsync(ct);
        var accountIds = accounts.Select(x => x.Id).ToHashSet();
        var cards = accounts.Where(x => x.AccountType == "credit_card").Select(x => x.Id).ToHashSet();
        var confirmed = await db.Transactions.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.Status == TransactionStatuses.Confirmed && x.CompetenceDate <= asOf)
            .ToListAsync(ct);
        var importedKinds = await db.ImportEntries.AsNoTracking().Where(x => x.UserId == userId && !x.Linked)
            .Select(x => new { x.TransactionId, x.Kind }).ToDictionaryAsync(x => x.TransactionId, x => x.Kind, ct);
        var batches = await db.ImportBatches.AsNoTracking().Where(x => x.UserId == userId && x.Status == "imported")
            .Select(x => new { x.AccountId, x.PeriodEnd, x.ReconciliationStatus, x.CreatedAt }).ToListAsync(ct);
        var investments = await db.Investments.AsNoTracking().Where(x => x.UserId == userId && x.IsActive && !x.IsWatchlist && x.Quantity > 0)
            .ToListAsync(ct);
        await read.CommitAsync(ct);

        var before = confirmed.Where(x => x.CompetenceDate < start).ToList();
        var snapshotAccounts = new List<SnapshotAccount>();
        var sources = new List<SnapshotSource>();
        foreach (var account in accounts)
        {
            var opening = account.OpeningBalance + BalanceCalculator.CalculateConfirmedDelta(before, account.Id);
            var latest = batches.Where(x => x.AccountId == account.Id).OrderByDescending(x => x.PeriodEnd).ThenByDescending(x => x.CreatedAt).FirstOrDefault();
            var reconciled = latest?.ReconciliationStatus == "reconciled";
            snapshotAccounts.Add(new SnapshotAccount(Pseudonym("acc", account.Id), AccountType(account.AccountType), account.IncludeInNetWorth,
                BatchRules.Date(start), Minor(opening), reconciled));
            sources.Add(latest is null
                ? new SnapshotSource(Pseudonym("acc", account.Id), BatchRules.Date(asOf), "manual")
                : new SnapshotSource(Pseudonym("acc", account.Id), BatchRules.Date(latest.PeriodEnd < asOf ? latest.PeriodEnd : asOf),
                    reconciled ? "reconciled" : "unreconciled"));
        }

        var rows = new List<SnapshotTransaction>();
        foreach (var t in confirmed.Where(x => x.CompetenceDate >= start).OrderBy(x => x.CompetenceDate).ThenBy(x => x.CreatedAt).ThenBy(x => x.Id))
            rows.AddRange(Rows(t, importedKinds.GetValueOrDefault(t.Id), accountIds, cards));

        var positions = investments.Select(x =>
        {
            var asOfPosition = clock.DateOf(x.UpdatedAt) > asOf ? asOf : clock.DateOf(x.UpdatedAt);
            return new SnapshotPosition(Pseudonym("pos", x.Id), PositionClass(x.AssetType), Minor(x.Quantity * x.CurrentPrice),
                BatchRules.Date(asOfPosition), asOf.DayNumber - asOfPosition.DayNumber > staleDays);
        }).ToList();

        var snapshot = new MobileSnapshot(1, revision.Value, Timestamp(now), Timestamp(now), "BRL", 2, "cash_v1",
            new SnapshotPeriod(BatchRules.Date(start), BatchRules.Date(end)), snapshotAccounts, rows, positions,
            positions.All(x => !x.Stale), [], new SnapshotCoverage(false, sources));
        var complete = SnapshotRules.CoverageIsComplete(snapshot, sources.ToDictionary(x => x.AccountId), BatchRules.Date(asOf));
        return snapshot with { Coverage = new SnapshotCoverage(complete, sources) };
    }

    private IEnumerable<SnapshotTransaction> Rows(Transaction t, string? importedKind, HashSet<Guid> accounts, HashSet<Guid> cards)
    {
        var date = BatchRules.Date(t.CompetenceDate);
        if (t.TransactionType == TransactionTypes.Transfer)
        {
            var amount = Minor(t.EffectiveAmount);
            var both = accounts.Contains(t.AccountId!.Value) && t.DestinationAccountId is { } d && accounts.Contains(d);
            var legKind = importedKind == "card_payment" && t.DestinationAccountId is { } paid && cards.Contains(paid) && !cards.Contains(t.AccountId.Value)
                ? "card_payment" : "transfer_internal";
            var transferId = both ? Pseudonym("trf", t.Id) : null;
            if (amount == 0)
                yield break;
            if (accounts.Contains(t.AccountId.Value))
                yield return new SnapshotTransaction(Pseudonym("tx", t.Id, "out"), Pseudonym("acc", t.AccountId.Value), date, legKind, -amount, transferId);
            if (t.DestinationAccountId is { } destination && accounts.Contains(destination))
                yield return new SnapshotTransaction(Pseudonym("tx", t.Id, "in"), Pseudonym("acc", destination), date, legKind, amount, transferId);
            yield break;
        }

        if (t.AccountId is not { } account || !accounts.Contains(account))
            yield break;
        var signed = Minor(t.SignedAmount());
        if (signed == 0)
            yield break;
        // The kind the statement gave, while the entry still is what the import made of it (the desktop may have
        // changed its type or sign since); otherwise the kind follows the domain type.
        var kind = importedKind is not null && DomainMapping.TypeOf(importedKind) == t.TransactionType
            && KindSign(importedKind, cards.Contains(account)) is var sign && (sign == 0 || Math.Sign(signed) == sign)
            ? importedKind
            : t.TransactionType switch
        {
            TransactionTypes.Income => "income",
            TransactionTypes.Expense => "expense",
            TransactionTypes.InvestmentBuy => "investment_contribution",
            TransactionTypes.InvestmentSell => "investment_withdrawal",
            TransactionTypes.InvestmentYield => "investment_income",
            _ => "adjustment",
        };
        yield return new SnapshotTransaction(Pseudonym("tx", t.Id), Pseudonym("acc", account), date, kind, signed);
    }

    private static int KindSign(string kind, bool card) => kind switch
    {
        "income" or "refund" or "investment_withdrawal" or "investment_income" => 1,
        "expense" or "investment_contribution" => -1,
        "card_payment" => card ? 1 : -1,
        _ => 0,
    };

    private string Pseudonym(string prefix, Guid id, string part = "")
    {
        var mac = HMACSHA256.HashData(pseudonymKey, Encoding.UTF8.GetBytes($"{prefix}|{id:D}|{part}"));
        return $"{prefix}_{Convert.ToHexStringLower(mac)[..16]}";
    }

    private static long Minor(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    private static string Timestamp(DateTimeOffset instant) => instant.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static string AccountType(string type) => type switch
    {
        "checking" or "savings" or "credit_card" or "investment" => type,
        "wallet" or "cash" => "cash",
        _ => "other",
    };

    private static string PositionClass(string assetType) => assetType.Trim().ToLowerInvariant() switch
    {
        "cdb" or "tesouro" or "lci" or "lca" or "rdb" or "debenture" or "cri" or "cra" or "poupanca" => "fixed_income",
        "stock" or "etf" or "fii" or "bdr" => "stock",
        "fund" => "fund",
        "crypto" => "crypto",
        _ => "other",
    };
}
