using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FinanceApp.Contracts.Investments;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Pages;

public sealed partial class InvestmentsPage : Page
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private const int Portfolio = 0, Performance = 1, Comparison = 2, Watchlist = 3;

    private readonly PerformanceView _performance = new();
    private readonly ComparisonView _comparison = new();
    private readonly WatchlistView _watchlist = new();
    private Storyboard? _orbitSpin;

    public InvestmentsViewModel ViewModel { get; }
    private DashboardViewModel Values => App.Host.Services.GetRequiredService<DashboardViewModel>();

    public InvestmentsPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<InvestmentsViewModel>();
        InitializeComponent();
        Tabs.SetTabs(("Carteira", "trend"), ("Performance", "chart"), ("Comparativos", "compare"), ("Watchlist", "eye"));
        Tabs.Requested += SelectTab;
        _watchlist.Menu = id => Find(id) is { } item ? BuildAssetMenu(item) : null;
        _watchlist.Manage = id => { if (Find(id) is { } item) _ = ShowDetailsAsync(item); };
        var focus = new Studio.EditingFocus(Root, Scroller, Header, Tabs, TabNote);
        foreach (var view in Analytics)
        {
            TrackHost.Children.Add(view);
            view.EditingChanged += focus.Set;
        }
        ApplyTab(animate: false);
        BuildOrbit();

        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(InvestmentsViewModel.Investments):
                case nameof(InvestmentsViewModel.CurrentValue):
                case nameof(InvestmentsViewModel.TotalInvested):
                case nameof(InvestmentsViewModel.GainLossPercent):
                case nameof(InvestmentsViewModel.HistoryCaption):
                case nameof(InvestmentsViewModel.SelectedRange):
                    DispatcherQueue.TryEnqueue(Render);
                    break;
            }
        };
        Values.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.HideValues))
            {
                DispatcherQueue.TryEnqueue(Render);
                DispatcherQueue.TryEnqueue(() =>
                {
                    foreach (var view in Analytics) view.Refresh();
                    Motion.PrivacyReveal(TrackHost);
                });
            }
        };
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        Scroller.SizeChanged += (_, _) => FitToWindow();
        Loaded += async (_, _) =>
        {
            ApplyTab(animate: false);
            MotionFx.EditorialHeader(Header, Headline, "investments");
            Motion.Stagger(new UIElement[] { Tabs, TrackHost }, 70, 18);
            if (App.MainWindow is { } w) { w.Activated -= Window_Activated; w.Activated += Window_Activated; }
            Motion.LevelChanged -= MotionLevel_Changed;
            Motion.LevelChanged += MotionLevel_Changed;
            StartOrbit();
            Render();
            var analytics = LoadAnalyticsAsync();
            await ViewModel.LoadCommand.ExecuteAsync(null);
            await analytics;
        };
        Unloaded += (_, _) =>
        {
            _orbitSpin?.Stop();
            if (App.MainWindow is { } w) w.Activated -= Window_Activated;
            Motion.LevelChanged -= MotionLevel_Changed;
        };
    }

    private string Money(decimal value) => Values.HideValues ? "R$ —" : value.ToString("C2", PtBr);

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private void ApplyDensity(Windows.Foundation.Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 24 : 28;
        Header.Margin = new Thickness(0, 0, 0, compact ? 12 : 20);
        Container.Padding = compact ? new Thickness(20, 12, 20, 14) : new Thickness(24, 18, 24, 20);
        foreach (var t in new[] { CurrentText, InvestedText, ReturnText }) t.FontSize = compact ? 24 : 28;
        CardsRow.Margin = new Thickness(0, compact ? 10 : 14, 0, 0);
        AssetsHeader.Margin = new Thickness(0, compact ? 10 : 16, 0, compact ? 4 : 8);
        CapitalCard.Padding = AllocationCard.Padding = compact ? new Thickness(18, 10, 18, 10) : new Thickness(20, 14, 20, 14);
        Donut.Width = Donut.Height = compact ? 92 : 110;
        HeroTitle.FontSize = compact ? 44 : 64;
        HeroTitle.LineHeight = compact ? 50 : 70;
        Hero.Margin = new Thickness(0, compact ? 8 : 22, 0, 0);
        DrawDonut();
    }

    // ───────────── Tabs ─────────────

    private AnalyticsView[] Analytics => [_performance, _comparison, _watchlist];

    /// <summary>Analytics of the current tab; null on Carteira.</summary>
    private AnalyticsView? Current => Tabs.SelectedIndex == Portfolio ? null : Analytics[Tabs.SelectedIndex - 1];

    /// <summary>An empty Watchlist shows the invitation to add assets; without the analytics API, the plain list.</summary>
    private bool ShowsClassicWatchlist => Tabs.SelectedIndex == Watchlist && (_watchlist.IsEmpty || _watchlist.HasFailed);

    private InvestmentDto? Find(Guid id) => ViewModel.Investments.FirstOrDefault(x => x.Id == id);

    private bool _trackPending;

    // Continuous Track: the current panel leaves on the rail while the other one arrives from the side of its tab;
    // the tab outline morphs across at the same time.
    private async void SelectTab(int index)
    {
        if (_trackPending || !await Studio.StudioHost.LeaveAsync()) return;
        _trackPending = true;
        MotionFx.TrackSwap(TrackHost, () =>
        {
            _trackPending = false;
            Tabs.Select(index, animate: true);
            ViewModel.IsWatchlistMode = index == Watchlist; // reloads the matching list
            ApplyTab(animate: true);
            Render();
            StartOrbit();
            _ = LoadAnalyticsAsync();
        }, index > Tabs.SelectedIndex ? 1 : -1, scroller: Scroller);
    }

    private void ApplyTab(bool animate)
    {
        var (eyebrow, title, subtitle, note) = Tabs.SelectedIndex switch
        {
            Performance => ("FINANCEAPP / INVESTIMENTOS", "Performance", "Retorno dos ativos e contribuição para a carteira.", ""),
            Comparison => ("FINANCEAPP / INVESTIMENTOS", "Comparativos", "Rentabilidade da carteira frente aos benchmarks.", ""),
            Watchlist => ("FINANCEAPP / INVESTIMENTOS", "Oportunidades", "Histórico, indicadores e alertas para pesquisa.", "SEPARADA DO PATRIMÔNIO"),
            _ => ("INVESTIMENTOS / CONSTRUIR", "Patrimônio em movimento.", "", "POSIÇÃO CONSOLIDADA")
        };
        EyebrowText.Text = eyebrow;
        Headline.Text = title;
        Subtitle.Text = subtitle;
        Subtitle.Visibility = subtitle.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        TabNote.Text = note;
        AddButton.Content = Tabs.SelectedIndex == Watchlist ? "+ Acompanhar ativo" : "+ Novo investimento";
        ApplyPanels();
        if (!animate) return;
        MotionFx.GlyphDecode(EyebrowText, durationMs: 700);
        MotionFx.GlyphDecode(Headline, durationMs: 900);
    }

    private void ApplyPanels()
    {
        var classic = ShowsClassicWatchlist;
        Container.Visibility = Current is null || classic ? Visibility.Visible : Visibility.Collapsed;
        PortfolioView.Visibility = classic ? Visibility.Collapsed : Visibility.Visible;
        ClassicWatchlist.Visibility = classic ? Visibility.Visible : Visibility.Collapsed;
        foreach (var view in Analytics) view.Visibility = view == Current && !classic ? Visibility.Visible : Visibility.Collapsed;
        FitToWindow();
    }

    /// <summary>Carteira and the plain Watchlist end above the dock; the analytics are as tall as they need.</summary>
    private void FitToWindow() => Body.Height = Container.Visibility == Visibility.Visible && Scroller.ActualHeight > 0 ? Scroller.ActualHeight : double.NaN;

    private async Task LoadAnalyticsAsync()
    {
        if (Current is not { } view) return;
        await view.LoadAsync();
        if (view != Current) return;
        ApplyPanels();
        Render();
        StartOrbit();
    }

    // ───────────── Render ─────────────

    private void Render()
    {
        if (ViewModel.IsWatchlistMode) RenderWatchlist();
        else RenderPortfolio();
    }

    private void RenderPortfolio()
    {
        CurrentText.Text = Money(ViewModel.CurrentValue);
        InvestedText.Text = Money(ViewModel.TotalInvested);
        var ret = ViewModel.GainLossPercent;
        ReturnText.Text = $"{(ret >= 0 ? "+" : "−")}{Math.Abs(ret).ToString("N2", PtBr)}%";
        ReturnText.Foreground = Res(ret >= 0 ? "FaGreenBrush" : "FaPinkBrush");

        var gain = ViewModel.CurrentValue - ViewModel.TotalInvested;
        AppreciationText.Text = $"{(gain >= 0 ? "+" : "−")} {Money(Math.Abs(gain))}";
        AppreciationText.Foreground = Res(gain >= 0 ? "FaGreenBrush" : "FaSoftBrush");
        InvestedCaption.Text = $"{Money(ViewModel.TotalInvested)} aportados";
        CurrentCaption.Text = $"{Money(ViewModel.CurrentValue)} atuais";
        var capital = ViewModel.CapitalShare;
        CapitalPart.Width = new GridLength(Math.Max(capital, 0.0001), GridUnitType.Star);
        GainPart.Width = new GridLength(Math.Max(1 - capital, 0), GridUnitType.Star);
        CapitalBar.Background = Res(gain >= 0 ? "FaGreenBrush" : "FaRaisedHoverBrush");

        // Metric count on the indicators (first reveal of the session from zero, then from the last value shown);
        // capital bar growth and allocation ring sweep once per session when the portfolio first appears.
        if (ViewModel.CurrentValue != 0)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                Motion.CountUp(CurrentText, "inv.current");
                Motion.CountUp(InvestedText, "inv.invested");
                if (Motion.FirstReveal("inv.charts"))
                {
                    Motion.GrowFromLeft(CapitalBar, MotionTokens.Long, 120);
                    Motion.SweepIn(Donut);
                }
            });
        }

        SetHistoryCaption(ViewModel.HistoryCaption);
        foreach (var chip in new[] { Range1M, Range3M, Range1Y, RangeAll })
        {
            var on = (string)chip.Tag == ViewModel.SelectedRange;
            chip.Foreground = Res(on ? "FaInkBrush" : "FaMutedBrush");
            chip.Background = Res(on ? "FaRaisedHoverBrush" : "FaTransparentBrush");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(chip, on ? "Selecionado" : "");
        }

        DrawDonut();

        AssetList.Children.Clear();
        foreach (var row in ViewModel.AssetRows) AssetList.Children.Add(BuildAssetRow(row, watch: false));
        // Grid stagger: asset rows arrive in sequence the first time the portfolio appears in the session.
        if (AssetList.Children.Count > 0 && Motion.FirstReveal("inv.assets")) Motion.Stagger(AssetList.Children.ToList(), 45, 10);
        AssetsEmpty.Visibility = ViewModel.AssetRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderWatchlist()
    {
        var count = ViewModel.AssetRows.Count;
        WatchCountText.Text = (count == 1 ? "1 ativo" : $"{count} ativos") + (_watchlist.HasFailed ? " · análises indisponíveis" : "");
        var empty = count == 0;
        // The invitation is for an empty list; with assets the list takes the whole panel.
        Hero.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        HeroRow.MinHeight = empty ? 180 : 0;
        HeroRow.Height = empty ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        WatchListRow.Height = empty ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        WatchEmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        WatchScroller.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        WatchList.Children.Clear();
        foreach (var row in ViewModel.AssetRows) WatchList.Children.Add(BuildAssetRow(row, watch: true));
        if (WatchList.Children.Count > 0 && Motion.FirstReveal("inv.watch")) Motion.Stagger(WatchList.Children.ToList(), 45, 10);
    }

    private void DrawDonut()
    {
        Donut.Children.Clear();
        Legend.Children.Clear();
        Legend.RowDefinitions.Clear();
        Legend.ColumnDefinitions.Clear();
        Legend.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Legend.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var size = Donut.Width;
        const double thickness = 14;
        var r = (size - thickness) / 2;
        var center = size / 2;
        var slices = ViewModel.Allocation.ToList();

        if (slices.Count == 0)
        {
            Donut.Children.Add(new Ellipse { Width = size - thickness, Height = size - thickness, Stroke = Res("FaLineBrush"), StrokeThickness = thickness });
            Legend.RowDefinitions.Add(new RowDefinition());
            Legend.Children.Add(new TextBlock { Text = "Sem posições na carteira.", Style = (Style)Application.Current.Resources["FaMutedText"], FontSize = 14 });
            return;
        }

        double start = -90;
        var gap = slices.Count > 1 ? 2.5 : 0;
        foreach (var s in slices)
        {
            var sweep = s.Share * 360;
            if (sweep >= 359.9)
            {
                Donut.Children.Add(new Ellipse { Width = size - thickness, Height = size - thickness, Stroke = s.Brush, StrokeThickness = thickness });
            }
            else if (sweep - gap > 0.5)
            {
                Donut.Children.Add(Arc(center, r, start + gap / 2, sweep - gap, s.Brush, thickness));
            }
            start += sweep;

            var row = Legend.RowDefinitions.Count;
            Legend.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = s.Label, FontSize = 15, Foreground = Res("FaMutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 160 };
            var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { Parts.Swatch(s.Brush), label } };
            var pct = new TextBlock { Text = Values.HideValues ? "—" : s.ShareText, FontSize = 15, Foreground = Res("FaInkBrush") };
            Grid.SetRow(name, row); Grid.SetRow(pct, row); Grid.SetColumn(pct, 1);
            Legend.Children.Add(name); Legend.Children.Add(pct);
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Donut,
            "Alocação: " + string.Join(", ", slices.Select(s => $"{s.Label} {s.ShareText}")));
    }

    private static Path Arc(double c, double r, double startDeg, double sweepDeg, Brush brush, double thickness)
    {
        static Windows.Foundation.Point At(double c, double r, double deg)
        {
            var rad = deg * Math.PI / 180;
            return new Windows.Foundation.Point(c + r * Math.Cos(rad), c + r * Math.Sin(rad));
        }
        var figure = new PathFigure { StartPoint = At(c, r, startDeg), IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = At(c, r, startDeg + sweepDeg),
            Size = new Windows.Foundation.Size(r, r),
            IsLargeArc = sweepDeg > 180,
            SweepDirection = SweepDirection.Clockwise
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return new Path { Data = geometry, Stroke = brush, StrokeThickness = thickness };
    }

    private Button BuildAssetRow(AssetRow row, bool watch)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        foreach (var w in new[] { 36.0, 0, 0, 0, 0, 0 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w > 0 ? new GridLength(w) : GridLength.Auto });
        grid.ColumnDefinitions[1].Width = new GridLength(308, GridUnitType.Star);
        grid.ColumnDefinitions[2].Width = new GridLength(158, GridUnitType.Star);
        grid.ColumnDefinitions[3].Width = new GridLength(259, GridUnitType.Star);
        grid.ColumnDefinitions[4].Width = new GridLength(187, GridUnitType.Star);
        // Weights from Figma 07 column starts at 1440 (ticker 446, valor 620, % 895, Ver detalhes 1098).
        grid.ColumnDefinitions[5].Width = new GridLength(256, GridUnitType.Star);

        var ticker = row.Ticker == "—" ? row.Name : row.Ticker;
        var badgeText = new string(ticker.Where(char.IsLetterOrDigit).Take(3).ToArray()).ToUpperInvariant();
        var badge = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Background = Res("FaRaisedBrush"),
            Child = new TextBlock { Text = badgeText, FontFamily = (FontFamily)Application.Current.Resources["FaFontMono"], FontSize = 10, CharacterSpacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("FaMutedBrush") }
        };
        grid.Children.Add(badge);

        void Add(string text, int col, Brush brush)
        {
            var tb = new TextBlock { Text = text, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Foreground = brush, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = Microsoft.UI.Text.FontWeights.Normal };
            Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
        }
        var value = watch ? row.Source.CurrentPrice : row.Source.CurrentValue;
        Add(row.Name + (row.Source.IsPinned ? "  ★" : ""), 1, Res("FaInkBrush"));
        Add(row.Ticker, 2, Res("FaInkBrush"));
        Add(Money(value), 3, Res("FaInkBrush"));
        Add(watch ? "" : row.ReturnText, 4, row.ReturnBrush);
        Add("Ver detalhes", 5, Res("FaSoftBrush"));

        var button = new Button
        {
            Style = (Style)Application.Current.Resources["FaButtonBase"],
            Background = Res("FaTransparentBrush"),
            Padding = new Thickness(0, 2, 8, 2),
            MinHeight = 40,
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = grid,
            Tag = row.Source
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{row.Name}, {row.Ticker}, {Money(value)}{(watch ? "" : ", " + row.ReturnText)}. Ver detalhes");
        button.Click += async (_, _) => await ShowDetailsAsync(row.Source);
        button.ContextFlyout = BuildAssetMenu(row.Source);
        return button;
    }

    private MenuFlyout BuildAssetMenu(InvestmentDto item)
    {
        var menu = new MenuFlyout();
        void Add(string text, string glyph, Action action)
        {
            var mi = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Add("Ver detalhes", "", () => _ = ShowDetailsAsync(item));
        if (!item.IsWatchlist)
        {
            Add("Registrar compra", "", () => RecordInvestmentTransaction(item, "investment_buy"));
            Add("Registrar venda", "", () => RecordInvestmentTransaction(item, "investment_sell"));
            Add("Registrar rendimento", "", () => RecordInvestmentTransaction(item, "investment_yield"));
        }
        Add(item.IsPinned ? "Remover destaque" : "Destacar", "", () => _ = ViewModel.TogglePinCommand.ExecuteAsync(item.Id));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Editar", "", () => EditInvestment(item));
        Add("Excluir", "", () => DeleteInvestment(item.Id));
        return menu;
    }

    // ───────────── Details ─────────────

    private static string AssetTypeLabel(string type) => type.ToLowerInvariant() switch
    {
        "stock" => "Ações",
        "fii" => "FIIs",
        "cdb" => "CDB",
        "lca" or "lci" => "LCI / LCA",
        "tesouro" => "Tesouro Direto",
        "crypto" => "Cripto",
        "fund" => "Fundos",
        _ => type
    };

    private async Task ShowDetailsAsync(InvestmentDto item)
    {
        var res = Application.Current.Resources;
        var body = new StackPanel { Spacing = 20 };

        var facts = new List<(string Label, string Value, Brush? Brush)>
        {
            ("TICKER", string.IsNullOrWhiteSpace(item.Ticker) ? "—" : item.Ticker!, null),
            ("CLASSE", AssetTypeLabel(item.AssetType), null),
            ("PREÇO ATUAL", Money(item.CurrentPrice), null)
        };
        if (!item.IsWatchlist)
        {
            facts.Add(("QUANTIDADE", item.Quantity.ToString("0.########", PtBr), null));
            facts.Add(("PREÇO MÉDIO", Money(item.AveragePrice), null));
            facts.Add(("VALOR ATUAL", Money(item.CurrentValue), null));
            facts.Add(("INVESTIDO", Money(item.TotalInvested), null));
            facts.Add(("RENTABILIDADE", $"{(item.GainLossPercent >= 0 ? "+" : "−")}{Math.Abs(item.GainLossPercent).ToString("N2", PtBr)}%", Res(item.GainLossPercent >= 0 ? "FaGreenBrush" : "FaPinkBrush")));
            facts.Add(("RENDIMENTOS", Money(item.AccumulatedYield), null));
        }

        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 18 };
        for (var c = 0; c < 3; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < facts.Count; i++)
        {
            if (i % 3 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cell = new StackPanel { Spacing = 4 };
            cell.Children.Add(new TextBlock { Text = facts[i].Label, FontFamily = (FontFamily)Application.Current.Resources["FaFontMono"], FontSize = 11, CharacterSpacing = 20, Foreground = Res("FaMutedBrush") });
            cell.Children.Add(new TextBlock { Text = facts[i].Value, FontFamily = (FontFamily)res["FaFontDisplay"], FontSize = 20, Foreground = facts[i].Brush ?? Res("FaInkBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetRow(cell, i / 3);
            Grid.SetColumn(cell, i % 3);
            grid.Children.Add(cell);
        }
        body.Children.Add(Parts.Columns(32, (1.15, new AssetChart(item, 12, Values.HideValues)), (1, grid)));

        string? chosen = null;
        ContentDialog? dialogRef = null;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        void Action(string text, string key)
        {
            var b = new Button { Content = text, Height = 40, Padding = new Thickness(16, 0, 16, 0), Style = (Style)res["FaRaisedButton"] };
            b.Click += (_, _) => { chosen = key; dialogRef?.Hide(); };
            actions.Children.Add(b);
        }
        if (!item.IsWatchlist)
        {
            Action("Registrar compra", "buy");
            Action("Registrar venda", "sell");
            Action("Rendimento", "yield");
        }
        Action(item.IsPinned ? "Remover destaque" : "Destacar", "pin");
        Action("Excluir", "delete");
        body.Children.Add(actions);

        var (dialog, frame) = DesignedDialog.Create(XamlRoot, item.IsWatchlist ? "INVESTIMENTOS / OBSERVAR" : "INVESTIMENTOS / CARTEIRA",
            item.Name, "Editar ativo", body, 1120);
        dialogRef = dialog;
        frame.ShowRequiredNote = false;
        var result = await dialog.ShowSafelyAsync(this);
        if (result == ContentDialogResult.Primary) chosen = "edit";

        switch (chosen)
        {
            case "edit": EditInvestment(item); break;
            case "buy": RecordInvestmentTransaction(item, "investment_buy"); break;
            case "sell": RecordInvestmentTransaction(item, "investment_sell"); break;
            case "yield": RecordInvestmentTransaction(item, "investment_yield"); break;
            case "pin": await ViewModel.TogglePinCommand.ExecuteAsync(item.Id); break;
            case "delete": DeleteInvestment(item.Id); break;
        }
    }

    // ───────────── Range / rebalance ─────────────

    // Digit Roll on the period figure: up when the change grew, down when it shrank.
    private void SetHistoryCaption(string value)
    {
        var from = MicroFx.NumberIn(HistoryCaption.Text); var to = MicroFx.NumberIn(value);
        if (from is null || to is null || !HistoryCaption.IsLoaded) { HistoryCaption.Text = value; return; }
        MicroFx.RollText(HistoryCaption, value, to >= from ? 1 : -1);
    }

    private void Range_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string range }) ViewModel.SelectedRange = range;
    }

    private async void Rebalance_Click(object sender, RoutedEventArgs e) => await ShowRebalanceAsync();

    /// <summary>Rebalancing planner on top of the existing calculation; it only simulates, nothing is saved.</summary>
    private async Task ShowRebalanceAsync()
    {
        if (ViewModel.Investments.Sum(x => x.CurrentValue) <= 0)
        {
            await DesignedDialog.ConfirmAsync(XamlRoot, "INVESTIMENTOS / REBALANCEAMENTO", "Rebalanceamento",
                "Registre ativos na carteira real para simular o rebalanceamento.", "Entendi");
            return;
        }

        ViewModel.LoadRebalanceData();
        var res = Application.Current.Resources;
        var body = new Grid { ColumnSpacing = 28 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new StackPanel { Spacing = 10 };
        left.Children.Add(new TextBlock { Text = "Aporte (R$)", Style = (Style)res["FaLabelText"], FontSize = 14 });
        var aporte = new NumberBox { Value = ViewModel.AporteValue, Minimum = 0, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(aporte, "Aporte");
        aporte.ValueChanged += (_, a) => { if (!double.IsNaN(a.NewValue)) ViewModel.AporteValue = a.NewValue; };
        left.Children.Add(aporte);
        left.Children.Add(new TextBlock { Text = "CLASSE · ATUAL · META", Margin = new Thickness(0, 12, 0, 0), FontFamily = (FontFamily)Application.Current.Resources["FaFontMono"], FontSize = 11, CharacterSpacing = 20, Foreground = Res("FaMutedBrush") });
        foreach (var item in ViewModel.RebalanceItems)
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.Children.Add(new TextBlock { Text = item.CategoryName, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("FaInkBrush") });
            var current = new TextBlock { Text = item.CurrentPercentageText, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("FaMutedBrush") };
            Grid.SetColumn(current, 1);
            row.Children.Add(current);
            var target = new NumberBox
            {
                Value = item.TargetPercentage, Minimum = 0, Maximum = 100, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                // A target that starts at the exact current share shows one decimal.
                NumberFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter
                {
                    IntegerDigits = 1, FractionDigits = 1,
                    NumberRounder = new Windows.Globalization.NumberFormatting.IncrementNumberRounder { Increment = 0.1 }
                }
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(target, $"Meta de {item.CategoryName} em porcentagem");
            target.ValueChanged += (_, a) => { if (!double.IsNaN(a.NewValue)) item.TargetPercentage = a.NewValue; };
            Grid.SetColumn(target, 2);
            row.Children.Add(target);
            left.Children.Add(row);
        }
        body.Children.Add(left);

        var right = new StackPanel { Spacing = 8 };
        Grid.SetColumn(right, 1);
        right.Children.Add(new TextBlock { Text = "PLANO DE AÇÃO", FontFamily = (FontFamily)Application.Current.Resources["FaFontMono"], FontSize = 11, CharacterSpacing = 20, Foreground = Res("FaMutedBrush") });
        var plan = new StackPanel { Spacing = 6 };
        right.Children.Add(plan);
        var projected = new TextBlock { Margin = new Thickness(0, 10, 0, 0), Style = (Style)res["FaMutedText"], FontSize = 14, TextWrapping = TextWrapping.Wrap };
        right.Children.Add(projected);
        body.Children.Add(right);

        void RenderPlan()
        {
            plan.Children.Clear();
            foreach (var p in ViewModel.ActionPlanItems)
            {
                var g = new Grid { Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(8), Background = Res("FaBgBrush") };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var key = p.ActionType switch { "APORTAR" => "FaGreenBrush", "EXCESSO" => "FaSoftBrush", _ => "FaMutedBrush" };
                var l = new StackPanel { Spacing = 2 };
                l.Children.Add(new TextBlock { Text = p.ActionType, FontFamily = (FontFamily)Application.Current.Resources["FaFontMono"], FontSize = 11, CharacterSpacing = 20, Foreground = Res(key) });
                l.Children.Add(new TextBlock { Text = p.ClassName, FontSize = 15, Foreground = Res("FaInkBrush") });
                g.Children.Add(l);
                var v = new TextBlock { Text = Money(p.Value), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Foreground = Res(key) };
                Grid.SetColumn(v, 1);
                g.Children.Add(v);
                plan.Children.Add(g);
            }
            if (ViewModel.ActionPlanItems.Count == 0)
                plan.Children.Add(new TextBlock { Text = "Carteira alinhada às metas.", Style = (Style)res["FaMutedText"], FontSize = 14 });
            // Targets are saved on this device as they are typed; the plan itself is only a simulation.
            projected.Text = (ViewModel.TargetSumWarning is { } warning ? warning + " " : "")
                + $"Patrimônio após o aporte: {ViewModel.PatrimonioProjetadoText}. Simulação — nada é registrado.";
        }
        NotifyCollectionChangedEventHandler onPlan = (_, _) => DispatcherQueue.TryEnqueue(RenderPlan);
        ViewModel.ActionPlanItems.CollectionChanged += onPlan;
        RenderPlan();

        var scroller = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var (dialog, frame) = DesignedDialog.Create(XamlRoot, "INVESTIMENTOS / REBALANCEAMENTO", "Rebalanceamento", "Concluir", scroller, 900);
        frame.ShowRequiredNote = false;
        await dialog.ShowSafelyAsync(this);
        ViewModel.ActionPlanItems.CollectionChanged -= onPlan;
    }

    // ───────────── Orbit (Watchlist empty state) ─────────────

    private void BuildOrbit()
    {
        var grey = new SolidColorBrush(Windows.UI.Color.FromArgb(0x66, 0xA0, 0xA2, 0xAE));
        var plum = new SolidColorBrush(Windows.UI.Color.FromArgb(0x99, 0xB0, 0x3C, 0x78));
        Ellipse Ring(double w, double h, double x, double y, Brush b, double angle = 0)
        {
            var e = new Ellipse { Width = w, Height = h, Stroke = b, StrokeThickness = 1, RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5) };
            if (angle != 0) e.RenderTransform = new RotateTransform { Angle = angle };
            Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
            return e;
        }
        Orbit.Children.Add(Ring(250, 180, 30, 20, grey, 35));
        Orbit.Children.Add(Ring(180, 180, 75, 20, grey));
        Orbit.Children.Add(Ring(72, 72, 129, 74, Res("FaSoftBrush")));
        var core = new Ellipse { Width = 16, Height = 16, Fill = Res("FaPinkBrush") };
        Canvas.SetLeft(core, 157); Canvas.SetTop(core, 102);
        Orbit.Children.Add(core);

        // The tilted pink orbit carries a small planet; it turns slowly unless motion is reduced.
        var spinner = new Canvas { Width = 330, Height = 220, RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5) };
        spinner.Children.Add(Ring(330, 120, 0, 50, plum, -22));
        var planet = new Ellipse { Width = 10, Height = 10, Fill = Res("FaPinkBrush") };
        Canvas.SetLeft(planet, 300); Canvas.SetTop(planet, 52);
        spinner.Children.Add(planet);
        spinner.RenderTransform = new RotateTransform();
        // Rasterise the vector art once; the sway then only transforms a cached bitmap (lower CPU per frame).
        spinner.CacheMode = new BitmapCache();
        Orbit.Children.Add(spinner);
        _orbitSpinTarget = spinner;
    }

    private Canvas? _orbitSpinTarget;

    // Performance: the ambient orbit only runs while the Watchlist art is on screen, the window is active and
    // the motion level is Completo. A constant loop elsewhere cost ~16 % of a core with the page idle.
    private void StartOrbit()
    {
        var shouldRun = IsLoaded && ShowsClassicWatchlist && Motion.AnimationsEnabled && _windowActive;
        if (!shouldRun || _orbitSpinTarget?.RenderTransform is not RotateTransform rotate)
        {
            _orbitSpin?.Stop();
            return;
        }
        _orbitSpin ??= CreateSpin(rotate);
        _orbitSpin.Begin();
    }

    private bool _windowActive = true;

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        _windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        StartOrbit();
    }

    private void MotionLevel_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(StartOrbit);

    private static Storyboard CreateSpin(RotateTransform rotate)
    {
        var anim = new DoubleAnimation { From = -6, To = 6, Duration = TimeSpan.FromSeconds(9), AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Storyboard.SetTarget(anim, rotate);
        Storyboard.SetTargetProperty(anim, "Angle");
        var sb = new Storyboard();
        sb.Children.Add(anim);
        return sb;
    }

    // ───────────── Create / edit / delete (unchanged flows) ─────────────

    private async void AddInvestment_Click(object sender, RoutedEventArgs e) => await OpenCreateAsync();

    private async void AddWatch_Click(object sender, RoutedEventArgs e) => await OpenCreateAsync();

    public async Task OpenCreateAsync()
    {
        var dialog = new AddInvestmentDialog
        {
            XamlRoot = this.XamlRoot
        };
        dialog.PresetWatchlist(ViewModel.IsWatchlistMode);

        var result = await dialog.ShowSafelyAsync(this);
        if (result == ContentDialogResult.Primary)
        {
            if (string.IsNullOrWhiteSpace(dialog.InvestmentName) || dialog.Quantity <= 0 || dialog.AveragePrice < 0)
            {
                return;
            }

            var request = new CreateInvestmentRequest
            {
                Name = dialog.InvestmentName,
                Ticker = dialog.Ticker,
                AssetType = dialog.AssetType,
                Quantity = dialog.Quantity,
                AveragePrice = dialog.AveragePrice,
                CurrentPrice = dialog.CurrentPrice,
                RiskLevel = dialog.RiskLevel,
                CurrencyCode = "BRL",
                IndexerType = dialog.IndexerType,
                IndexerRate = dialog.IndexerRate,
                IndexerAdditionalRate = dialog.IndexerAdditionalRate,
                IsWatchlist = dialog.IsWatchlist,
                AccountId = dialog.AccountId,
                PurchaseDate = dialog.PurchaseDate
            };

            await ViewModel.CreateInvestmentCommand.ExecuteAsync(request);
            await LoadAnalyticsAsync();
        }
    }

    internal async void EditInvestment(InvestmentDto existing)
    {
        var dialog = new AddInvestmentDialog(existing)
        {
            XamlRoot = this.XamlRoot
        };

        var result = await dialog.ShowSafelyAsync(this);
        if (result == ContentDialogResult.Primary)
        {
            if (string.IsNullOrWhiteSpace(dialog.InvestmentName) || dialog.Quantity <= 0 || dialog.AveragePrice < 0)
            {
                return;
            }

            var request = new UpdateInvestmentRequest
            {
                Name = dialog.InvestmentName,
                Ticker = dialog.Ticker,
                AssetType = dialog.AssetType,
                Quantity = dialog.Quantity,
                AveragePrice = dialog.AveragePrice,
                CurrentPrice = dialog.CurrentPrice,
                RiskLevel = dialog.RiskLevel,
                IsActive = existing.IsActive,
                IndexerType = dialog.IndexerType,
                IndexerRate = dialog.IndexerRate,
                IndexerAdditionalRate = dialog.IndexerAdditionalRate,
                IsWatchlist = dialog.IsWatchlist,
                // The form is pre-filled with the current account and purchase date; if the account
                // list failed to load, keep the stored account instead of clearing it.
                AccountId = dialog.AccountId ?? existing.AccountId,
                PurchaseDate = dialog.PurchaseDate,
                // Editing must not change the highlight: keep the asset's current pin state.
                IsPinned = existing.IsPinned,
                LockVersion = existing.LockVersion
            };

            await ViewModel.UpdateInvestmentCommand.ExecuteAsync((existing.Id, request));
            await LoadAnalyticsAsync();
        }
    }

    internal async void DeleteInvestment(Guid id)
    {
        var name = ViewModel.Investments.FirstOrDefault(x => x.Id == id)?.Name ?? "este ativo";
        var ok = await DesignedDialog.ConfirmAsync(XamlRoot, "INVESTIMENTOS", "Excluir ativo",
            $"“{name}” sai da sua lista. Esta ação não pode ser desfeita.", "Excluir");
        if (ok)
        {
            await ViewModel.DeleteInvestmentCommand.ExecuteAsync(id);
            await LoadAnalyticsAsync();
        }
    }

    internal async void RecordInvestmentTransaction(InvestmentDto investment, string type)
    {
        try
        {
            var apiClient = App.Host.Services.GetRequiredService<ApiClient>();
            var accounts = await apiClient.GetAccountsAsync();
            var investments = new List<InvestmentDto> { investment };

            var dialog = new AddTransactionDialog(accounts, [], investments, type, investment.Id)
            {
                XamlRoot = this.XamlRoot
            };

            var result = await dialog.ShowSafelyAsync(this);
            if (result == ContentDialogResult.Primary)
            {
                if (string.IsNullOrWhiteSpace(dialog.Description) || dialog.Amount <= 0)
                {
                    return;
                }

                var request = new UpsertTransactionRequest
                {
                    TransactionType = type,
                    Description = dialog.Description,
                    AmountExpected = dialog.Amount,
                    AmountActual = dialog.Amount,
                    CompetenceDate = dialog.CompetenceDate,
                    AccountId = dialog.AccountId,
                    Status = "confirmed",
                    InvestmentId = dialog.InvestmentId,
                    InvestmentQuantity = dialog.InvestmentQuantity,
                    UnitPrice = dialog.UnitPrice,
                    FeesAmount = dialog.FeesAmount,
                    TaxesAmount = dialog.TaxesAmount
                };

                await apiClient.CreateTransactionAsync(request);
                await ViewModel.LoadCommand.ExecuteAsync(null);
                await LoadAnalyticsAsync();
                App.Host.Services.GetRequiredService<InfoBarService>().Success("Transação de investimento registrada com sucesso!");
            }
        }
        catch (Exception ex)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Error($"Erro ao registrar transação: {ex.Message}");
        }
    }
}
