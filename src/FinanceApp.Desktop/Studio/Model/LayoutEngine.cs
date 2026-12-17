using System.Collections.Immutable;

namespace FinanceApp.Desktop.Studio.Model;

public enum GuideAxis { Vertical, Horizontal }

/// <summary>An alignment line at a grid position, in half units (so centres line up too).</summary>
public readonly record struct Guide(GuideAxis Axis, int HalfUnits);

public enum AlignEdge { Left, CenterX, Right, Top, CenterY, Bottom }

public enum ResizeEdges { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

/// <summary>
/// Pure placement rules: snapping, minimum sizes, alignment guides, collisions. Widgets never overlap: whatever a
/// move or resize lands on is pushed down, and so on down the page. Nothing moves up on its own; Compact does that.
/// </summary>
public static class LayoutEngine
{
    public static int Snap(int value, int step) => step <= 1 ? value : (int)Math.Round(value / (double)step, MidpointRounding.AwayFromZero) * step;

    /// <summary>Keeps the cell on the grid and at least the minimum size.</summary>
    public static Cell Clamp(Cell cell, int minW, int minH)
    {
        var w = Math.Clamp(cell.W, Math.Min(minW, StudioGrid.Columns), StudioGrid.Columns);
        var h = Math.Max(cell.H, Math.Max(1, minH));
        var x = Math.Clamp(cell.X, 0, StudioGrid.Columns - w);
        return new Cell(x, Math.Max(0, cell.Y), w, h);
    }

    /// <summary>The cell moved by a delta in units, snapped and kept on the grid.</summary>
    public static Cell Move(Cell start, int dx, int dy, int snap) =>
        Clamp(start with { X = Snap(start.X + dx, snap), Y = Snap(start.Y + dy, snap) }, start.W, start.H);

    /// <summary>The cell with the given edges dragged by a delta in units, snapped, never under the minimum size.</summary>
    public static Cell Resize(Cell start, ResizeEdges edges, int dx, int dy, int snap, int minW, int minH)
    {
        int left = start.X, top = start.Y, right = start.Right, bottom = start.Bottom;
        if (edges.HasFlag(ResizeEdges.Left)) left = Math.Clamp(Snap(start.X + dx, snap), 0, right - minW);
        if (edges.HasFlag(ResizeEdges.Right)) right = Math.Clamp(Snap(start.Right + dx, snap), left + minW, StudioGrid.Columns);
        if (edges.HasFlag(ResizeEdges.Top)) top = Math.Clamp(Snap(start.Y + dy, snap), 0, bottom - minH);
        if (edges.HasFlag(ResizeEdges.Bottom)) bottom = Math.Max(Snap(start.Bottom + dy, snap), top + minH);
        return new Cell(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    /// <summary>
    /// Pulls the moving edges onto the nearest edge or centre of another widget within <paramref name="threshold"/>
    /// units, and lists every line the result shares with the others.
    /// </summary>
    public static (Cell Cell, IReadOnlyList<Guide> Guides) Guides(Cell cell, IEnumerable<Cell> others, int threshold, ResizeEdges resizing = ResizeEdges.None)
    {
        var list = others.ToList();
        // Doubled coordinates: centres of odd widths fall between units.
        int[] xs = [.. list.SelectMany(o => new[] { o.X * 2, o.X * 2 + o.W, o.Right * 2 })];
        int[] ys = [.. list.SelectMany(o => new[] { o.Y * 2, o.Y * 2 + o.H, o.Bottom * 2 })];
        var moving = resizing == ResizeEdges.None;

        int? Pull(int[] lines, params int[] edges)
        {
            int? best = null;
            foreach (var edge in edges)
                foreach (var line in lines)
                {
                    var d = line - edge;
                    if (d % 2 != 0 || Math.Abs(d) > threshold * 2) continue;
                    if (best is null || Math.Abs(d) < Math.Abs(best.Value)) best = d;
                }
            return best / 2;
        }

        if (moving)
        {
            if (Pull(xs, cell.X * 2, cell.Right * 2, cell.X * 2 + cell.W) is { } dx) cell = cell with { X = Math.Clamp(cell.X + dx, 0, StudioGrid.Columns - cell.W) };
            if (Pull(ys, cell.Y * 2, cell.Bottom * 2, cell.Y * 2 + cell.H) is { } dy) cell = cell with { Y = Math.Max(0, cell.Y + dy) };
        }
        else
        {
            if (resizing.HasFlag(ResizeEdges.Right) && Pull(xs, cell.Right * 2) is { } r && cell.W + r >= 1) cell = cell with { W = cell.W + r };
            if (resizing.HasFlag(ResizeEdges.Bottom) && Pull(ys, cell.Bottom * 2) is { } b && cell.H + b >= 1) cell = cell with { H = cell.H + b };
            if (resizing.HasFlag(ResizeEdges.Left) && Pull(xs, cell.X * 2) is { } l && cell.W - l >= 1) cell = cell with { X = cell.X + l, W = cell.W - l };
            if (resizing.HasFlag(ResizeEdges.Top) && Pull(ys, cell.Y * 2) is { } t && cell.H - t >= 1) cell = cell with { Y = cell.Y + t, H = cell.H - t };
        }

        var guides = new List<Guide>();
        foreach (var x in new[] { cell.X * 2, cell.X * 2 + cell.W, cell.Right * 2 }.Distinct())
            if (xs.Contains(x)) guides.Add(new Guide(GuideAxis.Vertical, x));
        foreach (var y in new[] { cell.Y * 2, cell.Y * 2 + cell.H, cell.Bottom * 2 }.Distinct())
            if (ys.Contains(y)) guides.Add(new Guide(GuideAxis.Horizontal, y));
        return (cell, guides);
    }

    /// <summary>
    /// Puts the given widgets where they are and pushes every widget they land on further down, top to bottom, so
    /// that nothing overlaps. Widgets that collide with nothing keep their place. Hidden widgets keep their cell too:
    /// the canvas folds it away while the dashboard is locked.
    /// </summary>
    public static ImmutableList<WidgetPlacement> Resolve(IReadOnlyList<WidgetPlacement> widgets, IReadOnlyCollection<string> pinned)
    {
        var placed = widgets.Where(x => pinned.Contains(x.Id)).Select(x => x.Cell).ToList();
        var moved = new Dictionary<string, WidgetPlacement>();
        foreach (var widget in widgets.Where(x => !pinned.Contains(x.Id)).OrderBy(x => x.Y).ThenBy(x => x.X))
        {
            var cell = widget.Cell;
            while (placed.Where(cell.Overlaps).Select(x => x.Bottom).DefaultIfEmpty(-1).Max() is var below and >= 0)
                cell = cell with { Y = below };
            placed.Add(cell);
            if (cell != widget.Cell) moved[widget.Id] = widget.At(cell);
        }
        return widgets.Select(x => moved.GetValueOrDefault(x.Id, x)).ToImmutableList();
    }

    /// <summary>Moves every widget up as far as it goes, keeping the order from the top.</summary>
    public static ImmutableList<WidgetPlacement> Compact(IReadOnlyList<WidgetPlacement> widgets)
    {
        var placed = new List<Cell>();
        var moved = new Dictionary<string, WidgetPlacement>();
        foreach (var widget in widgets.OrderBy(x => x.Y).ThenBy(x => x.X))
        {
            var top = placed.Where(widget.Cell.OverlapsColumns).Select(x => x.Bottom).DefaultIfEmpty(0).Max();
            var cell = widget.Cell with { Y = top };
            placed.Add(cell);
            if (cell != widget.Cell) moved[widget.Id] = widget.At(cell);
        }
        return widgets.Select(x => moved.GetValueOrDefault(x.Id, x)).ToImmutableList();
    }

    /// <summary>Lines up the chosen widgets on the edge or centre of the first one chosen.</summary>
    public static ImmutableList<WidgetPlacement> Align(IReadOnlyList<WidgetPlacement> widgets, IReadOnlyList<string> ids, AlignEdge edge)
    {
        var chosen = ids.Select(id => widgets.First(x => x.Id == id)).ToList();
        if (chosen.Count < 2) return widgets.ToImmutableList();
        var anchor = chosen[0].Cell;
        var aligned = chosen.Select(w =>
        {
            var c = w.Cell;
            return w.At(edge switch
            {
                AlignEdge.Left => c with { X = anchor.X },
                AlignEdge.Right => c with { X = Math.Max(0, anchor.Right - c.W) },
                AlignEdge.CenterX => c with { X = Math.Clamp(anchor.X + (anchor.W - c.W) / 2, 0, StudioGrid.Columns - c.W) },
                AlignEdge.Top => c with { Y = anchor.Y },
                AlignEdge.Bottom => c with { Y = Math.Max(0, anchor.Bottom - c.H) },
                _ => c with { Y = Math.Max(0, anchor.Y + (anchor.H - c.H) / 2) }
            });
        }).ToDictionary(x => x.Id);
        var next = widgets.Select(x => aligned.GetValueOrDefault(x.Id, x)).ToList();
        return Resolve(next, ids.ToHashSet());
    }

    /// <summary>Spreads three or more widgets so the spaces between them are equal, keeping the outer two in place.</summary>
    public static ImmutableList<WidgetPlacement> Distribute(IReadOnlyList<WidgetPlacement> widgets, IReadOnlyList<string> ids, GuideAxis axis)
    {
        var chosen = ids.Select(id => widgets.First(x => x.Id == id)).OrderBy(x => axis == GuideAxis.Vertical ? x.X : x.Y).ToList();
        if (chosen.Count < 3) return widgets.ToImmutableList();
        var horizontal = axis == GuideAxis.Vertical;
        int Start(WidgetPlacement w) => horizontal ? w.X : w.Y;
        int Size(WidgetPlacement w) => horizontal ? w.W : w.H;
        var span = Start(chosen[^1]) + Size(chosen[^1]) - Start(chosen[0]);
        var free = span - chosen.Sum(Size);
        var position = (double)Start(chosen[0]);
        var spaced = new Dictionary<string, WidgetPlacement>();
        for (var i = 0; i < chosen.Count; i++)
        {
            var at = (int)Math.Round(position);
            spaced[chosen[i].Id] = horizontal ? chosen[i] with { X = Math.Clamp(at, 0, StudioGrid.Columns - chosen[i].W) } : chosen[i] with { Y = Math.Max(0, at) };
            position += Size(chosen[i]) + Math.Max(0, free) / (double)(chosen.Count - 1);
        }
        return Resolve(widgets.Select(x => spaced.GetValueOrDefault(x.Id, x)).ToList(), ids.ToHashSet());
    }

    /// <summary>The first free place of the given size, from the top, left to right.</summary>
    public static Cell FreeCell(IReadOnlyList<WidgetPlacement> widgets, int w, int h)
    {
        var taken = widgets.Select(x => x.Cell).ToList();
        var bottom = taken.Select(x => x.Bottom).DefaultIfEmpty(0).Max();
        for (var y = 0; y <= bottom; y++)
            for (var x = 0; x + w <= StudioGrid.Columns; x++)
            {
                var cell = new Cell(x, y, w, h);
                if (!taken.Any(cell.Overlaps)) return cell;
            }
        return new Cell(0, bottom, w, h);
    }
}
