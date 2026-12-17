using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls.Analytics;

internal sealed record DetailLine(string Label, string Value, string Brush = "FaInkBrush");

/// <summary>Detail panels opened from the tables (Interações · painéis e estados de detalhe).</summary>
internal static class Details
{
    /// <param name="chart">Sits at the left of the lines, in a wider dialog.</param>
    /// <returns>True when the action was chosen.</returns>
    public static async Task<bool> ShowAsync(FrameworkElement owner, string eyebrow, string title, string subtitle,
        IEnumerable<DetailLine> lines, string? note, FrameworkElement? extra = null, string? action = null, AssetChart? chart = null)
    {
        static Border Rule() => new() { Height = 1, Background = Parts.Brush("FaLineBrush") };
        var body = Parts.Stack(14, Parts.Text(subtitle, size: 15), Rule());
        var rows = lines.Select(x => Parts.Row(x.Label, x.Value, x.Brush)).ToArray();
        if (chart is null) foreach (var row in rows) body.Children.Add(row);
        else body.Children.Add(Parts.Columns(32, (1.35, chart), (1, Parts.Stack(14, rows))));
        if (extra is not null) body.Children.Add(extra);
        if (note is not null)
        {
            body.Children.Add(Rule());
            body.Children.Add(Parts.Text(AnalyticsText.Prose(note), size: 13.5));
        }
        var (dialog, frame) = DesignedDialog.Create(owner.XamlRoot, eyebrow, title, action ?? "Fechar", body, chart is null ? 560 : 1080);
        frame.ShowCancel = action is not null;
        frame.CancelText = "Fechar";
        return await dialog.ShowSafelyAsync(owner) == ContentDialogResult.Primary && action is not null;
    }

    /// <summary>How the income tax was estimated and when it falls; empty for assets without it.</summary>
    internal static string TaxNote(IncomeTaxDto? tax)
    {
        if (tax is null) return "";
        var note = " IR pela tabela regressiva, como se você resgatasse tudo hoje (cada aplicação conta da sua data).";
        if (tax.NextRateCut is { } cut && tax.NextRate is { } rate)
            note += $" A alíquota cai para {(rate * 100).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}% em {cut.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}.";
        return note;
    }

    public static async Task ShowAssetAsync(FrameworkElement owner, Guid id, string name, int months, bool hide)
    {
        try
        {
            var api = App.Host.Services.GetRequiredService<ApiClient>();
            var owned = api.GetInvestmentsAsync(isWatchlist: false);
            var result = await api.GetPerformanceAsync(new PortfolioQuery(months, InvestmentId: id));
            var item = (await owned).FirstOrDefault(x => x.Id == id);
            var asset = result.Assets.FirstOrDefault(x => x.InvestmentId == id);
            PeriodPerformanceDto month = result.CurrentMonth, period = result.Period;
            string monthLabel = AnalyticsText.Month(result.To), window = AnalyticsText.Capitalize(AnalyticsText.Window(months, result.Months.Select(x => x.From)));
            var lines = new List<DetailLine>();
            void Add(string when, PeriodPerformanceDto x)
            {
                lines.Add(new($"{when} · {(x.NetGain < 0 ? "perda líquida" : "ganho líquido")}", AnalyticsText.SignedMoney(x.NetGain, hide), Parts.SignBrush(x.NetGain)));
                lines.Add(new($"{when} · retorno líquido", AnalyticsText.SignedPercent(x.Return)));
            }
            Add(monthLabel, month);
            if (months != 1)
            {
                Add(window, period);
                lines.Add(new($"{window} · taxas e impostos pagos", AnalyticsText.Money(period.Costs, hide)));
            }
            if (asset is not null) lines.Add(new(asset.Tax is null ? "Valor atual" : "Valor atual (bruto)", AnalyticsText.Money(asset.Value, hide)));
            if (asset?.Tax is { } tax)
            {
                lines.Add(new("IR estimado no resgate", AnalyticsText.Money(tax.IncomeTax, hide)));
                if (tax.Iof > 0) lines.Add(new("IOF (menos de 30 dias)", AnalyticsText.Money(tax.Iof, hide)));
                lines.Add(new("Valor líquido de impostos", AnalyticsText.Money(tax.NetValue, hide)));
            }

            var source = asset?.PriceSource switch
            {
                "manual" => " Sem cotação de mercado: usamos o preço que você informou.",
                "indexed" => " Valor calculado pelo indexador do ativo.",
                "unavailable" => " Sem cotação disponível para este ativo.",
                _ => ""
            };
            var note = $"{AnalyticsText.Capitalize(AnalyticsText.MonthName(result.To))}: {AnalyticsText.SignedMoney(month.Realized, hide)} realizado em proventos e vendas, {AnalyticsText.SignedMoney(month.Unrealized, hide)} de variação não realizada.{source}{TaxNote(asset?.Tax)}";
            await ShowAsync(owner, "CARTEIRA REAL / DETALHE", name,
                asset is null ? "Sem posição no período" : $"{AnalyticsText.AssetType(asset.AssetType)} · {asset.Institution}", lines, note,
                chart: item is null ? null : new AssetChart(item, months, hide));
        }
        catch (Exception ex)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Error($"Não foi possível abrir o detalhe: {ex.Message}");
        }
    }
}
