using System.Collections.Immutable;
using FinanceApp.Desktop.Studio.Model;

namespace FinanceApp.Desktop.Studio;

/// <summary>Properties of the widgets: resolved from the theme down to the widget, and applied to its parts.</summary>
internal sealed partial class StudioHost
{
    private readonly Dictionary<string, ImmutableSortedDictionary<string, string>> _applied = [];
    private ImmutableSortedDictionary<string, string>? _clipboard;

    /// <summary>Puts every widget's resolved properties on its parts. With <paramref name="rendered"/> the screen has
    /// just drawn its cards again, so everything is applied even where the properties didn't change.</summary>
    public void ApplyStyles(bool rendered = true)
    {
        var layout = Working;
        foreach (var widget in layout.Widgets)
        {
            if (_canvas.Frame(widget.Id) is not WidgetFrame frame) continue;
            if (frame.Body is WidgetInstance instance) instance.Sync(widget);
            var style = StyleCatalog.Resolve(layout, widget);
            if (!rendered && _applied.TryGetValue(widget.Id, out var last) && last.SequenceEqual(style)) continue;
            _applied[widget.Id] = style;
            StyleApplier.Apply(frame, CardOf(widget, frame), style);
        }
    }

    /// <summary>Changes the chosen widgets' own properties as one step of the history; null removes a value so it is inherited again.</summary>
    public void SetStyle(IEnumerable<string> ids, Func<WidgetPlacement, ImmutableSortedDictionary<string, string>> style, string label, string? merge = null)
    {
        var changed = ids.Select(Working.Find).OfType<WidgetPlacement>().Select(w => w with { Style = style(w) }).Where(w => !w.Equivalent(Working.Find(w.Id)!)).ToList();
        if (changed.Count == 0) return;
        Commit(Working.Replace(changed), label, merge, animate: false);
    }

    public void SetProperty(string key, string? value, string label, string? merge = null) =>
        SetStyle(_selection, w => Bag.Set(w.Style, key, value), label, merge);

    /// <summary>A property of the whole dashboard, inherited by every widget that doesn't set its own.</summary>
    public void SetDashboardProperty(string key, string? value, string label, string? merge = null)
    {
        var next = Working with { Style = Bag.Set(Working.Style, key, value) };
        if (next.Style.SequenceEqual(Working.Style)) return;
        Commit(next, label, merge, animate: false);
    }

    public void SetTheme(string theme) { if (theme != Working.Theme) Commit(Working with { Theme = theme }, "Tema", animate: false); }

    /// <summary>Every own formatting value of the chosen widgets goes; they inherit from the dashboard again.</summary>
    public void ResetStyle() =>
        SetStyle(_selection, w => Bag.Of(w.Style.Where(x => !StyleCatalog.IsFormatting(x.Key))), "Redefinir formatação");

    /// <summary>A copy of each chosen widget beside it, with the same properties and its own identity.</summary>
    public void Duplicate()
    {
        var chosen = _selection.Select(Working.Find).OfType<WidgetPlacement>().ToList();
        if (chosen.Count == 0) return;
        var measured = _canvas.Measured();
        var widgets = measured.Widgets;
        var ids = new List<string>();
        foreach (var original in chosen)
        {
            var w = measured.Find(original.Id) ?? original;
            var id = NewId(w.Kind, widgets);
            var cell = LayoutEngine.FreeCell(widgets, w.W, w.H);
            var copy = w.At(cell) with { Id = id, Hidden = false, AutoHeight = false, Source = w.Source ?? (_builtIn.ContainsKey(w.Kind) ? Screen : null) };
            widgets = widgets.Add(copy);
            ids.Add(id);
        }
        Commit(measured with { Widgets = widgets }, chosen.Count == 1 ? "Duplicar" : $"Duplicar {chosen.Count} widgets");
        Select(ids, additive: false);
    }

    public static string NewId(string kind, IEnumerable<WidgetPlacement> widgets)
    {
        var taken = widgets.Select(x => x.Id).ToHashSet();
        for (var n = 2; ; n++)
            if (!taken.Contains($"{kind}#{n}")) return $"{kind}#{n}";
    }

    public bool HasCopiedStyle => _clipboard is not null;

    public void CopyStyle()
    {
        if (Selected is not { } widget) return;
        _clipboard = Bag.Of(widget.Style.Where(x => StyleCatalog.IsFormatting(x.Key)));
        Changed?.Invoke();
    }

    /// <summary>Pastes the copied formatting on the chosen widgets: what they set themselves is replaced, their content stays.</summary>
    public void PasteStyle()
    {
        if (_clipboard is not { } copied) return;
        SetStyle(_selection, w => Bag.Merge(Bag.Of(w.Style.Where(x => !StyleCatalog.IsFormatting(x.Key))), copied), "Colar formatação");
    }
}
