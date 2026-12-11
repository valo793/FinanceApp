using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Analytics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinanceApp.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/analytics")]
public sealed class AnalyticsController(IAnalyticsService analytics, ICurrentUserContext currentUser, IAuditService auditService) : ControllerBase
{
    [HttpGet("overview")]
    public async Task<AnalyticsOverviewDto> Overview(CancellationToken cancellationToken, [FromQuery] int months = 12) =>
        await analytics.GetOverviewAsync(currentUser.UserId, months, cancellationToken);

    [HttpGet("performance")]
    public async Task<PortfolioPerformanceDto> Performance([FromQuery] string? assetType, [FromQuery] string? institution, [FromQuery] Guid? investmentId, CancellationToken cancellationToken, [FromQuery] int months = 12) =>
        await analytics.GetPerformanceAsync(currentUser.UserId, new(months, assetType, institution, investmentId), cancellationToken);

    [HttpGet("comparison")]
    public async Task<PortfolioComparisonDto> Comparison([FromQuery] string? assetType, [FromQuery] string? institution, [FromQuery] Guid? investmentId, CancellationToken cancellationToken, [FromQuery] int months = 12) =>
        await analytics.GetComparisonAsync(currentUser.UserId, new(months, assetType, institution, investmentId), cancellationToken);

    [HttpGet("watchlist")]
    public async Task<WatchlistAnalyticsDto> Watchlist(CancellationToken cancellationToken, [FromQuery] int months = 12) =>
        await analytics.GetWatchlistAsync(currentUser.UserId, months, cancellationToken);

    [HttpGet("projections")]
    public async Task<GoalProjectionDto> Projections(CancellationToken cancellationToken) =>
        await analytics.GetProjectionAsync(currentUser.UserId, cancellationToken);

    [HttpGet("projection-settings")]
    public async Task<ProjectionSettingsDto> ProjectionSettings(CancellationToken cancellationToken) =>
        await analytics.GetProjectionSettingsAsync(currentUser.UserId, cancellationToken);

    [HttpPut("projection-settings")]
    public async Task<ProjectionSettingsDto> SaveProjectionSettings([FromBody] ProjectionSettingsDto settings, CancellationToken cancellationToken)
    {
        var saved = await analytics.SaveProjectionSettingsAsync(currentUser.UserId, settings, cancellationToken);
        await auditService.WriteAsync(currentUser.UserId, "projection_settings.update", "user", currentUser.UserId, "success", "info", new { }, cancellationToken);
        return saved;
    }
}
