using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;

namespace FinanceApp.Infrastructure.Services;

/// <summary>Public time series of Banco Central do Brasil (SGS). It needs no key and receives only series and dates.</summary>
public sealed class CentralBankRateSource(HttpClient httpClient) : IIndexRateSource
{
    private const int MaxYearsPerRequest = 9; // The API refuses daily series over 10 years.

    private static readonly Dictionary<string, int> SeriesByIndex = new()
    {
        [IndexCodes.Selic] = 11,
        [IndexCodes.Cdi] = 12,
        [IndexCodes.Ipca] = 433
    };

    public async Task<IReadOnlyList<IndexRate>> GetRatesAsync(string indexCode, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rates = new List<IndexRate>();
        for (var start = from; start <= to; start = start.AddYears(MaxYearsPerRequest))
        {
            var end = start.AddYears(MaxYearsPerRequest).AddDays(-1);
            rates.AddRange(await GetWindowAsync(indexCode, start, end < to ? end : to, cancellationToken));
        }
        return rates;
    }

    private async Task<IEnumerable<IndexRate>> GetWindowAsync(string indexCode, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var url = string.Create(CultureInfo.InvariantCulture,
            $"https://api.bcb.gov.br/dados/serie/bcdata.sgs.{SeriesByIndex[indexCode]}/dados?formato=json&dataInicial={from:dd'/'MM'/'yyyy}&dataFinal={to:dd'/'MM'/'yyyy}");
        using var response = await httpClient.GetAsync(url, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return []; // How the API answers a window without values.

        response.EnsureSuccessStatusCode();
        var points = await response.Content.ReadFromJsonAsync<List<SgsPoint>>(cancellationToken) ?? [];
        return points.Select(x => new IndexRate(
            indexCode,
            DateOnly.ParseExact(x.Data, "dd/MM/yyyy", CultureInfo.InvariantCulture),
            decimal.Parse(x.Valor, CultureInfo.InvariantCulture) / 100m));
    }

    private sealed record SgsPoint(string Data, string Valor);
}
