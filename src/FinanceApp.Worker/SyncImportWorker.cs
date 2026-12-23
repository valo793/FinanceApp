using System.Text.Json;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.FinanceSync;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FinanceApp.Worker;

public sealed class SyncImportWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<SyncImportOptions> options,
    ILogger<SyncImportWorker> logger,
    TimeProvider timeProvider) : BackgroundService
{
    private const int MaxBatchBytes = 16 * 1024 * 1024;
    private readonly SyncImportOptions _settings = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.Enabled)
            return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCycleAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError("Sync import cycle failed: {Status}", "cycle_error");
            }

            await Task.Delay(TimeSpan.FromSeconds(_settings.IntervalSeconds), timeProvider, stoppingToken);
        }
    }

    public async Task RunCycleAsync(CancellationToken cancellationToken)
    {
        if (!_settings.Enabled)
            return;
        if (!_settings.IsValid())
            throw new InvalidOperationException("Invalid automatic import configuration.");

        var stateDirectory = Path.Combine(_settings.StateDirectory, _settings.UserId.ToString("N"));
        Directory.CreateDirectory(stateDirectory);

        var batches = new DirectoryInfo(_settings.GoldDirectory).EnumerateFiles("*.json")
            .Where(file => IsKey(Path.GetFileNameWithoutExtension(file.Name)) && IsRegular(file.Attributes))
            .OrderBy(file => file.LastWriteTimeUtc)
            .ThenBy(file => file.Name, StringComparer.Ordinal);

        foreach (var file in batches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = Path.GetFileNameWithoutExtension(file.Name);
            var statePath = Path.Combine(stateDirectory, file.Name);
            var previous = await ReadStateAsync(statePath, cancellationToken);
            if (previous is not null &&
                (previous.Status != "retry" || previous.NextAttemptAt > timeProvider.GetUtcNow()))
                continue;

            var attempts = (previous?.Attempts ?? 0) + 1;
            Attempt outcome;
            try
            {
                outcome = await ProcessAsync(file, key, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var (status, reason, retryable) = Classify(ex);
                outcome = new(retryable && attempts >= _settings.MaxAttempts ? "failed" : status, reason);
            }

            var now = timeProvider.GetUtcNow();
            var nextAttempt = outcome.Status == "retry" ? now + Backoff(attempts) : (DateTimeOffset?)null;
            await WriteStateAsync(statePath,
                new(outcome.Status, attempts, outcome.Reason, now, outcome.Revision, nextAttempt), cancellationToken);
            logger.LogInformation(
                "Sync import {Key} {Status}, attempts {Attempts}, inserted {Inserted}, skipped {Skipped}, linked {Linked}",
                key[..12], outcome.Status, attempts, outcome.Result?.Inserted ?? 0, outcome.Result?.Skipped ?? 0,
                outcome.Result?.Linked ?? 0);
        }
    }

    private async Task<Attempt> ProcessAsync(FileInfo file, string key, CancellationToken ct)
    {
        file.Refresh();
        if (!IsRegular(file.Attributes))
            return new("rejected", "invalid_file");

        // Read at most one byte past the cap, even if the file grows while open.
        await using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var length = stream.Length;
        if (length > MaxBatchBytes)
            return new("rejected", "file_too_large");

        var bytes = new byte[(int)length + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, ct);
        if (count != length)
            throw new IOException("Gold file changed while reading.");

        var batch = JsonSerializer.Deserialize<ImportBatchDocument>(bytes.AsSpan(0, count));
        if (batch?.IdempotencyKey != key)
            return new("rejected", "invalid_key");
        if (batch.OwnerUserId != _settings.UserId)
            return new("rejected", "owner_mismatch");
        if (batch.AccountId is not { } account || !_settings.AllowedAccountIds.Contains(account))
            return new("rejected", "account_not_allowed");

        await using var scope = scopeFactory.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IImportBatchService>();
        ImportResultDto? result = null;
        try
        {
            result = await service.StatusAsync(_settings.UserId, key, ct);
        }
        catch (KeyNotFoundException)
        {
            // This key has no committed result for the configured user.
        }

        if (result is not null)
            return await RecordResultAsync(result, replayed: true, scope.ServiceProvider, ct);

        result = await service.SubmitAsync(_settings.UserId, batch, "dry_run", ct);
        if (result.Status == "validated" && !result.Replayed)
            result = await service.SubmitAsync(_settings.UserId, batch, "import", ct);
        return await RecordResultAsync(result, result.Replayed, scope.ServiceProvider, ct);
    }

    private async Task<Attempt> RecordResultAsync(ImportResultDto result, bool replayed, IServiceProvider services, CancellationToken ct)
    {
        switch (result.Status)
        {
            case "imported":
                var revision = await services.GetRequiredService<FinanceDbContext>().SyncStates.AsNoTracking()
                    .Where(state => state.UserId == _settings.UserId)
                    .Select(state => state.Revision).SingleAsync(ct);
                return new(replayed ? "replayed" : "imported", "imported", revision, result);
            case "pending_review":
            case "rejected":
                return new(replayed ? "replayed" : result.Status, result.Status, Result: result);
            default:
                return new("failed", "unexpected_result");
        }
    }

    private static (string Status, string Reason, bool Retryable) Classify(Exception ex) => ex switch
    {
        JsonException => ("rejected", "invalid_json", false),
        UnauthorizedAccessException => ("rejected", "access_denied", false),
        FluentValidation.ValidationException => ("rejected", "invalid_batch", false),
        IOException => ("retry", "file_io", true),
        _ when IsTransient(ex) => ("retry", "transient_error", true),
        _ => ("failed", "unexpected_error", false)
    };

    private static bool IsTransient(Exception ex) =>
        ex is TimeoutException or NpgsqlException { IsTransient: true }
        || ex.InnerException is { } inner && IsTransient(inner);

    private TimeSpan Backoff(int attempts) => TimeSpan.FromSeconds(
        Math.Min(_settings.MaxBackoffSeconds, _settings.InitialBackoffSeconds * Math.Pow(2, attempts - 1)));

    private static bool IsKey(string key) => key.Length == 64 && key.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsRegular(FileAttributes attributes) =>
        (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;

    private static async Task<ImportState?> ReadStateAsync(string path, CancellationToken ct)
    {
        FileStream stream;
        try
        {
            stream = File.OpenRead(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }

        await using (stream)
        {
            return await JsonSerializer.DeserializeAsync<ImportState>(stream, cancellationToken: ct)
                ?? throw new JsonException("Missing import state.");
        }
    }

    private static async Task WriteStateAsync(string path, ImportState state, CancellationToken ct)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, state, cancellationToken: ct);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private sealed record Attempt(string Status, string Reason, long? Revision = null, ImportResultDto? Result = null);
    private sealed record ImportState(
        string Status, int Attempts, string LastReason, DateTimeOffset UpdatedAt, long? Revision, DateTimeOffset? NextAttemptAt);
}
