namespace FinanceApp.Domain.Entities;

/// <summary>Result of the last synchronisation of a market symbol or index.</summary>
public sealed class MarketSyncState
{
    public string SeriesKey { get; private set; } = string.Empty;
    public DateTimeOffset LastAttemptAt { get; private set; }
    public DateTimeOffset? LastSuccessAt { get; private set; }
    public string? LastError { get; private set; }

    private MarketSyncState() { }

    public MarketSyncState(string seriesKey) => SeriesKey = seriesKey;

    public void Succeeded(DateTimeOffset at)
    {
        LastAttemptAt = at;
        LastSuccessAt = at;
        LastError = null;
    }

    public void Failed(DateTimeOffset at, string error)
    {
        LastAttemptAt = at;
        LastError = error.Length > 500 ? error[..500] : error;
    }
}
