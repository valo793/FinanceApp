using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FinanceApp.Contracts.Investments;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.ViewModels;

/// <summary>Display row for the "Meus ativos" / "Ativos acompanhados" tables (Figma 07 Carteira / 08 Watchlist).</summary>
public sealed record AssetRow(InvestmentDto Source, string Name, string Ticker, string ValueText, string ReturnText, Brush ReturnBrush, string Initials);

/// <summary>Allocation legend entry (Figma 07 Carteira → Alocação).</summary>
public sealed record AllocationSlice(string Label, double Share, string ShareText, Brush Brush);

/// <summary>
/// Presentation-only projections for the redesigned investments page. No business rule lives here:
/// values come from the existing summary / investment endpoints and are only formatted and grouped.
/// </summary>
public partial class InvestmentsViewModel
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public ObservableCollection<AssetRow> AssetRows { get; } = [];
    public ObservableCollection<AllocationSlice> Allocation { get; } = [];

    public string CurrentValueDisplay => Money(CurrentValue);
    public string TotalInvestedDisplay => Money(TotalInvested);
    public string ReturnDisplay => $"{(GainLossPercent >= 0 ? "+" : "−")}{Math.Abs(GainLossPercent).ToString("N2", PtBr)}%";
    public Brush ReturnBrush => Brush(GainLossPercent >= 0 ? "FaGreenBrush" : "FaPinkBrush");
    public decimal Appreciation => CurrentValue - TotalInvested;
    public string AppreciationDisplay => $"{(Appreciation >= 0 ? "+" : "−")} {Money(Math.Abs(Appreciation))}";
    public Brush AppreciationBrush => Brush(Appreciation >= 0 ? "FaGreenBrush" : "FaPinkBrush");
    public string InvestedCaption => $"{Money(TotalInvested)} aportados";
    public string CurrentCaption => $"{Money(CurrentValue)} atuais";

    /// <summary>Share of the bar that represents contributed capital (pink); the rest is appreciation (green).</summary>
    public double CapitalShare => CurrentValue <= 0 ? 1 : (double)Math.Clamp(TotalInvested / Math.Max(CurrentValue, TotalInvested), 0m, 1m);

    /// <summary>The portfolio's return in the chosen period, as the Carteira card shows it.</summary>
    public string HistoryCaption => HistoryFigure.Caption(HistoryReturn, HistoryUnavailable);
    public bool HasAssets => AssetRows.Count > 0;
    public bool HasNoAssets => AssetRows.Count == 0;
    public string AssetCountText => AssetRows.Count == 1 ? "1 ativo" : $"{AssetRows.Count} ativos";

    public IEnumerable<string> SearchableAssets() =>
        FilterInvestments.Where(x => x.Id != Guid.Empty)
            .Select(x => string.IsNullOrWhiteSpace(x.Ticker) ? x.Name : $"{x.Name} · {x.Ticker}");

    partial void OnInvestmentsChanged(ObservableCollection<InvestmentDto> value) => RebuildPresentation();
    partial void OnCurrentValueChanged(decimal value) => RaiseSummary();
    partial void OnTotalInvestedChanged(decimal value) => RaiseSummary();
    partial void OnGainLossPercentChanged(decimal value) => RaiseSummary();
    partial void OnHistoryReturnChanged(double? value) => OnPropertyChanged(nameof(HistoryCaption));
    partial void OnHistoryUnavailableChanged(bool value) => OnPropertyChanged(nameof(HistoryCaption));

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(CurrentValueDisplay));
        OnPropertyChanged(nameof(TotalInvestedDisplay));
        OnPropertyChanged(nameof(ReturnDisplay));
        OnPropertyChanged(nameof(ReturnBrush));
        OnPropertyChanged(nameof(Appreciation));
        OnPropertyChanged(nameof(AppreciationDisplay));
        OnPropertyChanged(nameof(AppreciationBrush));
        OnPropertyChanged(nameof(InvestedCaption));
        OnPropertyChanged(nameof(CurrentCaption));
        OnPropertyChanged(nameof(CapitalShare));
    }

    private void RebuildPresentation()
    {
        AssetRows.Clear();
        foreach (var item in Investments ?? [])
        {
            var ret = item.GainLossPercent;
            var value = IsWatchlistMode ? item.CurrentPrice : item.CurrentValue;
            AssetRows.Add(new AssetRow(
                item,
                item.Name,
                string.IsNullOrWhiteSpace(item.Ticker) ? "—" : item.Ticker!,
                Money(value),
                $"{(ret >= 0 ? "+" : "−")}{Math.Abs(ret).ToString("N2", PtBr)}%",
                Brush(ret >= 0 ? "FaGreenBrush" : "FaPinkBrush"),
                "IMG"));
        }

        Allocation.Clear();
        if (!IsWatchlistMode)
        {
            var total = (Investments ?? []).Sum(x => x.CurrentValue);
            if (total > 0)
            {
                var palette = new[] { "FaPinkBrush", "FaVioletBrush", "FaAmberBrush", "FaBlueBrush", "FaGreenBrush" };
                var ordered = Investments!.Where(x => x.CurrentValue > 0).OrderByDescending(x => x.CurrentValue).ToList();
                var top = ordered.Take(4).ToList();
                var i = 0;
                foreach (var item in top)
                {
                    var share = (double)(item.CurrentValue / total);
                    Allocation.Add(new AllocationSlice(ShortName(item), share, $"{(share * 100).ToString("N2", PtBr)}%", Brush(palette[i++])));
                }
                var rest = ordered.Skip(4).Sum(x => x.CurrentValue);
                if (rest > 0)
                {
                    var share = (double)(rest / total);
                    Allocation.Add(new AllocationSlice("Outros", share, $"{(share * 100).ToString("N2", PtBr)}%", Brush(palette[4])));
                }
            }
        }

        OnPropertyChanged(nameof(HasAssets));
        OnPropertyChanged(nameof(HasNoAssets));
        OnPropertyChanged(nameof(AssetCountText));
    }

    private static string ShortName(InvestmentDto item)
    {
        var name = item.Name.Trim();
        var first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
        return first.Length >= 3 ? first : name;
    }

    private static string Money(decimal value) => $"R$ {value.ToString("N2", PtBr)}";

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
