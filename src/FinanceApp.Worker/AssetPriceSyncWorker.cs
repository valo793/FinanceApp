using FinanceApp.Infrastructure.Services;

namespace FinanceApp.Worker;

/// <summary>
/// Keeps each asset's current price equal to its latest stored close in reais (see <see cref="QuotedPrices"/>).
/// It fetches nothing itself: quotes and exchange rates come from the market data worker, so every screen
/// reads one price.
/// </summary>
public sealed class AssetPriceSyncWorker(
    IServiceScopeFactory serviceScopeFactory,
    ILogger<AssetPriceSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Asset Price Sync worker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceScopeFactory.CreateScope();
                var changed = await scope.ServiceProvider.GetRequiredService<QuotedPrices>().StoreAsync(null, stoppingToken);
                if (changed > 0)
                    logger.LogInformation("Updated the current price of {Count} assets from the stored quotes.", changed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Asset Price Sync worker loop failed.");
            }

            await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
        }
    }
}
