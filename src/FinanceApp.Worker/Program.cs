using FinanceApp.Infrastructure;
using FinanceApp.Infrastructure.Configuration;
using FinanceApp.Worker;
using Microsoft.Extensions.Options;
using Serilog;

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration.LoadFileSecret("ConnectionStrings:DefaultConnection");

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHostedService<RecurringMaterializationWorker>();
builder.Services.AddHostedService<SnapshotWorker>();
builder.Services.AddHostedService<AssetPriceSyncWorker>();
builder.Services.AddHostedService<MarketDataSyncWorker>();
builder.Services.Configure<FinanceApp.Infrastructure.FinanceSync.PublisherOptions>(builder.Configuration.GetSection("FinanceSync:Publisher"));
builder.Services.AddHostedService<SyncPublishWorker>();

var autoImport = builder.Configuration.GetSection("FinanceSync:Import:Auto");
builder.Services.AddOptions<SyncImportOptions>()
    .Bind(autoImport)
    .PostConfigure(settings =>
    {
        if (settings.Enabled && autoImport["AllowedAccountIdsCsv"] is { Length: > 0 } csv)
            settings.AllowedAccountIds = csv.Split(',', StringSplitOptions.TrimEntries)
                .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty).ToArray();
    })
    .Validate(settings => !settings.Enabled || settings.IsValid(), "Invalid FinanceSync:Import:Auto configuration.")
    .Validate<IOptions<FinanceApp.Infrastructure.FinanceSync.PublisherOptions>>((settings, publisher) =>
        !settings.Enabled || !publisher.Value.Enabled || settings.UserId == publisher.Value.UserId,
        "Finance Sync import and publisher must use the same user.")
    .ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<SyncImportWorker>();

builder.Services.AddSerilog(config => config.WriteTo.Console());

var host = builder.Build();
await host.RunAsync();
