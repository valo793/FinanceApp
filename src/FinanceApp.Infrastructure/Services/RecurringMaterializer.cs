using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinanceApp.Infrastructure.Services;

/// <summary>
/// Creates the entries of recurrences that are due, as the worker calls it every minute. Dates are São Paulo dates.
/// Every missed date is created, in order. A recurrence that fails is recorded and tried again later (after 1, 4,
/// 9... minutes, at most an hour apart); the others go on.
/// </summary>
public sealed class RecurringMaterializer(FinanceDbContext dbContext, IClock clock, ILogger<RecurringMaterializer> logger)
{
    // Bounds the work of one call for a series that is very far behind; the next call goes on from there.
    private const int MaxEntriesPerCall = 400;

    /// <returns>How many entries were created.</returns>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        var today = clock.Today();
        var due = await dbContext.RecurringTransactions
            .Where(x => x.IsActive && !x.IsPaused && x.NextRunDate <= today && (x.EndDate == null || x.NextRunDate <= x.EndDate))
            .Select(x => new { x.Id, x.UserId, x.NextRunDate })
            .ToListAsync(cancellationToken);
        var dueIds = due.Select(x => x.Id).ToList();
        var failures = await dbContext.RecurringTransactionRuns
            .Where(x => dueIds.Contains(x.RecurringTransactionId) && x.Status == "failed")
            .Select(x => new { x.RecurringTransactionId, x.ScheduledFor, x.AttemptCount, x.ExecutedAt })
            .ToListAsync(cancellationToken);

        var created = 0;
        foreach (var template in due)
        {
            var failure = failures.FirstOrDefault(x => x.RecurringTransactionId == template.Id && x.ScheduledFor >= template.NextRunDate);
            if (failure?.ExecutedAt is { } lastTry
                && clock.UtcNow - lastTry < TimeSpan.FromMinutes(Math.Min(60, failure.AttemptCount * failure.AttemptCount)))
                continue;

            try
            {
                created += await dbContext.InUserTransactionAsync(template.UserId,
                    () => MaterializeAsync(template.Id, today, cancellationToken), cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                dbContext.ChangeTracker.Clear();
                logger.LogError(exception, "Failed to materialize recurring transaction {RecurringTransactionId}", template.Id);
                await RecordFailureAsync(template.Id, exception, cancellationToken);
            }
            finally
            {
                dbContext.ChangeTracker.Clear();
            }
        }
        return created;
    }

    private async Task<int> MaterializeAsync(Guid id, DateOnly today, CancellationToken cancellationToken)
    {
        var template = await dbContext.RecurringTransactions.FirstAsync(x => x.Id == id, cancellationToken);
        template.AlignToSchedule();

        var created = 0;
        var confirmed = false;
        while (template.ShouldRunOn(today) && created < MaxEntriesPerCall)
        {
            var scheduledFor = template.NextRunDate;
            var run = await dbContext.RecurringTransactionRuns.FirstOrDefaultAsync(
                x => x.RecurringTransactionId == template.Id && x.ScheduledFor == scheduledFor, cancellationToken);

            // A date that already has its entry is only skipped; a failed one is tried again in the same row.
            if (run?.IsCompleted != true)
            {
                if (run is null)
                {
                    run = new RecurringTransactionRun(template.Id, scheduledFor, $"{template.Id:N}:{scheduledFor:yyyyMMdd}");
                    dbContext.RecurringTransactionRuns.Add(run);
                }

                var transaction = new Transaction(
                    template.UserId,
                    template.TransactionKind,
                    template.Description,
                    template.AutoConfirm ? TransactionStatuses.Confirmed : TransactionStatuses.Planned,
                    scheduledFor,
                    template.DefaultAmount,
                    template.AutoConfirm ? template.DefaultAmount : null,
                    template.CurrencyCode,
                    template.AccountId,
                    null,
                    template.TransactionKind == TransactionTypes.Income ? template.IncomeCategoryId : null,
                    template.TransactionKind == TransactionTypes.Expense ? template.ExpenseCategoryId : null,
                    scheduledFor,
                    template.AutoConfirm ? clock.UtcNow : null,
                    true,
                    recurringTransactionId: template.Id,
                    originType: "recurring");
                dbContext.Transactions.Add(transaction);
                run.MarkSuccess(transaction.Id, clock.UtcNow);
                created++;
                confirmed |= template.AutoConfirm;
            }

            template.Advance();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        // A confirmed entry changes the account balance, as it does when entered by hand.
        if (confirmed)
            await dbContext.RecalculateBalancesAsync(template.UserId, cancellationToken);
        return created;
    }

    private async Task RecordFailureAsync(Guid id, Exception exception, CancellationToken cancellationToken)
    {
        try
        {
            var template = await dbContext.RecurringTransactions.AsNoTracking().FirstAsync(x => x.Id == id, cancellationToken);
            var scheduledFor = template.FirstOnOrAfter(template.NextRunDate);
            var run = await dbContext.RecurringTransactionRuns.FirstOrDefaultAsync(
                x => x.RecurringTransactionId == id && x.ScheduledFor == scheduledFor, cancellationToken);
            if (run is null)
            {
                run = new RecurringTransactionRun(id, scheduledFor, $"{id:N}:{scheduledFor:yyyyMMdd}");
                dbContext.RecurringTransactionRuns.Add(run);
            }
            run.MarkFailure(exception.Message.Length > 300 ? exception.Message[..300] : exception.Message, clock.UtcNow);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception recordError) when (recordError is not OperationCanceledException)
        {
            logger.LogError(recordError, "Could not record the failure of recurring transaction {RecurringTransactionId}", id);
        }
    }
}
