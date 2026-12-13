using FinanceApp.Contracts.Analytics;
using FinanceApp.Contracts.Investments;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>
/// Month by month chart of one asset, for the detail dialogs. It opens at its final size and loads its own data.
/// It only draws quotes of the market or the calculated return of an indexed asset; without either it says so.
/// </summary>
internal sealed partial class AssetChart : Grid
{
    private const string Buy = "FaGreenBrush", Sell = "FaBlueBrush";

    private readonly InvestmentDto _item;
    private readonly int _months;
    private readonly bool _hide;
    private readonly TextBlock _title = Parts.Text("Preço mês a mês", "FaBodyText", 16);
    private readonly Border _legend = new() { MinHeight = 18 }, _plot = new();
    private readonly TextBlock _note = Parts.Text("", "FaMicroText");
    private readonly CancellationTokenSource _closed = new();
    private bool _started;

    /// <param name="months">Window of the screen that opened the detail; 0 is everything. Never less than 12 months.</param>
    public AssetChart(InvestmentDto item, int months, bool hide)
    {
        (_item, _months, _hide) = (item, months == 0 ? 0 : Math.Max(12, months), hide);
        RowSpacing = 10;
        MinHeight = 300;
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            RowDefinitions.Add(new RowDefinition { Height = height });
        _note.TextWrapping = TextWrapping.Wrap;
        FrameworkElement[] rows = [_title, _legend, _plot, _note];
        for (var i = 0; i < rows.Length; i++)
        {
            SetRow(rows[i], i);
            Children.Add(rows[i]);
        }
        Say("Carregando o histórico…");
        Loaded += (_, _) =>
        {
            if (_started) return;
            _started = true;
            _ = LoadAsync();
        };
        Unloaded += (_, _) => _closed.Cancel();
    }

    private void Say(string text, string note = "")
    {
        _legend.Child = null;
        _plot.Child = AnalyticsView.Nothing(text);
        Note(note);
    }

    private void Note(string text)
    {
        _note.Text = AnalyticsText.Prose(text);
        _note.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task LoadAsync()
    {
        try
        {
            var api = App.Host.Services.GetRequiredService<ApiClient>();
            if (_item.IsWatchlist) await LoadWatchedAsync(api);
            else await LoadOwnedAsync(api);
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (!_closed.IsCancellationRequested) Say("Não foi possível carregar o histórico agora.");
        }
    }

    private async Task LoadWatchedAsync(ApiClient api)
    {
        var watched = (await api.GetWatchlistAnalyticsAsync(_months, _closed.Token)).Assets.FirstOrDefault(x => x.InvestmentId == _item.Id);
        ShowPrices(PriceHistory.Monthly(watched?.Months.Select(x => (x.Date, x.Close)) ?? [], []), watched?.CurrencyCode ?? _item.CurrencyCode, null, null);
    }

    private async Task LoadOwnedAsync(ApiClient api)
    {
        var trades = TradesAsync(api);
        var asset = await PerformanceAsync(api);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = PriceHistory.MonthOf(today).AddMonths(1 - Math.Max(12, asset?.Months.Count ?? 0));

        IReadOnlyList<(DateOnly Date, decimal Close)> quotes = [];
        var converted = false;
        // Without a ticker the API answers an interpolated line, which is not history.
        if (!string.IsNullOrWhiteSpace(_item.Ticker))
        {
            quotes = Closes(await api.GetInvestmentCandlesticksAsync(_item.Id, from, today, _closed.Token));
            if (quotes.Count == 0 && PriceHistory.DollarPair(_item.Ticker) is { } pair)
            {
                var dollars = api.GetBenchmarkCandlesticksAsync(pair, from, today, _closed.Token);
                // A few days earlier, so that a month that starts on a weekend has a rate.
                var rates = api.GetBenchmarkCandlesticksAsync("USDBRL=X", from.AddDays(-7), today, _closed.Token);
                quotes = PriceHistory.Convert(Closes(await dollars), Closes(await rates));
                converted = quotes.Count > 0;
            }
        }

        var made = await trades;
        _closed.Token.ThrowIfCancellationRequested();
        if (quotes.Count > 0)
        {
            ShowPrices(PriceHistory.Monthly(quotes, made), _item.CurrencyCode, converted ? null : asset, HeldSince(made, asset));
            if (converted)
                Note($"Cotação em dólar convertida pelo dólar do dia. A carteira ainda usa o último preço salvo, {Price(_item.CurrentPrice, _item.CurrencyCode)}.");
        }
        else if (asset is { PriceSource: "indexed", Months.Count: > 0 })
        {
            ShowReturns(asset);
        }
        else
        {
            Say("Sem histórico de cotação para este ativo.", "O valor usa o último preço salvo, então não há variação mensal para mostrar.");
        }

        static IReadOnlyList<(DateOnly, decimal)> Closes(IEnumerable<CandlestickPointDto> points) => points.Select(x => (x.Date, x.Close)).ToList();
    }

    private DateOnly? HeldSince(IReadOnlyList<Trade> trades, AssetPerformanceDto? asset) =>
        new[] { trades.Where(x => x.IsBuy).Select(x => (DateOnly?)x.Date).Min(), _item.PurchaseDate, asset?.Months.Where(x => x.Return is not null).Select(x => (DateOnly?)x.From).Min() }.Min() is { } first
            ? PriceHistory.MonthOf(first) : null;

    // The chart is useful without the markers or the returns, so these two never take it down.
    private async Task<IReadOnlyList<Trade>> TradesAsync(ApiClient api)
    {
        try
        {
            return (await api.GetInvestmentTransactionsAsync(_item.Id, _closed.Token))
                .Where(x => x is { Status: "confirmed", TransactionType: "investment_buy" or "investment_sell", InvestmentQuantity: > 0, UnitPrice: not null })
                .Select(x => new Trade(x.CompetenceDate, x.TransactionType == "investment_buy", x.InvestmentQuantity!.Value, x.UnitPrice!.Value)).ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private async Task<AssetPerformanceDto?> PerformanceAsync(ApiClient api)
    {
        try
        {
            return (await api.GetPerformanceAsync(new PortfolioQuery(_months, InvestmentId: _item.Id), _closed.Token)).Assets.FirstOrDefault(x => x.InvestmentId == _item.Id);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private string Price(decimal value, string currency) => _hide ? AnalyticsText.HiddenMoney : AnalyticsText.Price(value, currency);

    private void ShowPrices(IReadOnlyList<PriceMonth> months, string currency, AssetPerformanceDto? asset, DateOnly? heldSince)
    {
        if (months.Count < 2)
        {
            Say("O gráfico aparece a partir do segundo mês de cotações.");
            return;
        }

        var series = new List<ChartSeries> { new("Preço", "FaPinkBrush", months.Select(x => (double?)x.Close).ToList(), Fill: ChartFill.ToAxis) };
        if (!_item.IsWatchlist && _item.AveragePrice > 0 && heldSince is { } since)
            series.Add(new("Preço médio atual", "FaVioletBrush", months.Select(x => x.Month >= since ? (double?)_item.AveragePrice : null).ToList(), Dashed: true));
        var markers = months.SelectMany((x, i) => x.Trades.Where(_ => x.Close is not null).Select(t => t.IsBuy).Distinct()
            .Select(buy => new ChartMarker(i, buy ? "Compra" : "Venda", buy ? Buy : Sell))).ToList();

        string Detail(int i)
        {
            var month = months[i];
            var parts = new List<string>();
            if (i > 0 && month.Close is { } close && months[i - 1].Close is { } before and not 0)
                parts.Add($"Preço: {AnalyticsText.SignedPercent((double)(close / before) - 1)} no mês.");
            if (asset?.Months.FirstOrDefault(x => PriceHistory.MonthOf(x.From) == month.Month)?.Return is { } value)
                parts.Add($"Sua posição: {AnalyticsText.SignedPercent(value)} líquido.");
            parts.AddRange(month.Trades.Select(x => $"{(x.IsBuy ? "Compra" : "Venda")} de {(_hide ? "•••" : AnalyticsText.Quantity(x.Quantity))} a {Price(x.UnitPrice, currency)}."));
            return parts.Count == 0 ? "Último fechamento do mês." : string.Join(" ", parts);
        }

        var chart = new TrendChart { IsTabStop = false };
        _legend.Child = Parts.Legend(series, markers.Select(x => (x.Name, Parts.Brush(x.BrushKey))).DistinctBy(x => x.Name).OrderBy(x => x.Name));
        _plot.Child = chart;
        Note("");
        chart.Show(new ChartData(months.Select(x => AnalyticsText.Month(x.Month, year: months.Count > 12)).ToList(), series, x => AnalyticsText.AxisMoney(x, _hide),
            i => ($"{AnalyticsText.MonthYear(months[i].Month)} · {(months[i].Close is { } close ? Price(close, currency) : AnalyticsText.Missing)}", Detail(i)),
            IncludeZero: false, $"Preço de {_item.Name} mês a mês: de {Price(months[0].Close!.Value, currency)} a {Price(months[^1].Close!.Value, currency)}", markers), $"asset.{_item.Id}");
    }

    private void ShowReturns(AssetPerformanceDto asset)
    {
        _title.Text = "Rentabilidade mês a mês";
        ChartSeries[] series = [new("Retorno líquido acumulado", "FaPinkBrush", asset.Months.Select(x => x.CumulativeReturn).ToList(), Fill: ChartFill.ToAxis)];
        var chart = new TrendChart { IsTabStop = false };
        _legend.Child = Parts.Legend(series);
        _plot.Child = chart;
        Note("Ativo sem cotação diária: o retorno é calculado pelo indexador.");
        chart.Show(new ChartData(asset.Months.Select(x => AnalyticsText.Month(x.From, year: asset.Months.Count > 12)).ToList(), series, AnalyticsText.AxisPercent,
            i => ($"{AnalyticsText.MonthYear(asset.Months[i].To)} · {AnalyticsText.SignedPercent(asset.Months[i].CumulativeReturn)}", $"No mês: {AnalyticsText.SignedPercent(asset.Months[i].Return)} líquido."),
            IncludeZero: true, $"Rentabilidade de {_item.Name} mês a mês"), $"asset.{_item.Id}");
    }
}
