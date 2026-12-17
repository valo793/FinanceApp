using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FinanceApp.Desktop.Studio.Model;

/// <summary>What reading a layout file found: what it holds, and what was left out or repaired.</summary>
public sealed record LayoutRead(StudioDocument? Document, IReadOnlyList<string> Notes, string? Error = null)
{
    public bool Ok => Document is not null;
}

/// <summary>
/// The versioned JSON of the dashboard studio. Files hold arrangement and look only: widget kinds, places,
/// properties and local filters, never figures, account names or credentials. Reading is forgiving: unknown fields
/// are ignored (a newer app may add some), unknown widget kinds are left out with a note, places are clamped to the
/// grid and overlaps pushed apart, so a file from another version still opens.
/// </summary>
public static class LayoutJson
{
    public const string Format = "financeapp.dashboard-studio";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(StudioDocument document) => Node(document).ToJsonString(Indented);

    /// <summary>One layout to share: the same format with a single layout, without the person's choices.</summary>
    public static string Export(string dashboard, DashboardLayout layout) =>
        Node(new StudioDocument(dashboard) { ActiveLayoutId = layout.Id, Layouts = [layout] }).ToJsonString(Indented);

    private static JsonObject Node(StudioDocument document) => new()
    {
        ["format"] = Format,
        ["version"] = StudioDocument.CurrentVersion,
        ["dashboard"] = document.Dashboard,
        ["activeLayoutId"] = document.ActiveLayoutId,
        ["favoriteLayoutId"] = document.FavoriteLayoutId,
        ["layouts"] = new JsonArray([.. document.Layouts.Select(Layout)]),
    };

    private static JsonObject Layout(DashboardLayout layout) => new()
    {
        ["id"] = layout.Id,
        ["name"] = layout.Name,
        ["theme"] = layout.Theme,
        ["gap"] = layout.Gap,
        ["snap"] = layout.Snap,
        ["style"] = Bag(layout.Style),
        ["widgets"] = new JsonArray([.. layout.Widgets.Select(w => (JsonNode)new JsonObject
        {
            ["id"] = w.Id, ["kind"] = w.Kind, ["x"] = w.X, ["y"] = w.Y, ["w"] = w.W, ["h"] = w.H,
            ["autoHeight"] = w.AutoHeight, ["hidden"] = w.Hidden, ["source"] = w.Source,
            ["style"] = Bag(w.Style), ["data"] = Bag(w.Data),
        })]),
    };

    private static JsonObject Bag(IEnumerable<KeyValuePair<string, string>> bag) => new([.. bag.Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Value))]);

    /// <param name="dashboard">The tab the file must belong to; null accepts any.</param>
    public static LayoutRead Read(string json, string? dashboard)
    {
        JsonObject root;
        try { root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException(); }
        catch (Exception) { return new(null, [], "O arquivo não é um layout do Dashboard Studio (JSON inválido)."); }

        if (Text(root, "format") != Format) return new(null, [], "O arquivo não é um layout do Dashboard Studio.");
        var version = Int(root, "version") ?? 0;
        if (version < 1) return new(null, [], "Versão do layout desconhecida.");
        var notes = new List<string>();
        if (version > StudioDocument.CurrentVersion) notes.Add($"Feito numa versão mais nova do FinanceApp (formato {version}); o que esta versão não conhece foi ignorado.");
        var owner = Text(root, "dashboard") ?? "";
        if (dashboard is not null && owner != dashboard)
            return new(null, [], $"Este layout é de outra aba ({Screens.Name(owner)}). Abra essa aba para importá-lo.");

        var layouts = ImmutableList.CreateBuilder<DashboardLayout>();
        foreach (var node in root["layouts"] as JsonArray ?? [])
        {
            if (node is not JsonObject item || Text(item, "id") is not { Length: > 0 } id || id == DashboardLayout.FactoryId) continue;
            var widgets = new List<WidgetPlacement>();
            var ids = new HashSet<string>();
            foreach (var w in item["widgets"] as JsonArray ?? [])
            {
                if (w is not JsonObject o || Text(o, "id") is not { Length: > 0 } wid || !ids.Add(wid)) continue;
                var kind = WidgetCatalog.Find(Text(o, "kind") ?? "");
                if (kind is null) { notes.Add($"Widget desconhecido deixado de fora: {Text(o, "kind")}."); continue; }
                var cell = LayoutEngine.Clamp(new Cell(Int(o, "x") ?? 0, Int(o, "y") ?? 0, Int(o, "w") ?? kind.DefaultW, Int(o, "h") ?? kind.DefaultH), kind.MinW, kind.MinH);
                widgets.Add(new WidgetPlacement(wid, kind.Id, cell.X, cell.Y, cell.W, cell.H)
                {
                    AutoHeight = Bool(o, "autoHeight"), Hidden = Bool(o, "hidden"), Source = Text(o, "source"),
                    Style = ReadBag(o["style"]), Data = ReadBag(o["data"]),
                });
            }
            var overlapping = widgets.Count > 0 && widgets.Any(a => widgets.Any(b => a != b && a.Cell.Overlaps(b.Cell)));
            var name = Text(item, "name") is { Length: > 0 } n ? n.Trim()[..Math.Min(60, n.Trim().Length)] : "Layout importado";
            layouts.Add(new DashboardLayout(id, name)
            {
                Theme = StyleCatalog.DashboardThemes.ContainsKey(Text(item, "theme") ?? "") ? Text(item, "theme")! : Themes.Default,
                Gap = Math.Clamp(Int(item, "gap") ?? StudioGrid.DefaultGap, 0, 40),
                Snap = Int(item, "snap") is { } snap && snap is 1 or 2 or 4 or 8 ? snap : 2,
                Style = ReadBag(item["style"]),
                Widgets = overlapping ? LayoutEngine.Resolve(widgets, []) : [.. widgets],
            });
            if (overlapping) notes.Add($"“{name}”: widgets sobrepostos foram afastados.");
        }
        var list = layouts.ToImmutable();
        var active = Text(root, "activeLayoutId") is { } a && list.Any(x => x.Id == a) ? a : DashboardLayout.FactoryId;
        var favorite = Text(root, "favoriteLayoutId") is { } f && (f == DashboardLayout.FactoryId || list.Any(x => x.Id == f)) ? f : null;
        return new(new StudioDocument(owner) { ActiveLayoutId = active, FavoriteLayoutId = favorite, Layouts = list }, notes);
    }

    private static ImmutableSortedDictionary<string, string> ReadBag(JsonNode? node) =>
        node is JsonObject bag
            ? Model.Bag.Of(bag.Where(x => x.Value is JsonValue v && v.TryGetValue<string>(out _) && x.Key.Length <= 64)
                .Select(x => new KeyValuePair<string, string>(x.Key, ((string)x.Value!)[..Math.Min(2000, ((string)x.Value!).Length)])))
            : Model.Bag.Empty;

    private static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? Int(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : o[key] is JsonValue d && d.TryGetValue<double>(out var x) ? (int)Math.Round(x) : null;

    private static bool Bool(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}
