using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Exceptions;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>
/// One analytics screen: the filter panel attached to the tab, and the content below it with its loading, error and
/// empty states. The layout is built once; later answers only update it, so charts and figures can morph.
/// </summary>
public abstract partial class AnalyticsView : UserControl
{
    private readonly Grid _host = new();
    private readonly Grid _filters = new() { ColumnSpacing = 10 };
    private readonly TextBlock _footnote = Parts.Text("", "FaMicroText", 11.5);
    private FrameworkElement? _content;
    private IReadOnlyList<UIElement> _cards = [];
    private CancellationTokenSource? _loading;
    private bool _hasData;

    protected AnalyticsView()
    {
        IsTabStop = false;
        _footnote.TextWrapping = TextWrapping.Wrap;
        _filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _filters.ColumnDefinitions.Add(new ColumnDefinition());
        _filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Content = Parts.Stack(Parts.ColumnGap, new Border
        {
            Style = Parts.Style("FaCard"), CornerRadius = new CornerRadius(22), Padding = new Thickness(20, 15, 20, 15), Child = _filters
        }, _host, _footnote);
        Unloaded += (_, _) => _loading?.Cancel();
    }

    protected static ApiClient Api => App.Host.Services.GetRequiredService<ApiClient>();

    protected static bool Hide => App.Host.Services.GetRequiredService<DashboardViewModel>().HideValues;

    /// <summary>The last answer had nothing to show.</summary>
    public bool IsEmpty { get; private protected set; }

    /// <summary>The last request failed.</summary>
    public bool HasFailed { get; private set; }

    protected void SetFilters(FrameworkElement[] left, FrameworkElement[]? right = null)
    {
        _filters.Children.Clear();
        _filters.Children.Add(Group(left));
        if (right is null) return;
        var group = Group(right);
        Grid.SetColumn(group, 2);
        _filters.Children.Add(group);

        static StackPanel Group(FrameworkElement[] items)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, MinHeight = 34 };
            foreach (var item in items) group.Children.Add(item);
            return group;
        }
    }

    /// <summary>Rows of cards, from top to bottom.</summary>
    protected abstract IReadOnlyList<FrameworkElement> Build();

    protected abstract Task FetchAsync(CancellationToken cancellationToken);

    /// <summary>Puts the last answer on screen. Also called when only the presentation changed.</summary>
    protected abstract void Render();

    protected void Footnote(string? text)
    {
        _footnote.Text = text ?? "";
        _footnote.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Refresh()
    {
        if (_hasData) Render();
    }

    public async Task LoadAsync()
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        if (_hasData) Fade(.55f);
        else ShowPlaceholders();
        try
        {
            await FetchAsync(loading.Token);
            if (loading.IsCancellationRequested) return;
            var first = !_hasData;
            _hasData = true;
            HasFailed = false;
            _content ??= Compose();
            Show(_content);
            Render();
            Fade(1);
            if (first) MotionFx.GridStagger(_cards, 55);
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (loading.IsCancellationRequested) return;
            _hasData = false;
            HasFailed = true;
            Footnote(null);
            Show(Message("ANÁLISES INDISPONÍVEIS", "Não foi possível carregar esta tela.", ex is ApiProblemException ? ex.Message : "Verifique sua conexão e tente de novo. Seus dados continuam salvos.",
                "Tentar de novo", () => _ = LoadAsync()));
        }
    }

    private StackPanel Compose()
    {
        var rows = Build();
        _cards = rows.SelectMany(x => x is Grid { ColumnDefinitions.Count: > 1 } grid ? grid.Children.ToArray() : [x]).ToList();
        return Parts.Stack(Parts.ColumnGap, rows.ToArray<UIElement>());
    }

    private void Show(UIElement element)
    {
        if (_host.Children.Count == 1 && _host.Children[0] == element) return;
        _host.Children.Clear();
        _host.Children.Add(element);
    }

    private void Fade(float opacity)
    {
        if (_content is null) return;
        var visual = ElementCompositionPreview.GetElementVisual(_content);
        if (!Motion.FadesEnabled) { visual.Opacity = opacity; return; }
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, opacity);
        fade.Duration = TimeSpan.FromMilliseconds(Motion.AnimationsEnabled ? MotionTokens.Fast : MotionTokens.ReducedFade);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Same layout as the content, without figures. The pulse ends when the content takes its place.</summary>
    private void ShowPlaceholders()
    {
        Footnote(null);
        static Border Card(double height) => new()
        {
            Style = Parts.Style("FaCard"), Height = height, Padding = new Thickness(20),
            Child = Parts.Stack(12, Bar(.42, 11), Bar(.66, 24), Bar(.5, 11))
        };
        static Border Bar(double share, double height) => new()
        {
            Height = height, Width = 300 * share, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(6), Background = Parts.Brush("FaRaisedBrush")
        };
        var placeholders = Parts.Stack(Parts.ColumnGap,
            Parts.Columns(Parts.ColumnGap, (1, Card(112)), (1, Card(112)), (1, Card(112)), (1, Card(112))),
            Parts.Columns(Parts.ColumnGap, (845, Card(328)), (482, Card(328))));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(placeholders, "Carregando análises");
        Show(placeholders);
        if (!Motion.AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(placeholders);
        var pulse = visual.Compositor.CreateScalarKeyFrameAnimation();
        pulse.InsertKeyFrame(0, 1);
        pulse.InsertKeyFrame(.5f, .5f);
        pulse.InsertKeyFrame(1, 1);
        pulse.Duration = TimeSpan.FromMilliseconds(1300);
        pulse.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation("Opacity", pulse);
        placeholders.Unloaded += (_, _) => visual.StopAnimation("Opacity");
    }

    protected static Border Message(string eyebrow, string title, string text, string? action = null, Action? run = null)
    {
        var stack = Parts.Stack(10, Parts.Text(eyebrow, "FaEyebrowText", 12), Parts.Text(title, "FaSectionText", 24), Parts.Text(text, size: 15));
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.MaxWidth = 620;
        stack.HorizontalAlignment = HorizontalAlignment.Left;
        if (action is not null && run is not null)
        {
            var button = new Button { Content = action, Style = Parts.Style("FaRaisedButton"), Margin = new Thickness(0, 8, 0, 0) };
            button.Click += (_, _) => run();
            stack.Children.Add(button);
        }
        return new Border { Style = Parts.Style("FaCard"), MinHeight = 260, Padding = new Thickness(32), Child = stack };
    }

    /// <summary>Legend, an optional row and the chart. The elements are reused, so the chart keeps its state.</summary>
    protected static Grid ChartWithLegend(ChartSurface chart, IEnumerable<ChartSeries> series, string? more = null, FrameworkElement? between = null)
    {
        var layout = chart.Parent as Grid ?? new Grid
        {
            RowSpacing = 10,
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition() }
        };
        var legend = Parts.Legend(series);
        if (more is not null) legend.Children.Add(Parts.Text(more, "FaLabelText"));
        if (layout.Children.Count > 0)
        {
            layout.Children[0] = legend;
            return layout;
        }
        layout.Children.Add(legend);
        if (between is not null)
        {
            Grid.SetRow(between, 1);
            layout.Children.Add(between);
        }
        else
        {
            chart.Margin = new Thickness(0, -10, 0, 0);
        }
        Grid.SetRow(chart, 2);
        layout.Children.Add(chart);
        return layout;
    }

    /// <summary>Body of a card that has nothing to show yet.</summary>
    protected static FrameworkElement Nothing(string text)
    {
        var block = Parts.Text(text, size: 14);
        block.VerticalAlignment = VerticalAlignment.Center;
        block.HorizontalAlignment = HorizontalAlignment.Center;
        block.TextAlignment = TextAlignment.Center;
        block.MaxWidth = 380;
        return new Border { Background = Parts.Brush("FaBgBrush"), CornerRadius = new CornerRadius(16), Padding = new Thickness(20), MinHeight = 110, Child = block };
    }
}
