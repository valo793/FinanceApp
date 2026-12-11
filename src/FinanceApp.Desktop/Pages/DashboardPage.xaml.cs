using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Pages;

public sealed partial class DashboardPage : Page
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private decimal? _accumulatedPercent;

    public DashboardViewModel ViewModel { get; }

    public DashboardPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<DashboardViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Unloaded += (_, _) => MotionFx.HideSkeleton(this);
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        SaldoCard.SizeChanged += (_, _) => ApplyDensity(new Size(Root.ActualWidth, Root.ActualHeight));
        Loaded += async (_, _) =>
        {
            UpdateMonth();
            // Grid stagger: each Bento card arrives on its own beat.
            MotionFx.EditorialHeader(Header, Headline, "dashboard");
            MotionFx.GridStagger(new UIElement[] { SaldoCard, PaperCard, ResultCard, CashCard, SpendCard, RecurringCard }, 55);
            Render();
            PlayMetrics();
            // Universal Skeleton until the first overview of the session arrives (no artificial minimum time).
            if (ViewModel.Overview is null)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (ViewModel.Overview is null) MotionFx.ShowSkeleton(this, new[] { SaldoCard, PaperCard, ResultCard, CashCard, SpendCard, RecurringCard });
                });
            await ViewModel.LoadCommand.ExecuteAsync(null);
            MotionFx.HideSkeleton(this);
            await LoadAccumulatedAsync();
        };
    }

#if DEBUG
    internal void ProbeSkeleton() => MotionFx.ShowSkeleton(this, new[] { SaldoCard, PaperCard, ResultCard, CashCard, SpendCard, RecurringCard });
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
            DispatcherQueue.TryEnqueue(() => Motion.PrivacyReveal(SaldoContent, InvestedText, ResultGrid, SpendList));
        // Every figure change goes through the metric count so the remembered value is always the one on screen.
        if (e.PropertyName is nameof(DashboardViewModel.Overview) or nameof(DashboardViewModel.CurrentBalanceText)
            or nameof(DashboardViewModel.InvestedNetWorthText) or nameof(DashboardViewModel.HideValues)) PlayMetrics();
    }

    // Metric count on the figures (from zero on the first reveal of the session, then from the last value shown),
    // and the intro gestures (spend bar growth, cash line trace) once per session when data first arrives.
    private void PlayMetrics()
    {
        if (ViewModel.Overview is null) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            Motion.CountUp(BalanceText, "dash.balance");
            Motion.CountUp(InvestedText, "dash.invested");
            Motion.CountUp(NetResultValue, "dash.net");
            if (Motion.FirstReveal("dash.charts"))
            {
                Motion.GrowFromLeft(SpendBar, MotionTokens.Long, 120);
                // Path Reveal: the cash line and the Saldo card strands draw themselves (stroke-dashoffset → 0).
                if (CashChartHost.Visibility == Visibility.Visible) MotionFx.DrawStroke(CashLine, 900, 200);
                SaldoWaves.Reveal(900, 30);
            }
        });
    }
    // The 1280×720 frame keeps body type and shrinks only the display type (headline 40→30, saldo 64→46).
    private void ApplyDensity(Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 30 : 40;
        BalanceText.FontSize = compact ? 46 : 64;
        RowGap.Height = new GridLength(compact ? 18 : 21);
        Header.Margin = new Thickness(0, 0, 0, compact ? 16 : 24);

        // Compact frame (1280×720) pulls the card insets in so nothing clips at 200 px card height.
        var inset = compact ? new Thickness(17, 15, 17, 14) : new Thickness(21, 22, 21, 20);
        PaperCard.Padding = compact ? new Thickness(17, 14, 17, 12) : new Thickness(21, 22, 21, 18);
        CashCard.Padding = inset;
        SpendCard.Padding = inset;
        RecurringCard.Padding = inset;
        ResultCard.Padding = new Thickness(compact ? 17 : 21, 0, compact ? 17 : 21, 0);
        ResultGrid.RowSpacing = compact ? 12 : 18;
        SaldoContent.Padding = compact ? new Thickness(17, 22, 17, 0) : new Thickness(21, 30, 21, 0);
        CashGrid.RowSpacing = compact ? 8 : 12;
        CashEmpty.Padding = compact ? new Thickness(14, 12, 14, 12) : new Thickness(16, 22, 16, 22);
        CashChartHost.Height = compact ? 70 : 110;
        RecurringStack.Spacing = compact ? 8 : 14;
        RecurringTitle.Margin = new Thickness(0, compact ? 4 : 10, 0, 0);

        // Wave art occupies the lower ~40 % of the Saldo card in every frame.
        var cardH = SaldoCard.ActualHeight > 0 ? SaldoCard.ActualHeight : 280;
        SaldoWaves.Height = Math.Max(60, cardH * 0.40);
        SaldoWaves.Margin = new Thickness(compact ? 17 : 21, 0, 28, Math.Max(14, cardH * 0.08));
    }

    private void UpdateMonth()
    {
        var now = DateTime.Now;
        var month = PtBr.DateTimeFormat.GetMonthName(now.Month);
        MonthEyebrow.Text = $"{month.ToUpperInvariant()} / {now.Year}";
        var title = char.ToUpper(month[0], PtBr) + month[1..] + " " + now.Year;
        MonthButtonText.Text = title;
        MonthFlyoutCurrent.Text = title;
    }

    private async System.Threading.Tasks.Task LoadAccumulatedAsync()
    {
        try
        {
            var summary = await App.Host.Services.GetRequiredService<ApiClient>().GetInvestmentSummaryAsync();
            _accumulatedPercent = summary?.GainLossPercent;
        }
        catch
        {
            _accumulatedPercent = null; // decorative caption only; the card still shows the invested total
        }
        Render();
    }

    private string Money(decimal value) => ViewModel.HideValues ? "R$ •••••" : value.ToString("C2", PtBr);

    private void Render()
    {
        var o = ViewModel.Overview;

        ErrorBanner.Visibility = string.IsNullOrEmpty(ViewModel.ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
        ErrorText.Text = ViewModel.ErrorMessage ?? string.Empty;

        // Resultado do mês: "– R$ 1.955,50" with a typographic minus, as in the Figma.
        var net = o?.NetResult ?? 0;
        NetResultValue.Text = ViewModel.HideValues ? "R$ •••••" : (net < 0 ? "– " : "") + Math.Abs(net).ToString("C2", PtBr);

        AccumulatedText.Text = _accumulatedPercent is { } p && !ViewModel.HideValues
            ? $"{(p >= 0 ? "+" : "–")}{Math.Abs(p).ToString("N2", PtBr)}% acumulado"
            : string.Empty;

        RenderCash(o);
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

    private void RenderCash(FinanceApp.Contracts.Dashboards.DashboardOverviewDto? o)
    {
        var points = o?.CashflowSeries?.OrderBy(x => x.Date).ToList() ?? [];
        CashCountText.Text = points.Count switch
        {
            0 => "Nenhum registro ainda",
            1 => "1 registro disponível",
            _ => $"{points.Count} registros disponíveis"
        };

        var hasTrend = points.Count >= 2;
        CashEmpty.Visibility = hasTrend ? Visibility.Collapsed : Visibility.Visible;
        CashChartHost.Visibility = hasTrend ? Visibility.Visible : Visibility.Collapsed;
        CashFootnote.Text = hasTrend
            ? $"{points[0].Date.ToString("dd MMM", PtBr)} — {points[^1].Date.ToString("dd MMM", PtBr)}"
            : "Histórico insuficiente para exibir tendência.";
        CashEmptyDate.Text = points.Count == 1
            ? $"—  {points[0].Date.ToString("dd MMM", PtBr).ToUpperInvariant().Replace(".", "")}  —"
            : "—  SEM REGISTROS  —";
        if (hasTrend) DrawCash(points.Select(x => (double)x.Balance).ToArray());
    }

    private double[] _cashValues = [];

    private void CashChart_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_cashValues.Length >= 2) DrawCash(_cashValues);
    }

    private void DrawCash(double[] values)
    {
        _cashValues = values;
        double w = CashChartHost.ActualWidth, h = CashChartHost.ActualHeight;
        if (w < 10 || h < 10) return;
        double min = values.Min(), max = values.Max();
        if (Math.Abs(max - min) < 0.0001) { min -= 1; max += 1; }
        Point At(int i) => new(i * w / (values.Length - 1), 6 + (h - 12) * (1 - (values[i] - min) / (max - min)));

        var line = new PathFigure { StartPoint = At(0), IsFilled = false };
        var area = new PathFigure { StartPoint = new Point(0, h), IsClosed = true };
        area.Segments.Add(new LineSegment { Point = At(0) });
        for (int i = 1; i < values.Length; i++)
        {
            line.Segments.Add(new LineSegment { Point = At(i) });
            area.Segments.Add(new LineSegment { Point = At(i) });
        }
        area.Segments.Add(new LineSegment { Point = new Point(w, h) });
        CashLine.Data = new PathGeometry { Figures = { line } };
        CashArea.Data = new PathGeometry { Figures = { area } };
        CashArea.Fill = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(0x55, 0xF3, 0x4E, 0x9C), Offset = 0 },
                new GradientStop { Color = Color.FromArgb(0x00, 0xF3, 0x4E, 0x9C), Offset = 1 }
            }
        };
    }

    private static readonly string[] SpendColorKeys = ["FaPinkBrush", "FaPaperBrush", "FaVioletBrush", "FaAmberBrush", "FaBlueBrush", "FaGreenBrush"];

    private void RenderSpend(FinanceApp.Contracts.Dashboards.DashboardOverviewDto? o)
    {
        var cats = o?.ExpenseByCategory?.Where(x => x.Amount > 0).OrderByDescending(x => x.Amount).ToList() ?? [];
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
            var seg = new Border { Background = brush, CornerRadius = new CornerRadius(8), Margin = new Thickness(i == 0 ? 0 : -8, 0, 0, 0) };
            Canvas.SetZIndex(seg, segments.Count - i);
            Grid.SetColumn(seg, i);
            SpendBar.Children.Add(seg);

            var row = new Grid();
            row.Children.Add(new TextBlock { Text = segments[i].Name, FontSize = 16, Foreground = (Brush)Application.Current.Resources["FaMutedBrush"], TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 120, 0) });
            row.Children.Add(new TextBlock { Text = Money(segments[i].Amount), FontSize = 16, Foreground = (Brush)Application.Current.Resources["FaInkBrush"], HorizontalAlignment = HorizontalAlignment.Right });
            AutomationPropertiesSet(row, $"{segments[i].Name}: {Money(segments[i].Amount)}");
            SpendList.Children.Add(row);
        }
    }

    private static void AutomationPropertiesSet(UIElement e, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(e, name);

    private void OpenRecurring_Click(object sender, RoutedEventArgs e) => (App.MainWindow as MainWindow)?.NavigateFrom(RecurringCard, "recurring");

    private void OpenTransactions_Click(object sender, RoutedEventArgs e) => (App.MainWindow as MainWindow)?.Navigate("transactions");
}
