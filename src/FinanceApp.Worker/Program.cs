using FinanceApp.Infrastructure;
using FinanceApp.Infrastructure.Configuration;
using FinanceApp.Worker;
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

builder.Services.AddSerilog(config => config.WriteTo.Console());

var host = builder.Build();
await host.RunAsync();
