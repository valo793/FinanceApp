using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;

namespace FinanceApp.Desktop.Studio;

/// <summary>Widgets from the library and their filters: the screen's, or their own.</summary>
internal sealed partial class StudioHost
{
    private AnalyticsView? _owner;

    /// <summary>The screen the studio belongs to: widgets on the screen's filters follow it.</summary>
    public void Attach(AnalyticsView owner)
    {
        _owner = owner;
        owner.Applied += () =>
        {
            var state = OwnerFilters;
            foreach (var instance in Instances) instance.FollowOwner(state);
        };
    }

    public IReadOnlyDictionary<string, string> OwnerFilters => _owner?.FilterState ?? new Dictionary<string, string>();

    private IEnumerable<WidgetInstance> Instances => _canvas.Children.OfType<WidgetFrame>().Select(x => x.Body).OfType<WidgetInstance>();

    /// <summary>An instance drew its card: its look goes on again, and filters of its own chosen on the card are saved in the layout.</summary>
    public void InstanceApplied(WidgetInstance instance)
    {
        if (Working.Find(instance.Id) is not { } widget) return;
        if (instance.IsLocal)
        {
            var state = instance.View.FilterState;
            var saved = WidgetInstances.Filters(widget.Data);
            if (state.Count != saved.Count || state.Any(x => saved.GetValueOrDefault(x.Key) != x.Value))
            {
                var data = Bag.Of(state).Set(WidgetInstances.ScopeKey, WidgetInstances.Local);
                if (IsEditing) Commit(Working.Replace(widget with { Data = data }), "Filtro do widget", animate: false);
                else
                {
                    // Locked: the filter is the person's choice on the card; it is kept with the saved layout.
                    _saved = _saved.Replace(widget with { Data = data });
                    _history.Reset(_saved);
                    if (!_saved.IsFactory) Persist(Upsert(_saved));
                }
            }
        }
        ApplyStyle(instance.Id);
    }

    /// <summary>Filters of their own for the chosen widgets from the library, or the screen's again.</summary>
    public void SetScope(bool local)
    {
        var changed = _selection.Select(Working.Find).OfType<WidgetPlacement>()
            .Select(w => (Widget: w, Instance: Instances.FirstOrDefault(x => x.Id == w.Id)))
            .Where(x => x.Instance is not null)
            .Select(x => x.Widget with { Data = local ? Bag.Of(x.Instance!.View.FilterState).Set(WidgetInstances.ScopeKey, WidgetInstances.Local) : Bag.Empty })
            .ToList();
        if (changed.Count == 0) return;
        Commit(Working.Replace(changed), local ? "Filtros próprios" : "Filtros da tela", animate: false);
    }

    public bool IsInstance(string id) => Instances.Any(x => x.Id == id);

    /// <summary>Adds a widget of the library: a card of this screen that left the layout comes back as itself;
    /// any other card comes as a new instance; texts are new each time.</summary>
    public void AddFromLibrary(WidgetKind kind)
    {
        if (kind.Source == Screen && _builtIn.ContainsKey(kind.Id) && Working.Find(kind.Id) is null)
        {
            Add(new WidgetPlacement(kind.Id, kind.Id, 0, 0, kind.DefaultW, kind.DefaultH) { AutoHeight = true }, $"Restaurar {kind.Name}");
            return;
        }
        var id = Working.Find(kind.Id) is null && kind.Shape == WidgetShape.Text ? kind.Id : NewId(kind.Id, Working.Widgets);
        Add(new WidgetPlacement(id, kind.Id, 0, 0, kind.DefaultW, kind.DefaultH) { Source = kind.Source }, $"Adicionar {kind.Name}");
    }

    private void ApplyStyle(string id)
    {
        if (Working.Find(id) is not { } widget || _canvas.Frame(id) is not WidgetFrame frame) return;
        var style = StyleCatalog.Resolve(Working, widget);
        _applied[id] = style;
        StyleApplier.Apply(frame, CardOf(widget, frame), style);
    }

    private StudioWidget? CardOf(WidgetPlacement widget, WidgetFrame frame) =>
        _builtIn.TryGetValue(widget.Kind, out var own) && ReferenceEquals(own.Element, frame.Body) ? own
        : frame.Body is WidgetInstance instance ? instance.View.EmbeddedCard : null;
}
