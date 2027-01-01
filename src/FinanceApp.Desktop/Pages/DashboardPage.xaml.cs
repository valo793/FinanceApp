using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace FinanceApp.Desktop.Pages;

public sealed partial class DashboardPage : Page
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    private readonly OverviewView _overview = new();
    private readonly ProjectionsView _projections = new() { Visibility = Visibility.Collapsed };

    public DashboardViewModel ViewModel { get; }

    public DashboardPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<DashboardViewModel>();
        InitializeComponent();
        Tabs.SetTabs(("Visão geral", "home"), ("Projeções", "target"));
        Tabs.Requested += SelectTab;
        OverviewPanel.Children.Insert(0, _overview);
        TrackHost.Children.Add(_projections);
        ApplyTab(animate: false);
        var focus = new Studio.EditingFocus(Root, Scroller, Header, Tabs, MonthCards);
        foreach (var view in new AnalyticsView[] { _overview, _projections }) view.EditingChanged += focus.Set;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Unloaded += (_, _) => MotionFx.HideSkeleton(this);
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        Loaded += async (_, _) =>
        {
            MonthText.Text = DateTime.Now.ToString("MMM yyyy", PtBr).Replace(".", "").ToUpperInvariant();
            MotionFx.EditorialHeader(Header, Headline, "dashboard");
            MotionFx.GridStagger(Cards, 55);
            Render();
            PlayMetrics();
            // Universal Skeleton until the first overview of the session arrives (no artificial minimum time).
            if (ViewModel.Overview is null)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (ViewModel.Overview is null) MotionFx.ShowSkeleton(this, Cards);
                });
            var analytics = Current.LoadAsync();
            await ViewModel.LoadCommand.ExecuteAsync(null);
            MotionFx.HideSkeleton(this);
            await analytics;
        };
    }

    private Border[] Cards => [SaldoCard, SpendCard, RecurringCard];

    private AnalyticsView Current => Tabs.SelectedIndex == 0 ? _overview : _projections;

    private bool _trackPending;

    private async void SelectTab(int index)
    {
        if (_trackPending || !await Studio.StudioHost.LeaveAsync()) return;
        _trackPending = true;
        MotionFx.TrackSwap(TrackHost, () =>
        {
            _trackPending = false;
            Tabs.Select(index, animate: true);
            ApplyTab(animate: true);
            _ = Current.LoadAsync();
        }, index > Tabs.SelectedIndex ? 1 : -1, scroller: Scroller);
    }

    private void ApplyTab(bool animate)
    {
        var overview = Tabs.SelectedIndex == 0;
        Headline.Text = overview ? "Visão geral" : "Projeções";
        Subtitle.Text = overview ? "Saúde financeira, patrimônio e fluxo de caixa." : "Metas financeiras, capacidade de aporte e poder de compra.";
        OverviewPanel.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
        _projections.Visibility = overview ? Visibility.Collapsed : Visibility.Visible;
        if (animate) MotionFx.GlyphDecode(Headline, durationMs: 900);
    }

#if DEBUG
    internal void ProbeSkeleton() => MotionFx.ShowSkeleton(this, Cards);
#endif

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DashboardViewModel.Overview) or nameof(DashboardViewModel.ErrorMessage))
            DispatcherQueue.TryEnqueue(() => MotionFx.HideSkeleton(this));
        if (e.PropertyName is nameof(DashboardViewModel.Overview) or nameof(DashboardViewModel.HideValues)
            or nameof(DashboardViewModel.ErrorMessage) or nameof(DashboardViewModel.CurrentBalanceText))
        {
            DispatcherQueue.TryEnqueue(Render);
        }
        if (e.PropertyName == nameof(DashboardViewModel.HideValues))
            DispatcherQueue.TryEnqueue(() =>
            {
                _overview.Refresh();
                _projections.Refresh();
                Motion.PrivacyReveal(SaldoContent, SpendList, Current);
            });
        // Every figure change goes through the metric count so the remembered value is always the one on screen.
        if (e.PropertyName is nameof(DashboardViewModel.Overview) or nameof(DashboardViewModel.CurrentBalanceText)
            or nameof(DashboardViewModel.HideValues)) PlayMetrics();
    }

    // Metric count on the figures (from zero on the first reveal of the session, then from the last value shown),
    // and the intro gestures (spend bar growth, card strands) once per session when data first arrives.
    private void PlayMetrics()
    {
        if (ViewModel.Overview is null) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            Motion.CountUp(BalanceText, "dash.balance");
            if (Motion.FirstReveal("dash.charts"))
            {
                Motion.GrowFromLeft(SpendBar, MotionTokens.Long, 120);
                SaldoWaves.Reveal(900, 30);
            }
        });
    }

    // The 1280×720 frame keeps body type and shrinks only the display type.
    private void ApplyDensity(Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 24 : 28;
        BalanceText.FontSize = compact ? 34 : 42;
        Header.Margin = new Thickness(0, 0, 0, compact ? 12 : 18);
        SpendCard.Padding = RecurringCard.Padding = compact ? new Thickness(17, 15, 17, 14) : new Thickness(21, 22, 21, 20);
        SaldoContent.Padding = compact ? new Thickness(17, 20, 17, 0) : new Thickness(21, 24, 21, 0);
        RecurringStack.Spacing = compact ? 8 : 12;
        RecurringTitle.Margin = new Thickness(0, compact ? 2 : 4, 0, 0);
        // Wave art occupies the lower ~40 % of the Saldo card in every frame.
        SaldoWaves.Height = MonthCards.Height * .38;
        SaldoWaves.Margin = new Thickness(compact ? 17 : 21, 0, 28, MonthCards.Height * .08);
    }

    private string Money(decimal value) => ViewModel.HideValues ? "R$ •••••" : value.ToString("C2", PtBr);

    private void Render()
    {
        var o = ViewModel.Overview;

        ErrorBanner.Visibility = string.IsNullOrEmpty(ViewModel.ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
        ErrorText.Text = ViewModel.ErrorMessage ?? string.Empty;

        RenderSpend(o);

        var pending = o?.PendingRecurrences ?? 0;
        if (pending == 0)
        {
            RecurringTitle.Text = "Um horizonte livre.";
            RecurringBody.Text = "Nenhuma recorrência pendente. Seus próximos compromissos aparecem aqui.";
        }
        else
        {
            RecurringTitle.Text = pending == 1 ? "1 compromisso à frente." : $"{pending} compromissos à frente.";
            RecurringBody.Text = "Recorrências pendentes neste mês. Confirme ou ajuste antes do vencimento.";
        }
    }

    private static readonly string[] SpendColorKeys = ["FaPinkBrush", "FaPaperBrush", "FaVioletBrush", "FaAmberBrush", "FaBlueBrush", "FaGreenBrush"];

    /// <summary>The API lists a fall in prices as a category; it is not money spent, and the analytics above already show it.</summary>
    private const string InvestmentLoss = "Investimentos (Perda)";

    private void RenderSpend(FinanceApp.Contracts.Dashboards.DashboardOverviewDto? o)
    {
        var cats = o?.ExpenseByCategory?.Where(x => x.Amount > 0 && x.Name != InvestmentLoss).OrderByDescending(x => x.Amount).ToList() ?? [];
        SpendBar.Children.Clear();
        SpendBar.ColumnDefinitions.Clear();
        SpendList.Children.Clear();
        SpendEmpty.Visibility = cats.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (cats.Count == 0) return;

        // Top five categories keep their own tone; the remainder folds into the last segment.
        var shown = cats.Take(5).ToList();
        var rest = cats.Skip(5).Sum(x => x.Amount);
        var segments = shown.Select(x => (x.Name, x.Amount)).ToList();
        if (rest > 0) segments.Add(("Outros", rest));

        for (int i = 0; i < segments.Count; i++)
        {
            var brush = (Brush)Application.Current.Resources[SpendColorKeys[i % SpendColorKeys.Length]];
            SpendBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)segments[i].Amount, GridUnitType.Star) });
            var seg = new Border { Background = brush, CornerRadius = new CornerRadius(4), Margin = new Thickness(i == 0 ? 0 : -4, 0, 0, 0) };
            Canvas.SetZIndex(seg, segments.Count - i);
            Grid.SetColumn(seg, i);
            SpendBar.Children.Add(seg);

            var row = Parts.Columns(10,
                (0, Parts.Swatch(brush)),
                (1, new TextBlock { Text = segments[i].Name, FontSize = 15, Foreground = (Brush)Application.Current.Resources["FaMutedBrush"], TextTrimming = TextTrimming.CharacterEllipsis }),
                (0, new TextBlock { Text = Money(segments[i].Amount), FontSize = 15, Foreground = (Brush)Application.Current.Resources["FaInkBrush"] }));
            AutomationPropertiesSet(row, $"{segments[i].Name}: {Money(segments[i].Amount)}");
            SpendList.Children.Add(row);
        }
    }

    private static void AutomationPropertiesSet(UIElement e, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(e, name);

    private void OpenRecurring_Click(object sender, RoutedEventArgs e) => (App.MainWindow as MainWindow)?.NavigateFrom(RecurringCard, "recurring");
}
