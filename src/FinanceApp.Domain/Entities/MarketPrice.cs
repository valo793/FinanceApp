namespace FinanceApp.Domain.Entities;

/// <summary>Daily quote of a market symbol, shared by all users.</summary>
public sealed class MarketPrice
{
    public string Symbol { get; private set; } = string.Empty;
    public DateOnly PriceDate { get; private set; }
    public decimal Open { get; private set; }
    public decimal High { get; private set; }
    public decimal Low { get; private set; }
    public decimal Close { get; private set; }
    public long Volume { get; private set; }
    public string CurrencyCode { get; private set; } = "BRL";

    private MarketPrice() { }

    public MarketPrice(string symbol, DateOnly priceDate, decimal open, decimal high, decimal low, decimal close, long volume, string currencyCode)
    {
        Symbol = symbol;
        PriceDate = priceDate;
        Update(open, high, low, close, volume, currencyCode);
    }

    public void Update(decimal open, decimal high, decimal low, decimal close, long volume, string currencyCode)
    {
        Open = open;
        High = high;
        Low = low;
        Close = close;
        Volume = volume;
        CurrencyCode = currencyCode;
    }
}
