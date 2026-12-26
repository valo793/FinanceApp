using System.Text.Json.Serialization;

namespace FinanceApp.Infrastructure.FinanceSync;

// Mobile snapshot v1 (docs/finance-sync/contracts/mobile-snapshot.v1.schema.json). Closed by construction: these types
// have no field for a name, description, document, account number or credential.

public sealed record MobileSnapshot(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("revision")] long Revision,
    [property: JsonPropertyName("generated_at")] string GeneratedAt,
    [property: JsonPropertyName("data_as_of")] string DataAsOf,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("minor_unit_exponent")] int MinorUnitExponent,
    [property: JsonPropertyName("basis")] string Basis,
    [property: JsonPropertyName("period")] SnapshotPeriod Period,
    [property: JsonPropertyName("accounts")] IReadOnlyList<SnapshotAccount> Accounts,
    [property: JsonPropertyName("transactions")] IReadOnlyList<SnapshotTransaction> Transactions,
    [property: JsonPropertyName("positions")] IReadOnlyList<SnapshotPosition> Positions,
    [property: JsonPropertyName("positions_complete")] bool PositionsComplete,
    [property: JsonPropertyName("goals")] IReadOnlyList<SnapshotGoal> Goals,
    [property: JsonPropertyName("coverage")] SnapshotCoverage Coverage);

public sealed record SnapshotPeriod([property: JsonPropertyName("start")] string Start, [property: JsonPropertyName("end")] string End);

public sealed record SnapshotAccount(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("include_in_net_worth")] bool IncludeInNetWorth,
    [property: JsonPropertyName("opening_date")] string OpeningDate,
    [property: JsonPropertyName("opening_balance_minor")] long OpeningBalanceMinor,
    [property: JsonPropertyName("reconciled")] bool Reconciled);

public sealed record SnapshotTransaction(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("account_id")] string AccountId,
    [property: JsonPropertyName("date")] string Date,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("amount_minor")] long AmountMinor,
    [property: JsonPropertyName("transfer_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TransferId = null);

public sealed record SnapshotPosition(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("class")] string Class,
    [property: JsonPropertyName("value_minor")] long ValueMinor,
    [property: JsonPropertyName("as_of")] string AsOf,
    [property: JsonPropertyName("stale")] bool Stale);

public sealed record SnapshotGoal(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("metric")] string Metric,
    [property: JsonPropertyName("target_minor")] long TargetMinor);

public sealed record SnapshotCoverage(
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("sources")] IReadOnlyList<SnapshotSource> Sources);

public sealed record SnapshotSource(
    [property: JsonPropertyName("account_id")] string AccountId,
    [property: JsonPropertyName("covered_through")] string CoveredThrough,
    [property: JsonPropertyName("status")] string Status);
