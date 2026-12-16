using FinanceApp.Infrastructure.Services;

namespace FinanceApp.Worker;

/// <summary>Records today's balances and investment values every hour (see <see cref="SnapshotRecorder"/>).</summary>
public sealed class SnapshotWorker(
    IServiceScopeFactory serviceScopeFactory,
    ILogger<SnapshotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Balance Snapshot worker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceScopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SnapshotRecorder>().RecordTodayAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Balance Snapshot worker loop failed.");
            }

            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }
}
