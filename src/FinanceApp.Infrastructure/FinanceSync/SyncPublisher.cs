using System.Security.Cryptography;
using System.Text.Json;
using FinanceApp.Application.Abstractions;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>FinanceSync:Publisher. Keys live in files outside Git (base64url, 32 bytes); nothing here is a secret.</summary>
public sealed class PublisherOptions
{
    public bool Enabled { get; set; }
    public Guid UserId { get; set; }
    public string RepositoryUrl { get; set; } = string.Empty;
    public string Branch { get; set; } = "main";
    public string FilePath { get; set; } = "latest.enc";
    public string WorkDirectory { get; set; } = string.Empty;
    public string Kid { get; set; } = string.Empty;
    public string KeyFile { get; set; } = string.Empty;
    public string PseudonymKeyFile { get; set; } = string.Empty;

    /// <summary>Coalescing window: at most one publication per interval, of the latest revision.</summary>
    public int IntervalSeconds { get; set; } = 300;
    public int Attempts { get; set; } = 3;
    public int RetryDelaySeconds { get; set; } = 5;
    public int StaleDays { get; set; } = 5;
}

public sealed record PublishResult(string Status, long? Revision, int Attempts);

/// <summary>
/// Publishes the user's latest committed revision as latest.enc (FS-03). Only after the revision is committed (it
/// reads sync_state like any reader), only when it is newer than the published one, never over a newer remote
/// file, retried with backoff; a revision that fails stays unpublished for the next run. Logs carry statuses and
/// revision numbers only.
/// </summary>
public sealed class SyncPublisher(FinanceDbContext db, IClock clock, PublisherOptions options, ILogger<SyncPublisher> logger,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public async Task<PublishResult> PublishAsync(CancellationToken ct)
    {
        var state = await db.SyncStates.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == options.UserId, ct);
        if (state is null || state.Revision <= state.PublishedRevision)
            return Log(new PublishResult("no_change", state?.PublishedRevision, 0));

        var snapshot = await new SnapshotBuilder(db, clock, SyncEnvelope.LoadKey(options.PseudonymKeyFile), options.StaleDays)
            .BuildAsync(options.UserId, ct);
        if (snapshot is null)
            return Log(new PublishResult("no_change", null, 0));
        var problems = SnapshotRules.Errors(snapshot);
        if (problems.Count > 0)
        {
            logger.LogError("Sync snapshot of revision {Revision} failed {Count} checks, first: {Rule}", snapshot.Revision, problems.Count, problems[0]);
            return new PublishResult("invalid_snapshot", snapshot.Revision, 0);
        }

        var envelope = SyncEnvelope.Seal(JsonSerializer.SerializeToUtf8Bytes(snapshot), options.Kid,
            SyncEnvelope.LoadKey(options.KeyFile), snapshot.SchemaVersion, snapshot.Revision);
        var target = new GitSyncTarget(options.RepositoryUrl, options.Branch, options.FilePath, options.WorkDirectory);
        for (var attempt = 1; attempt <= options.Attempts; attempt++)
        {
            try
            {
                var remote = await target.FetchAsync(ct) is { } published ? SyncEnvelope.Header(published) : null;
                if (remote?.Revision > snapshot.Revision)
                    return Log(new PublishResult("remote_ahead", remote.Value.Revision, attempt));
                if (remote?.Revision == snapshot.Revision)
                {
                    // Pushed before, then stopped before recording it. Same revision with other bytes would be refused by the phone.
                    await MarkPublishedAsync(snapshot.Revision, ct);
                    return Log(new PublishResult("already_published", snapshot.Revision, attempt));
                }
                if (await target.PushAsync(envelope, snapshot.Revision, ct))
                {
                    await MarkPublishedAsync(snapshot.Revision, ct);
                    return Log(new PublishResult("published", snapshot.Revision, attempt));
                }
                logger.LogWarning("Sync push of revision {Revision} refused on attempt {Attempt}", snapshot.Revision, attempt);
            }
            catch (GitUnavailableException error)
            {
                logger.LogWarning("Sync repository unavailable on attempt {Attempt}: {Reason}", attempt, error.Message);
            }
            if (attempt < options.Attempts)
                await _delay(TimeSpan.FromSeconds(options.RetryDelaySeconds * Math.Pow(2, attempt - 1)), ct);
        }
        return Log(new PublishResult("failed", snapshot.Revision, options.Attempts));
    }

    private async Task MarkPublishedAsync(long revision, CancellationToken ct)
    {
        // Never lowers the published revision, whatever order two publishers finish in.
        await db.Database.ExecuteSqlAsync($"""
            UPDATE sync_state SET "PublishedRevision" = GREATEST("PublishedRevision", {revision}), "PublishedAt" = now()
            WHERE "UserId" = {options.UserId} AND "Revision" >= {revision}
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE sync_outbox SET "PublishedAt" = now() WHERE "UserId" = {options.UserId} AND "Revision" <= {revision} AND "PublishedAt" IS NULL
            """, ct);
    }

    private PublishResult Log(PublishResult result)
    {
        logger.LogInformation("Sync publish: {Status} revision {Revision} after {Attempts} attempt(s)", result.Status, result.Revision, result.Attempts);
        return result;
    }

    /// <summary>A fresh 32-byte key in base64url, for provisioning (sync key or pseudonym key).</summary>
    public static string NewKey() => SyncEnvelope.ToBase64Url(RandomNumberGenerator.GetBytes(32));
}
