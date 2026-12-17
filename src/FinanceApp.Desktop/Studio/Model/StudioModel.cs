using System.Collections.Immutable;

namespace FinanceApp.Desktop.Studio.Model;

/// <summary>
/// The dashboard grid. Positions are stored in grid units, never in pixels, so a layout looks the same at every
/// window size and DPI: 48 columns that share the width of the canvas, and rows of 8 DIP.
/// A cell includes the gap after it: a widget of width 12 is 12 column pitches wide minus one gap.
/// </summary>
public static class StudioGrid
{
    public const int Columns = 48;
    public const double RowUnit = 8;
    public const int DefaultGap = 16;
}

/// <summary>A rectangle in grid units.</summary>
public readonly record struct Cell(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;

    public bool Overlaps(Cell other) => X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    public bool OverlapsColumns(Cell other) => X < other.Right && other.X < Right;
}

/// <summary>Style and data settings: property key → invariant text. Absent keys inherit.</summary>
public static class Bag
{
    public static readonly ImmutableSortedDictionary<string, string> Empty = ImmutableSortedDictionary<string, string>.Empty.WithComparers(StringComparer.Ordinal);

    public static ImmutableSortedDictionary<string, string> Of(IEnumerable<KeyValuePair<string, string>>? pairs) =>
        pairs is null ? Empty : Empty.SetItems(pairs.Where(x => x.Key.Length > 0 && x.Value is not null));

    public static ImmutableSortedDictionary<string, string> Set(this ImmutableSortedDictionary<string, string> bag, string key, string? value) =>
        value is null ? bag.Remove(key) : bag.SetItem(key, value);

    /// <summary>Later bags win.</summary>
    public static ImmutableSortedDictionary<string, string> Merge(params IEnumerable<KeyValuePair<string, string>>?[] layers)
    {
        var result = Empty;
        foreach (var layer in layers)
            if (layer is not null) result = result.SetItems(layer);
        return result;
    }
}

/// <summary>One widget on a dashboard. The id is stable for the life of the instance; the kind says what it shows.</summary>
/// <param name="Source">Null for a card of the screen itself; otherwise the screen whose card this instance reproduces with its own filters.</param>
public sealed record WidgetPlacement(string Id, string Kind, int X, int Y, int W, int H)
{
    /// <summary>Height follows the content until the person sets one. Widgets that start a row together share its height.</summary>
    public bool AutoHeight { get; init; }

    /// <summary>Kept in the layout but not shown; its data is untouched.</summary>
    public bool Hidden { get; init; }

    public string? Source { get; init; }

    public ImmutableSortedDictionary<string, string> Style { get; init; } = Bag.Empty;

    /// <summary>Local filters and presentation choices of the data. Empty: follows the filters of the screen.</summary>
    public ImmutableSortedDictionary<string, string> Data { get; init; } = Bag.Empty;

    public Cell Cell => new(X, Y, W, H);

    public WidgetPlacement At(Cell cell) => this with { X = cell.X, Y = cell.Y, W = cell.W, H = cell.H };

    public bool Equivalent(WidgetPlacement other) =>
        this with { Style = Bag.Empty, Data = Bag.Empty } == other with { Style = Bag.Empty, Data = Bag.Empty }
        && Style.SequenceEqual(other.Style) && Data.SequenceEqual(other.Data);
}

/// <summary>A named arrangement of one dashboard tab.</summary>
public sealed record DashboardLayout(string Id, string Name)
{
    public const string FactoryId = "factory";

    public bool IsFactory => Id == FactoryId;

    public int Gap { get; init; } = StudioGrid.DefaultGap;

    /// <summary>Grid units per step when moving or resizing: 1 is free placement on the grid.</summary>
    public int Snap { get; init; } = 2;

    public string Theme { get; init; } = Themes.Default;

    /// <summary>Overrides that apply to every widget of the layout (dashboard theme level).</summary>
    public ImmutableSortedDictionary<string, string> Style { get; init; } = Bag.Empty;

    public ImmutableList<WidgetPlacement> Widgets { get; init; } = [];

    public WidgetPlacement? Find(string id) => Widgets.FirstOrDefault(x => x.Id == id);

    public DashboardLayout Replace(WidgetPlacement widget) =>
        this with { Widgets = Widgets.Select(x => x.Id == widget.Id ? widget : x).ToImmutableList() };

    public DashboardLayout Replace(IEnumerable<WidgetPlacement> widgets)
    {
        var map = widgets.ToDictionary(x => x.Id);
        return this with { Widgets = Widgets.Select(x => map.GetValueOrDefault(x.Id, x)).ToImmutableList() };
    }

    public bool Equivalent(DashboardLayout other) =>
        Id == other.Id && Name == other.Name && Gap == other.Gap && Snap == other.Snap && Theme == other.Theme
        && Style.SequenceEqual(other.Style) && Widgets.Count == other.Widgets.Count && Widgets.Zip(other.Widgets).All(x => x.First.Equivalent(x.Second));
}

/// <summary>Everything saved for one dashboard tab of one person.</summary>
public sealed record StudioDocument(string Dashboard)
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public string ActiveLayoutId { get; init; } = DashboardLayout.FactoryId;

    public string? FavoriteLayoutId { get; init; }

    /// <summary>Custom layouts only: the factory layout is rebuilt from code and can't be changed.</summary>
    public ImmutableList<DashboardLayout> Layouts { get; init; } = [];
}

/// <summary>Theme ids. The FinanceApp identity is the default and sets nothing.</summary>
public static class Themes
{
    public const string Default = "financeapp";
}
