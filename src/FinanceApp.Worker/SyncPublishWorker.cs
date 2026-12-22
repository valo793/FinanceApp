using FinanceApp.Application.Abstractions;
using FinanceApp.Infrastructure.FinanceSync;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace FinanceApp.Worker;

/// <summary>
/// Publishes the mobile snapshot once per FinanceSync:Publisher:IntervalSeconds when there is a new revision (FS-03).
/// Off unless FinanceSync:Publisher:Enabled is true.
/// </summary>
public sealed class SyncPublishWorker(IServiceScopeFactory serviceScopeFactory, IOptions<PublisherOptions> options, ILogger<SyncPublishWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
            return;
        logger.LogInformation("Sync publish worker started, every {Seconds} s.", settings.IntervalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceScopeFactory.CreateScope();
                var services = scope.ServiceProvider;
                await new SyncPublisher(services.GetRequiredService<FinanceDbContext>(), services.GetRequiredService<IClock>(), settings,
                    services.GetRequiredService<ILogger<SyncPublisher>>()).PublishAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The exception type only: messages of lower layers are not trusted to be free of data.
                logger.LogError("Sync publish worker loop failed: {Error}", ex.GetType().Name);
            }

            await Task.Delay(TimeSpan.FromSeconds(settings.IntervalSeconds), stoppingToken);
        }
    }
}
