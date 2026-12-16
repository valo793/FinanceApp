using FinanceApp.Infrastructure.Services;

namespace FinanceApp.Worker;

public sealed class RecurringMaterializationWorker(
    IServiceScopeFactory serviceScopeFactory,
    ILogger<RecurringMaterializationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Recurring worker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceScopeFactory.CreateScope();
                var created = await scope.ServiceProvider.GetRequiredService<RecurringMaterializer>().RunDueAsync(stoppingToken);
                if (created > 0)
                    logger.LogInformation("Recurring worker created {Count} entries.", created);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Recurring worker loop failed.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
