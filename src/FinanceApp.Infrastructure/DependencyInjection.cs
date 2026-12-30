using FinanceApp.Application.Abstractions;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceApp.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<FinanceDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection")));

        services.AddScoped<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddSingleton<Security.MfaSecretProtector>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IWalletService, WalletService>();
        services.AddScoped<IRecurringService, RecurringService>();
        services.AddScoped<RecurringMaterializer>();
        services.AddScoped<SnapshotRecorder>();
        services.AddScoped<ICustodyService, CustodyService>();
        services.AddScoped<AnalyticsBackfill>();
        services.AddScoped<PortfolioHistoryLoader>();
        services.AddScoped<QuotedPrices>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<IInvestmentService, InvestmentService>();
        services.AddScoped<IUserPreferenceService, UserPreferenceService>();
        services.AddScoped<IImportBatchService, FinanceSync.ImportBatchService>();
        services.AddTransient<RetryAfterHandler>();
        services.AddHttpClient<YahooFinancePriceService>().AddHttpMessageHandler<RetryAfterHandler>();
        services.AddSingleton(new TreasuryPriceCache(TimeProvider.System));
        services.AddHttpClient<TreasuryPriceSource>().AddHttpMessageHandler<RetryAfterHandler>();
        services.AddTransient<IAssetPriceService, MarketPriceRouter>();
        services.AddTransient<IMarketQuoteSource, MarketPriceRouter>();
        services.AddHttpClient<IIndexRateSource, CentralBankRateSource>().AddHttpMessageHandler<RetryAfterHandler>();
        services.AddScoped<MarketDataSync>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserContext, CurrentUserContext>();

        return services;
    }
}

