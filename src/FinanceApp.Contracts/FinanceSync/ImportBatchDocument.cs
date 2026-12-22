using System.Text.Json.Serialization;

namespace FinanceApp.Contracts.FinanceSync;

// Finance Sync import batch v1 (docs/finance-sync/contracts/import-batch.v1.schema.json), snake_case on the wire.
// Every member is nullable so a malformed batch reaches the validator, which names what is missing.

public sealed class ImportBatchDocument
{
    [JsonPropertyName("schema_version")] public int? SchemaVersion { get; init; }
    [JsonPropertyName("format")] public string? Format { get; init; }
    [JsonPropertyName("idempotency_key")] public string? IdempotencyKey { get; init; }
    [JsonPropertyName("generated_at")] public DateTimeOffset? GeneratedAt { get; init; }
    [JsonPropertyName("owner_user_id")] public Guid? OwnerUserId { get; init; }
    [JsonPropertyName("account_id")] public Guid? AccountId { get; init; }
    [JsonPropertyName("account_type")] public string? AccountType { get; init; }
    [JsonPropertyName("currency")] public string? Currency { get; init; }
    [JsonPropertyName("minor_unit_exponent")] public int? MinorUnitExponent { get; init; }
    [JsonPropertyName("timezone")] public string? Timezone { get; init; }
    [JsonPropertyName("source")] public ImportSource? Source { get; init; }
    [JsonPropertyName("statement")] public ImportStatement? Statement { get; init; }
    [JsonPropertyName("entries")] public List<ImportBatchEntry>? Entries { get; init; }
    [JsonPropertyName("reconciliation")] public ImportReconciliation? Reconciliation { get; init; }
    [JsonPropertyName("proposed_status")] public string? ProposedStatus { get; init; }
    [JsonPropertyName("review_reasons")] public List<string>? ReviewReasons { get; init; }
    [JsonPropertyName("quality")] public ImportQuality? Quality { get; init; }
}

public sealed class ImportSource
{
    [JsonPropertyName("institution")] public string? Institution { get; init; }
    [JsonPropertyName("adapter")] public string? Adapter { get; init; }
    [JsonPropertyName("adapter_version")] public string? AdapterVersion { get; init; }
    [JsonPropertyName("file_sha256")] public string? FileSha256 { get; init; }
    [JsonPropertyName("binding_id")] public string? BindingId { get; init; }
    [JsonPropertyName("message_ref")] public string? MessageRef { get; init; }
    [JsonPropertyName("received_at")] public DateTimeOffset? ReceivedAt { get; init; }
}

public sealed class ImportStatement
{
    [JsonPropertyName("period_start")] public DateOnly? PeriodStart { get; init; }
    [JsonPropertyName("period_end")] public DateOnly? PeriodEnd { get; init; }
    [JsonPropertyName("period_source")] public string? PeriodSource { get; init; }
    [JsonPropertyName("opening_balance_minor")] public long? OpeningBalanceMinor { get; init; }
    [JsonPropertyName("closing_balance_minor")] public long? ClosingBalanceMinor { get; init; }
}

public sealed class ImportBatchEntry
{
    [JsonPropertyName("entry_id")] public string? EntryId { get; init; }
    [JsonPropertyName("dedupe_key")] public string? DedupeKey { get; init; }
    [JsonPropertyName("external_id")] public string? ExternalId { get; init; }
    [JsonPropertyName("fingerprint")] public string? Fingerprint { get; init; }
    [JsonPropertyName("occurrence")] public int? Occurrence { get; init; }
    [JsonPropertyName("posted_date")] public DateOnly? PostedDate { get; init; }
    [JsonPropertyName("value_date")] public DateOnly? ValueDate { get; init; }
    [JsonPropertyName("amount_minor")] public long? AmountMinor { get; init; }
    [JsonPropertyName("kind")] public string? Kind { get; init; }
    [JsonPropertyName("description_raw")] public string? DescriptionRaw { get; init; }
    [JsonPropertyName("description_normalized")] public string? DescriptionNormalized { get; init; }
    [JsonPropertyName("counterparty_account_id")] public Guid? CounterpartyAccountId { get; init; }
    [JsonPropertyName("reverses_entry_id")] public string? ReversesEntryId { get; init; }
    [JsonPropertyName("classification")] public ImportClassification? Classification { get; init; }
    [JsonPropertyName("provenance")] public ImportProvenance? Provenance { get; init; }
}

public sealed class ImportClassification
{
    [JsonPropertyName("method")] public string? Method { get; init; }
    [JsonPropertyName("rule_id")] public string? RuleId { get; init; }
}

public sealed class ImportProvenance
{
    [JsonPropertyName("file_sha256")] public string? FileSha256 { get; init; }
    [JsonPropertyName("row_number")] public int? RowNumber { get; init; }
    [JsonPropertyName("row_sha256")] public string? RowSha256 { get; init; }
}

public sealed class ImportReconciliation
{
    [JsonPropertyName("status")] public string? Status { get; init; }
    [JsonPropertyName("sum_minor")] public long? SumMinor { get; init; }
    [JsonPropertyName("computed_closing_minor")] public long? ComputedClosingMinor { get; init; }
    [JsonPropertyName("expected_closing_minor")] public long? ExpectedClosingMinor { get; init; }
    [JsonPropertyName("difference_minor")] public long? DifferenceMinor { get; init; }
}

public sealed class ImportQuality
{
    [JsonPropertyName("rows_read")] public int? RowsRead { get; init; }
    [JsonPropertyName("rows_accepted")] public int? RowsAccepted { get; init; }
    [JsonPropertyName("rows_rejected")] public int? RowsRejected { get; init; }
}

/// <summary>Answer of the import endpoint for one batch; the same answer is replayed for the same idempotency key.</summary>
public sealed class ImportResultDto
{
    [JsonPropertyName("idempotency_key")] public string IdempotencyKey { get; init; } = string.Empty;
    [JsonPropertyName("mode")] public string Mode { get; init; } = string.Empty;

    /// <summary>imported, rejected or pending_review; a dry run that would import answers validated.</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;
    [JsonPropertyName("replayed")] public bool Replayed { get; init; }
    [JsonPropertyName("inserted")] public int Inserted { get; init; }
    [JsonPropertyName("skipped")] public int Skipped { get; init; }
    [JsonPropertyName("linked")] public int Linked { get; init; }
    [JsonPropertyName("reasons")] public IReadOnlyList<string> Reasons { get; init; } = [];
    [JsonPropertyName("batch_id")] public Guid? BatchId { get; init; }
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; init; }
}
