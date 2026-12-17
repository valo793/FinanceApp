using FinanceApp.Contracts.Analytics;
using FinanceApp.Domain.Entities;

namespace FinanceApp.Application.Abstractions;

/// <summary>
/// Reconstructs investment positions from transaction history
/// using weighted average price (preço médio ponderado).
/// </summary>
public interface ICustodyService
{
    /// <summary>
    /// Recalculates quantity and average price of an investment from confirmed transactions and investment events.
    /// </summary>
    Task RecalculatePositionAsync(Guid userId, Guid investmentId, CancellationToken ct);

    /// <summary>
    /// Recalculates all investment positions for a user.
    /// </summary>
    Task RecalculateAllPositionsAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Adds (without saving) the opening or adjustment that explains a registered position the ledger
    /// does not reach. Returns null when they already match, so it can run any number of times.
    /// </summary>
    Task<InvestmentEvent?> AddMissingPositionEventAsync(Investment investment, CancellationToken ct);

    /// <summary>
    /// Takes the whole position out on today's date, at its value of the day, before the asset is deleted, so the
    /// history keeps it until the deletion and nothing after. Saved with the caller's changes.
    /// </summary>
    Task ClosePositionAsync(Investment investment, CancellationToken ct);

    Task<IReadOnlyList<InvestmentEventDto>> ListEventsAsync(Guid userId, Guid investmentId, CancellationToken ct);

    /// <summary>Registers a split and updates the position.</summary>
    Task<InvestmentEventDto> AddSplitAsync(Guid userId, Guid investmentId, CreateSplitRequest request, CancellationToken ct);

    /// <summary>Removes a split. Openings and adjustments come from the asset form and are corrected there.</summary>
    Task DeleteSplitAsync(Guid userId, Guid investmentId, Guid eventId, CancellationToken ct);

    /// <summary>
    /// Returns total accumulated yield (dividends/interest) for an investment.
    /// </summary>
    Task<decimal> GetAccumulatedYieldAsync(Guid userId, Guid investmentId, CancellationToken ct);
}
