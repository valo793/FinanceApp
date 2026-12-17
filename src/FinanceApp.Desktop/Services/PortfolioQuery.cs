namespace FinanceApp.Desktop.Services;

/// <summary>Filters of the portfolio analytics. Zero months means the whole history.</summary>
public sealed record PortfolioQuery(int Months = 12, string? AssetType = null, string? Institution = null, Guid? InvestmentId = null)
{
    public override string ToString()
    {
        var query = $"months={Months}";
        if (AssetType is not null) query += $"&assetType={Uri.EscapeDataString(AssetType)}";
        if (Institution is not null) query += $"&institution={Uri.EscapeDataString(Institution)}";
        if (InvestmentId is { } id) query += $"&investmentId={id}";
        return query;
    }
}
