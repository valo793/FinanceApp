using FinanceApp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Persistence;

/// <summary>
/// Writes that change more than one row of a user's money (entry, cached balances, position) go through here.
/// </summary>
public static class UserWrites
{
    /// <summary>
    /// Runs the command as one database transaction, after any other command of the same user that started first,
    /// so a failure in the middle saves nothing and two entries at once both reach the balance.
    /// </summary>
    public static async Task<T> InUserTransactionAsync<T>(this FinanceDbContext db, Guid userId, Func<Task<T>> command, CancellationToken ct)
    {
        // The in-memory provider used by unit tests has neither transactions nor locks.
        if (!db.Database.IsRelational())
            return await command();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey(userId)})", ct);
        var result = await command();
        await transaction.CommitAsync(ct);
        return result;
    }

    public static async Task InUserTransactionAsync(this FinanceDbContext db, Guid userId, Func<Task> command, CancellationToken ct) =>
        await db.InUserTransactionAsync(userId, async () => { await command(); return true; }, ct);

    /// <summary>
    /// Saves the entity only if it is still at the version the client read; otherwise SaveChanges throws
    /// <see cref="DbUpdateConcurrencyException"/>, which the API answers with 409.
    /// </summary>
    public static void ExpectVersion(this FinanceDbContext db, BaseEntity entity, long version) =>
        db.Entry(entity).Property(x => x.LockVersion).OriginalValue = version;

    private static long LockKey(Guid userId)
    {
        var bytes = userId.ToByteArray();
        return BitConverter.ToInt64(bytes, 0) ^ BitConverter.ToInt64(bytes, 8);
    }
}
