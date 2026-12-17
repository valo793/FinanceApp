#if DEBUG
using FinanceApp.Desktop.Studio.Model;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// DEBUG probe: drives the editor through the same methods the pointer and the keyboard use, so captures can show
/// editing without synthetic input. probe:studio:&lt;command&gt;[:args].
/// </summary>
internal sealed partial class StudioHost
{
    public void RunProbe(string command)
    {
        var parts = command.Split(':');
        string Arg(int i) => parts.Length > i ? parts[i] : "";
        double Number(int i) => double.TryParse(Arg(i), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
        // '#' starts a comment in the probe file: colours come as bare hex.
        string? Rest(int i) => parts.Length > i ? string.Join(":", parts.Skip(i)) is var v && v.Length is 6 or 8 && v.All(Uri.IsHexDigit) ? "#" + v : string.Join(":", parts.Skip(i)) : null;
        string Id(string suffix) => Working.Widgets.Select(x => x.Id).FirstOrDefault(x => x == suffix || x.EndsWith("." + suffix) || x.EndsWith(suffix)) ?? suffix;
        switch (parts[0])
        {
            case "unlock": Unlock(); break;
            case "lock": _ = LockAsync(); break;
            case "save": _ = SaveAsync(); break;
            case "cancel": Cancel(); break;
            case "undo": Undo(); break;
            case "redo": Redo(); break;
            case "restore": RestoreFactory(); break;
            case "compact": Compact(); break;
            case "hide": ToggleHidden(); break;
            case "remove": Remove(); break;
            case "select": Select(parts.Skip(1).Where(x => x.Length > 0).Select(Id), additive: false); break;
            case "move": Simulate(Id(Arg(1)), ResizeEdges.None, Number(2), Number(3), 24); break;
            case "drag": Hold(Id(Arg(1)), ResizeEdges.None, Number(2), Number(3)); break;
            case "resize":
                var edges = ResizeEdges.None;
                foreach (var c in Arg(2).ToUpperInvariant())
                    edges |= c switch { 'L' => ResizeEdges.Left, 'R' => ResizeEdges.Right, 'T' => ResizeEdges.Top, 'B' => ResizeEdges.Bottom, _ => ResizeEdges.None };
                Simulate(Id(Arg(1)), edges, Number(3), Number(4), 24);
                break;
            case "release": End(); break;
            case "align": Align(Enum.Parse<AlignEdge>(Arg(1), ignoreCase: true)); break;
            case "distribute": Distribute(Arg(1) == "v" ? GuideAxis.Horizontal : GuideAxis.Vertical); break;
            case "snap": SetSnap((int)Number(1)); break;
            case "gap": SetGap((int)Number(1)); break;
            case "guides": Guides = Arg(1) != "off"; break;
            case "set": SetProperty(Arg(1), Rest(2), "Propriedade"); break;
            case "unset": SetProperty(Arg(1), null, "Propriedade"); break;
            case "dset": SetDashboardProperty(Arg(1), Rest(2), "Propriedade"); break;
            case "theme": SetTheme(Arg(1)); break;
            case "reset": ResetStyle(); break;
            case "copy": CopyStyle(); break;
            case "paste": PasteStyle(); break;
            case "duplicate": Duplicate(); break;
            case "role": _inspector.ProbeRole(Arg(1)); break;
            case "saveas": SaveAsNew(); break;
            case "layout": _ = SwitchAsync(Layouts.FirstOrDefault(x => x.Name == Rest(1) || x.Id == Rest(1))?.Id ?? DashboardLayout.FactoryId); break;
            case "rename": Rename(Rest(1) ?? "Layout"); break;
            case "delete": _ = DeleteAsync(); break;
            case "favorite": ToggleFavorite(); break;
            case "original": RestoreWidgets(); break;
            case "export": System.IO.File.WriteAllText(Rest(1)!, LayoutJson.Export(Screen, Working)); break;
            case "import": _ = ImportTextAsync(System.IO.File.ReadAllText(Rest(1)!)); break;
            case "menu": _layouts.Flyout.ShowAt(_layouts); break;
            case "tour":
                if (Arg(1).Length == 0) StudioTour.Start(this);
                else StudioTour.Step(Arg(1));
                break;
            case "library":
                if (Arg(1) == "close") _library.Flyout.Hide();
                else _library.Flyout.ShowAt(_library);
                break;
            case "add": if (WidgetCatalog.Find(Arg(1)) is { } kind) AddFromLibrary(kind); break;
            case "scope": SetScope(Arg(1) == "local"); break;
            case "ifilter":
                // ifilter:<key>:<value> on the selected widgets ('#' starts a comment in the probe file).
                foreach (var instance in Instances.Where(x => _selection.Contains(x.Id)).ToList())
                {
                    var state = new Dictionary<string, string>(instance.View.FilterState) { [Arg(1)] = Arg(2) };
                    instance.View.LoadFilters(state);
                    _ = instance.View.LoadAsync();
                }
                break;
            case "nudge": Nudge(Enum.Parse<Windows.System.VirtualKey>(Arg(1), ignoreCase: true), Arg(2) == "shift"); break;
        }
    }

    /// <summary>Presses and drags without releasing, so a capture shows the drag in progress.</summary>
    private void Hold(string id, ResizeEdges edges, double dx, double dy)
    {
        if (!IsEditing || !_canvas.Rects.TryGetValue(id, out var rect)) return;
        if (!_selection.Contains(id)) Select([id], additive: false);
        var start = new Windows.Foundation.Point(rect.X + rect.Width / 2, rect.Y + 20);
        Begin(id, edges, start);
        Drag(new Windows.Foundation.Point(start.X + dx / 2, start.Y + dy / 2));
        Drag(new Windows.Foundation.Point(start.X + dx, start.Y + dy));
    }
}
#endif
