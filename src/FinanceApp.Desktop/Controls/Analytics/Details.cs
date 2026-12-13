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
    /// <returns>True when the action was chosen.</returns>
    public static async Task<bool> ShowAsync(FrameworkElement owner, string eyebrow, string title, string subtitle,
        IEnumerable<DetailLine> lines, string? note, FrameworkElement? extra = null, string? action = null)
    {
        static Border Rule() => new() { Height = 1, Background = Parts.Brush("FaLineBrush") };
        var body = Parts.Stack(14, Parts.Text(subtitle, size: 15), Rule());
        foreach (var line in lines) body.Children.Add(Parts.Row(line.Label, line.Value, line.Brush));
        if (extra is not null) body.Children.Add(extra);
        if (note is not null)
        {
            body.Children.Add(Rule());
            body.Children.Add(Parts.Text(AnalyticsText.Prose(note), size: 13.5));
        }
        var (dialog, frame) = DesignedDialog.Create(owner.XamlRoot, eyebrow, title, action ?? "Fechar", body, 560);
        frame.ShowCancel = action is not null;
        frame.CancelText = "Fechar";
        return await dialog.ShowSafelyAsync(owner) == ContentDialogResult.Primary && action is not null;
    }

    public static async Task ShowAssetAsync(FrameworkElement owner, Guid id, string name, int months, bool hide)
    {
        try
        {
            var result = await App.Host.Services.GetRequiredService<ApiClient>().GetPerformanceAsync(new PortfolioQuery(months, InvestmentId: id));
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
                lines.Add(new($"{window} · taxas e impostos", AnalyticsText.Money(period.Costs, hide)));
            }
            if (asset is not null) lines.Add(new("Valor atual", AnalyticsText.Money(asset.Value, hide)));

            var source = asset?.PriceSource switch
            {
                "manual" => " Sem cotação de mercado: usamos o preço que você informou.",
                "indexed" => " Valor calculado pelo indexador do ativo.",
                "unavailable" => " Sem cotação disponível para este ativo.",
                _ => ""
            };
            var note = $"{AnalyticsText.Capitalize(AnalyticsText.MonthName(result.To))}: {AnalyticsText.SignedMoney(month.Realized, hide)} realizado em proventos e vendas, {AnalyticsText.SignedMoney(month.Unrealized, hide)} de variação não realizada.{source}";
            await ShowAsync(owner, "CARTEIRA REAL / DETALHE", name,
                asset is null ? "Sem posição no período" : $"{AnalyticsText.AssetType(asset.AssetType)} · {asset.Institution}", lines, note);
        }
        catch (Exception ex)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Error($"Não foi possível abrir o detalhe: {ex.Message}");
        }
    }
}
