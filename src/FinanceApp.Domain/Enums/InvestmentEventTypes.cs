namespace FinanceApp.Domain.Enums;

public static class InvestmentEventTypes
{
    /// <summary>Quantity and cost the asset already had when it was registered.</summary>
    public const string Opening = "opening";

    /// <summary>Manual correction of quantity or average price.</summary>
    public const string Adjustment = "adjustment";

    /// <summary>Split or reverse split; multiplies the quantity and keeps the cost.</summary>
    public const string Split = "split";
}
