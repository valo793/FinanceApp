using System.Collections.Concurrent;
using FinanceApp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Persistence;

/// <summary>
/// Outbox for the mobile snapshot (D-08). When a save adds, changes or deletes a user's money data, the user's
/// <see cref="SyncState.Revision"/> goes up by one and a <see cref="SyncOutboxEntry"/> is written, in the same database
/// transaction as the change: a rolled-back write leaves no revision behind, a committed one always has one. This
/// covers the API, the recurrence worker and the importer without touching each service.
/// </summary>
internal static class SyncRevisions
{
    // Entities whose changes can move a figure of the snapshot (balances, flows, positions, coverage).
    private static readonly Dictionary<Type, string> Watched = new()
    {
        [typeof(Transaction)] = "transaction",
        [typeof(Account)] = "account",
        [typeof(Investment)] = "investment",
        [typeof(InvestmentEvent)] = "investment_event",
        [typeof(InvestmentPriceMark)] = "price_mark",
        [typeof(RecurringTransaction)] = "recurring",
        [typeof(ImportBatch)] = "import",
    };

    public static async Task<int> SaveAsync(FinanceDbContext db, Func<Task<int>> save, CancellationToken ct)
    {
        // The in-memory provider used by unit tests has neither transactions nor SQL.
        if (!db.Database.IsRelational())
            return await save();

        var changes = ChangedUsers(db);
        if (changes.Count == 0 || !await HasSyncTablesAsync(db, ct))
            return await save();

        if (db.Database.CurrentTransaction is { } current)
            return await SaveWithRevisionAsync(db, current.TransactionId, changes, save, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var saved = await SaveWithRevisionAsync(db, transaction.TransactionId, changes, save, ct);
        await transaction.CommitAsync(ct);
        return saved;
    }

    private static async Task<int> SaveWithRevisionAsync(FinanceDbContext db, Guid transactionId,
        Dictionary<Guid, SortedSet<string>> changes, Func<Task<int>> save, CancellationToken ct)
    {
        if (db.RevisedInTransaction.Transaction != transactionId)
            db.RevisedInTransaction = (transactionId, []);

        var added = new List<SyncOutboxEntry>();
        try
        {
            // One revision per user per database transaction, however many saves it takes.
            foreach (var (userId, entities) in changes.Where(x => !db.RevisedInTransaction.Users.Contains(x.Key)))
            {
                // The upsert locks the user's row until commit, so concurrent writers get consecutive revisions.
                var revision = (await db.Database.SqlQuery<long>($"""
                    INSERT INTO sync_state ("UserId", "Revision", "PublishedRevision", "UpdatedAt")
                    VALUES ({userId}, 1, 0, now())
                    ON CONFLICT ("UserId") DO UPDATE SET "Revision" = sync_state."Revision" + 1, "UpdatedAt" = now()
                    RETURNING "Revision" AS "Value"
                    """).ToListAsync(ct))[0];
                var entry = new SyncOutboxEntry(userId, revision, string.Join(",", entities));
                db.SyncOutbox.Add(entry);
                added.Add(entry);
                db.RevisedInTransaction.Users.Add(userId);
            }

            return await save();
        }
        catch
        {
            // The database transaction rolls back with the failure: forget what was planned inside it.
            foreach (var entry in added)
                db.Entry(entry).State = EntityState.Detached;
            db.RevisedInTransaction = default;
            throw;
        }
    }

    // Databases known to have sync_state. A database still before the AddFinanceSync migration (deploy order, an
    // old-schema test) saves as before; it is asked again on each save until the table appears.
    private static readonly ConcurrentDictionary<string, bool> Migrated = new();

    private static async Task<bool> HasSyncTablesAsync(FinanceDbContext db, CancellationToken ct)
    {
        var key = db.Database.GetConnectionString() ?? string.Empty;
        if (Migrated.ContainsKey(key))
            return true;
        var present = (await db.Database.SqlQuery<bool>($"SELECT to_regclass('sync_state') IS NOT NULL AS \"Value\"").ToListAsync(ct))[0];
        if (present)
            Migrated[key] = true;
        return present;
    }

    private static Dictionary<Guid, SortedSet<string>> ChangedUsers(FinanceDbContext db)
    {
        var users = new Dictionary<Guid, SortedSet<string>>();
        foreach (var entry in db.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)
                || !Watched.TryGetValue(entry.Metadata.ClrType, out var name))
                continue;

            var property = entry.Property("UserId");
            var userId = (Guid)(entry.State == EntityState.Deleted ? property.OriginalValue : property.CurrentValue)!;
            if (!users.TryGetValue(userId, out var set))
                users[userId] = set = [];
            set.Add(name);
        }
        return users;
    }
}
