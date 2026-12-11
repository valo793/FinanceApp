namespace FinanceApp.Domain.Entities;

/// <summary>Result of the last synchronisation of a market symbol or index.</summary>
public sealed class MarketSyncState
{
    public string SeriesKey { get; private set; } = string.Empty;
    public DateTimeOffset? LastAttemptAt { get; private set; }
    public DateTimeOffset? LastSuccessAt { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>Oldest date already requested. The series itself may start later.</summary>
    public DateOnly? CoveredFrom { get; private set; }

    private MarketSyncState() { }

    public MarketSyncState(string seriesKey) => SeriesKey = seriesKey;

    public void Succeeded(DateTimeOffset at, DateOnly requestedFrom)
    {
        LastAttemptAt = at;
        LastSuccessAt = at;
        LastError = null;
        if (CoveredFrom is null || requestedFrom < CoveredFrom)
            CoveredFrom = requestedFrom;
    }

    public void Failed(DateTimeOffset at, string error)
    {
        LastAttemptAt = at;
        LastError = error.Length > 500 ? error[..500] : error;
    }
}
