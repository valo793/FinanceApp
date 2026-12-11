namespace FinanceApp.Domain.Entities;

/// <summary>
/// Rate of an index for one period, as a fraction (0.0005 = 0.05%): a business day for CDI and
/// SELIC, a calendar month (dated on its first day) for IPCA.
/// </summary>
public sealed class IndexRate
{
    public string IndexCode { get; private set; } = string.Empty;
    public DateOnly RefDate { get; private set; }
    public decimal Rate { get; private set; }

    private IndexRate() { }

    public IndexRate(string indexCode, DateOnly refDate, decimal rate)
    {
        IndexCode = indexCode;
        RefDate = refDate;
        Rate = rate;
    }

    public void Update(decimal rate) => Rate = rate;
}
