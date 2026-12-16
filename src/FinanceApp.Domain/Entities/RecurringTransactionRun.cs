namespace FinanceApp.Domain.Entities;

public sealed class RecurringTransactionRun
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid RecurringTransactionId { get; private set; }
    public DateOnly ScheduledFor { get; private set; }
    public DateTimeOffset? ExecutedAt { get; private set; }
    public string Status { get; private set; } = "pending";
    public Guid? GeneratedTransactionId { get; private set; }
    public string? FailureReason { get; private set; }
    public int AttemptCount { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;

    private RecurringTransactionRun() { }

    public RecurringTransactionRun(Guid recurringTransactionId, DateOnly scheduledFor, string idempotencyKey)
    {
        RecurringTransactionId = recurringTransactionId;
        ScheduledFor = scheduledFor;
        IdempotencyKey = idempotencyKey;
    }

    public bool IsCompleted => Status == "completed";

    public void MarkSuccess(Guid transactionId, DateTimeOffset? at = null)
    {
        Status = "completed";
        GeneratedTransactionId = transactionId;
        ExecutedAt = at ?? DateTimeOffset.UtcNow;
    }

    public void MarkFailure(string reason, DateTimeOffset? at = null)
    {
        Status = "failed";
        FailureReason = reason;
        AttemptCount++;
        ExecutedAt = at ?? DateTimeOffset.UtcNow;
    }
}
