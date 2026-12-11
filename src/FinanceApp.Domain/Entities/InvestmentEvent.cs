using FinanceApp.Domain.Common;
using FinanceApp.Domain.Enums;

namespace FinanceApp.Domain.Entities;

/// <summary>
/// A position change that is not a transaction. Openings and adjustments hold deltas, so an
/// operation registered later with an earlier date still adds to the position.
/// </summary>
public sealed class InvestmentEvent : BaseEntity
{
    public Guid UserId { get; private set; }
    public Guid InvestmentId { get; private set; }
    public string EventType { get; private set; } = InvestmentEventTypes.Opening;
    public DateOnly EventDate { get; private set; }
    public decimal QuantityDelta { get; private set; }
    public decimal CostDelta { get; private set; }
    public decimal? SplitFactor { get; private set; }

    private InvestmentEvent() { }

    private InvestmentEvent(Guid userId, Guid investmentId, string eventType, DateOnly eventDate)
    {
        UserId = userId;
        InvestmentId = investmentId;
        EventType = eventType;
        EventDate = eventDate;
    }

    public static InvestmentEvent Opening(Guid userId, Guid investmentId, DateOnly date, decimal quantity, decimal cost) =>
        new(userId, investmentId, InvestmentEventTypes.Opening, date) { QuantityDelta = quantity, CostDelta = cost };

    public static InvestmentEvent Adjustment(Guid userId, Guid investmentId, DateOnly date, decimal quantityDelta, decimal costDelta) =>
        new(userId, investmentId, InvestmentEventTypes.Adjustment, date) { QuantityDelta = quantityDelta, CostDelta = costDelta };

    public static InvestmentEvent Split(Guid userId, Guid investmentId, DateOnly date, decimal factor)
    {
        if (factor <= 0)
            throw new ArgumentOutOfRangeException(nameof(factor), "Split factor must be positive.");
        return new(userId, investmentId, InvestmentEventTypes.Split, date) { SplitFactor = factor };
    }
}
