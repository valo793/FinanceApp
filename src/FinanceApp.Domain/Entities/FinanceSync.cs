namespace FinanceApp.Domain.Entities;

/// <summary>One statement batch (contract v1) received for an account. The idempotency key answers every resend.</summary>
public sealed class ImportBatch
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid UserId { get; private set; }
    public Guid AccountId { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public string FileSha256 { get; private set; } = string.Empty;
    public string Adapter { get; private set; } = string.Empty;
    public string AdapterVersion { get; private set; } = string.Empty;
    public string BindingId { get; private set; } = string.Empty;
    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }
    public string PeriodSource { get; private set; } = string.Empty;
    public string ReconciliationStatus { get; private set; } = string.Empty;

    /// <summary>imported, rejected or pending_review (received and validated never outlive the request).</summary>
    public string Status { get; private set; } = string.Empty;
    public int Inserted { get; private set; }
    public int Skipped { get; private set; }
    public int Linked { get; private set; }

    /// <summary>JSON array of review reasons or validation errors.</summary>
    public string Reasons { get; private set; } = "[]";
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;

    private ImportBatch() { }

    public ImportBatch(Guid userId, Guid accountId, string idempotencyKey, string fileSha256, string adapter, string adapterVersion,
        string bindingId, DateOnly periodStart, DateOnly periodEnd, string periodSource, string reconciliationStatus,
        string status, int inserted, int skipped, int linked, string reasons)
    {
        UserId = userId;
        AccountId = accountId;
        IdempotencyKey = idempotencyKey;
        FileSha256 = fileSha256;
        Adapter = adapter;
        AdapterVersion = adapterVersion;
        BindingId = bindingId;
        PeriodStart = periodStart;
        PeriodEnd = periodEnd;
        PeriodSource = periodSource;
        ReconciliationStatus = reconciliationStatus;
        Status = status;
        Inserted = inserted;
        Skipped = skipped;
        Linked = linked;
        Reasons = reasons;
    }
}

/// <summary>
/// A statement line already taken in, keyed by (account, dedupe key). Holds the accounting content so a resend with
/// the same key and other content is a conflict, and the contract kind the domain type cannot carry (refund, card
/// payment, investment movements).
/// </summary>
public sealed class ImportEntry
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid UserId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid BatchId { get; private set; }
    public Guid TransactionId { get; private set; }
    public string DedupeKey { get; private set; } = string.Empty;
    public string EntryId { get; private set; } = string.Empty;
    public string Kind { get; private set; } = string.Empty;
    public DateOnly PostedDate { get; private set; }
    public long AmountMinor { get; private set; }
    public Guid? CounterpartyAccountId { get; private set; }
    public string? ReversesEntryId { get; private set; }
    public bool HasExternalId { get; private set; }

    /// <summary>The statement covered the whole posted day (CONVENTIONS.md 3), so a fingerprint repeat is provable.</summary>
    public bool FullDay { get; private set; }
    public string FileSha256 { get; private set; } = string.Empty;

    /// <summary>True when this line settled a transfer created from the other account's statement.</summary>
    public bool Linked { get; private set; }

    private ImportEntry() { }

    public ImportEntry(Guid userId, Guid accountId, Guid batchId, Guid transactionId, string dedupeKey, string entryId, string kind,
        DateOnly postedDate, long amountMinor, Guid? counterpartyAccountId, string? reversesEntryId, bool hasExternalId,
        bool fullDay, string fileSha256, bool linked)
    {
        UserId = userId;
        AccountId = accountId;
        BatchId = batchId;
        TransactionId = transactionId;
        DedupeKey = dedupeKey;
        EntryId = entryId;
        Kind = kind;
        PostedDate = postedDate;
        AmountMinor = amountMinor;
        CounterpartyAccountId = counterpartyAccountId;
        ReversesEntryId = reversesEntryId;
        HasExternalId = hasExternalId;
        FullDay = fullDay;
        FileSha256 = fileSha256;
        Linked = linked;
    }
}

/// <summary>Per-user change counter for the mobile snapshot: Revision grows with every committed change of money data.</summary>
public sealed class SyncState
{
    public Guid UserId { get; private set; }
    public long Revision { get; private set; }
    public long PublishedRevision { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    private SyncState() { }
}

/// <summary>One committed change of a user's money data, written in the same database transaction as the change.</summary>
public sealed class SyncOutboxEntry
{
    public long Id { get; private set; }
    public Guid UserId { get; private set; }
    public long Revision { get; private set; }

    /// <summary>Comma-separated entity names that changed (no values, no identifiers of the rows).</summary>
    public string Changes { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? PublishedAt { get; private set; }

    private SyncOutboxEntry() { }

    public SyncOutboxEntry(Guid userId, long revision, string changes)
    {
        UserId = userId;
        Revision = revision;
        Changes = changes;
    }
}
