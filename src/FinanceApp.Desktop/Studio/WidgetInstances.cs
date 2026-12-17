using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Studio;

/// <summary>Widgets added from the library: a card of a screen with its own filters.</summary>
internal static class WidgetInstances
{
    public const string ScopeKey = "data.scope", Local = "local";

    public static FrameworkElement Create(WidgetPlacement widget, WidgetKind kind, StudioHost host)
    {
        var screen = widget.Source ?? kind.Source;
        AnalyticsView? view = screen switch
        {
            Screens.Overview => new OverviewView(),
            Screens.Projections => new ProjectionsView(),
            Screens.Performance => new PerformanceView(),
            Screens.Comparison => new ComparisonView(),
            Screens.Watchlist => new WatchlistView(),
            _ => null
        };
        return view is null ? AnalyticsView.Nothing(kind.Name) : new WidgetInstance(widget, kind, view, host);
    }

    /// <summary>The saved filters of a widget, without its scope.</summary>
    public static Dictionary<string, string> Filters(IReadOnlyDictionary<string, string> data) =>
        data.Where(x => x.Key != ScopeKey).ToDictionary(x => x.Key, x => x.Value);

    public static bool IsLocal(WidgetPlacement widget) => widget.Data.GetValueOrDefault(ScopeKey) == Local;
}

/// <summary>
/// A card of an analytics screen placed as a widget. It is a view of its own of that screen, showing only that card:
/// same requests, same calculations and same drawing as on the screen. With the screen's filters it follows them;
/// with its own, its filter bar shows above the card and the chosen filters are saved in the layout.
/// </summary>
internal sealed partial class WidgetInstance : Grid
{
    private readonly StudioHost _host;
    private bool _started, _local;

    public WidgetInstance(WidgetPlacement widget, WidgetKind kind, AnalyticsView view, StudioHost host)
    {
        Id = widget.Id;
        Kind = kind;
        View = view;
        _host = host;
        view.Embed(kind.Id);
        Children.Add(view);
        _local = WidgetInstances.IsLocal(widget);
        view.ShowsFilters = _local;
        view.LoadFilters(_local ? WidgetInstances.Filters(widget.Data) : host.OwnerFilters);
        view.Applied += () => host.InstanceApplied(this);
        Loaded += (_, _) =>
        {
            if (_started) return;
            _started = true;
            _ = view.LoadAsync();
        };
    }

    public string Id { get; }

    public WidgetKind Kind { get; }

    public AnalyticsView View { get; }

    public bool IsLocal => _local;

    /// <summary>Follows the layout: its scope and, with filters of its own, the filters saved (undo and redo land here).</summary>
    public void Sync(WidgetPlacement widget)
    {
        var local = WidgetInstances.IsLocal(widget);
        View.ShowsFilters = local;
        if (local) Apply(WidgetInstances.Filters(widget.Data));
        else if (_local) Apply(_host.OwnerFilters);
        _local = local;
    }

    /// <summary>The screen drew again: a widget on the screen's filters takes them; every widget redraws (hidden values).</summary>
    public void FollowOwner(IReadOnlyDictionary<string, string> state)
    {
        if (_local) View.Refresh();
        else Apply(state);
    }

    /// <summary>Puts filters on the card: a request only when a filter of the data changed, otherwise only a redraw.</summary>
    private void Apply(IReadOnlyDictionary<string, string> state)
    {
        var before = View.FilterState;
        View.LoadFilters(state);
        var after = View.FilterState;
        var changed = before.Keys.Union(after.Keys).Where(k => before.GetValueOrDefault(k) != after.GetValueOrDefault(k)).ToList();
        if (!_started) return;
        if (changed.Count > 0 && changed.Any(k => !View.PresentationKeys.Contains(k))) _ = View.LoadAsync();
        else View.Refresh();
    }
}
