using FinanceApp.Contracts.Analytics;

namespace FinanceApp.Application.Abstractions;

/// <param name="Months">Calendar months, the current one included; 0 means since the first record.</param>
public sealed record AnalyticsFilter(int Months, string? AssetType = null, string? Institution = null, Guid? InvestmentId = null);

public interface IAnalyticsService
{
    Task<AnalyticsOverviewDto> GetOverviewAsync(Guid userId, int months, CancellationToken cancellationToken);
    Task<PortfolioPerformanceDto> GetPerformanceAsync(Guid userId, AnalyticsFilter filter, CancellationToken cancellationToken);
    Task<PortfolioComparisonDto> GetComparisonAsync(Guid userId, AnalyticsFilter filter, CancellationToken cancellationToken);
    Task<WatchlistAnalyticsDto> GetWatchlistAsync(Guid userId, int months, CancellationToken cancellationToken);
    Task<GoalProjectionDto> GetProjectionAsync(Guid userId, CancellationToken cancellationToken);
    Task<ProjectionSettingsDto> GetProjectionSettingsAsync(Guid userId, CancellationToken cancellationToken);
    Task<ProjectionSettingsDto> SaveProjectionSettingsAsync(Guid userId, ProjectionSettingsDto settings, CancellationToken cancellationToken);
}
