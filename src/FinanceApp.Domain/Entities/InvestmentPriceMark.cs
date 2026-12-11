namespace FinanceApp.Domain.Entities;

/// <summary>Unit price informed by the user on a date, for assets without a market ticker.</summary>
public sealed class InvestmentPriceMark
{
    public Guid InvestmentId { get; private set; }
    public DateOnly MarkDate { get; private set; }
    public Guid UserId { get; private set; }
    public decimal UnitPrice { get; private set; }

    private InvestmentPriceMark() { }

    public InvestmentPriceMark(Guid userId, Guid investmentId, DateOnly markDate, decimal unitPrice)
    {
        UserId = userId;
        InvestmentId = investmentId;
        MarkDate = markDate;
        UnitPrice = unitPrice;
    }

    public void Update(decimal unitPrice) => UnitPrice = unitPrice;
}
