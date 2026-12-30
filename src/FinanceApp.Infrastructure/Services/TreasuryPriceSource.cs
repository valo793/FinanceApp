using System.Globalization;
using System.Text;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Services;

namespace FinanceApp.Infrastructure.Services;

/// <summary>Keeps the last file read, so that one run of the sync downloads it once for all the bonds.</summary>
public sealed class TreasuryPriceCache(TimeProvider clock)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);
    private readonly SemaphoreSlim gate = new(1, 1);
    private IReadOnlyDictionary<string, SortedDictionary<DateOnly, decimal>>? prices;
    private DateTimeOffset readAt;

    public async Task<IReadOnlyDictionary<string, SortedDictionary<DateOnly, decimal>>> GetAsync(
        Func<Task<IReadOnlyDictionary<string, SortedDictionary<DateOnly, decimal>>>> read, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (prices is null || clock.GetUtcNow() - readAt >= Lifetime)
            {
                prices = await read();
                readAt = clock.GetUtcNow();
            }
            return prices;
        }
        finally
        {
            gate.Release();
        }
    }
}

/// <summary>
/// Official daily prices of Tesouro Direto (Tesouro Transparente, open data). The price is the one the Treasury pays
/// to buy the bond back, which is what the banks show as the gross value. The file brings each business day on the
/// next one. It needs no key and nothing about the user is sent.
/// </summary>
public sealed class TreasuryPriceSource(HttpClient httpClient, TreasuryPriceCache cache)
{
    public const string FileUrl =
        "https://www.tesourotransparente.gov.br/ckan/dataset/df56aa42-484a-4a59-8184-7676580c81e3/resource/796d2059-14e9-44e3-80c9-2d9e30b405c1/download/precotaxatesourodireto.csv";

    private static readonly CultureInfo Brazil = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly string[] Columns = ["Tipo Titulo", "Data Vencimento", "Data Base", "PU Venda Manha"];

    /// <summary>Prices of one bond in the period, oldest first; empty for a bond the file does not have.</summary>
    public async Task<IReadOnlyList<MarketPrice>> GetDailyPricesAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var bonds = await cache.GetAsync(() => ReadAsync(cancellationToken), cancellationToken);
        return bonds.TryGetValue(symbol, out var days)
            ? days.Where(x => x.Key >= from && x.Key <= to)
                .Select(x => new MarketPrice(symbol, x.Key, x.Value, x.Value, x.Value, x.Value, 0, "BRL"))
                .ToList()
            : [];
    }

    public async Task<decimal?> GetLastPriceAsync(string symbol, CancellationToken cancellationToken)
    {
        var bonds = await cache.GetAsync(() => ReadAsync(cancellationToken), cancellationToken);
        return bonds.TryGetValue(symbol, out var days) ? days.Values.Last() : null;
    }

    private async Task<IReadOnlyDictionary<string, SortedDictionary<DateOnly, decimal>>> ReadAsync(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(FileUrl, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken), Encoding.Latin1);

        var header = (await reader.ReadLineAsync(cancellationToken))?.TrimEnd().Split(';') ?? [];
        var at = Array.ConvertAll(Columns, x => Array.IndexOf(header, x));
        if (at.Contains(-1))
            throw new InvalidDataException("The Treasury price file has changed its columns.");

        var bonds = new Dictionary<string, SortedDictionary<DateOnly, decimal>>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            var cells = line.Split(';');
            if (cells.Length != header.Length)
                continue;
            // A bond that is not being bought back that day comes with a price of zero.
            if (TreasuryBonds.SymbolOf(cells[at[0]], DateOf(cells[at[1]])) is not { } symbol
                || decimal.Parse(cells[at[3]], NumberStyles.Number, Brazil) is not (> 0 and var price))
                continue;
            if (!bonds.TryGetValue(symbol, out var days))
                bonds[symbol] = days = [];
            days[DateOf(cells[at[2]])] = price;
        }
        if (bonds.Count == 0)
            throw new InvalidDataException("The Treasury price file came without prices.");
        return bonds;
    }

    private static DateOnly DateOf(string text) => DateOnly.ParseExact(text, "dd/MM/yyyy", CultureInfo.InvariantCulture);
}
