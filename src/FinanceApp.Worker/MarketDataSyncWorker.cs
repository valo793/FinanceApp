using FinanceApp.Infrastructure.Services;

namespace FinanceApp.Worker;

/// <summary>Wakes up often so a new ticker gets its history soon; series that are up to date are skipped.</summary>
public sealed class MarketDataSyncWorker(IServiceScopeFactory serviceScopeFactory, ILogger<MarketDataSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceScopeFactory.CreateScope();
                var fetched = await scope.ServiceProvider.GetRequiredService<MarketDataSync>().RunAsync(stoppingToken);
                if (fetched > 0)
                    logger.LogInformation("Market data sync fetched {Count} series", fetched);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Market data sync failed");
            }

            await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
        }
    }
}
