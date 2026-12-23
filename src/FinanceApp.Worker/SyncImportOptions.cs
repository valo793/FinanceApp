namespace FinanceApp.Worker;

public sealed class SyncImportOptions
{
    public bool Enabled { get; set; }
    public Guid UserId { get; set; }
    public Guid[] AllowedAccountIds { get; set; } = [];
    public string GoldDirectory { get; set; } = "";
    public string StateDirectory { get; set; } = "";
    public int IntervalSeconds { get; set; } = 30;
    public int MaxAttempts { get; set; } = 5;
    public int InitialBackoffSeconds { get; set; } = 30;
    public int MaxBackoffSeconds { get; set; } = 900;

    internal bool IsValid() =>
        UserId != Guid.Empty && AllowedAccountIds.Length > 0 && !AllowedAccountIds.Contains(Guid.Empty)
        && !string.IsNullOrWhiteSpace(GoldDirectory) && !string.IsNullOrWhiteSpace(StateDirectory)
        && IntervalSeconds > 0 && MaxAttempts > 0
        && InitialBackoffSeconds > 0 && MaxBackoffSeconds >= InitialBackoffSeconds;
}
