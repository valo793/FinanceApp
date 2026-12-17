using FinanceApp.Desktop.Studio.Model;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.Studio;

public class LayoutEngineTests
{
    private static WidgetPlacement W(string id, int x, int y, int w, int h) => new(id, "overview.kpi.worth", x, y, w, h);

    [Fact]
    public void Resolve_pushes_whatever_a_moved_widget_lands_on_down_the_page()
    {
        var widgets = new[] { W("a", 0, 0, 24, 10), W("b", 0, 10, 24, 10), W("c", 0, 20, 24, 10), W("d", 24, 0, 24, 10) };
        var moved = widgets.Select(x => x.Id == "a" ? x with { Y = 12 } : x).ToList();

        var result = LayoutEngine.Resolve(moved, ["a"]).ToDictionary(x => x.Id);

        result["a"].Cell.Should().Be(new Cell(0, 12, 24, 10));
        result["b"].Y.Should().Be(22, "b overlapped a and goes below it");
        result["c"].Y.Should().Be(32, "c overlapped b in its new place");
        result["d"].Y.Should().Be(0, "d collides with nothing");
        result.Values.SelectMany(x => result.Values.Where(o => o.Id != x.Id && o.Cell.Overlaps(x.Cell))).Should().BeEmpty();
    }

    [Fact]
    public void Resize_never_goes_under_the_minimum_size_or_off_the_grid()
    {
        var start = new Cell(10, 4, 12, 20);

        LayoutEngine.Resize(start, ResizeEdges.Right, -40, 0, 1, minW: 7, minH: 12).Should().Be(new Cell(10, 4, 7, 20));
        LayoutEngine.Resize(start, ResizeEdges.Right, 100, 0, 1, 7, 12).Right.Should().Be(StudioGrid.Columns);
        LayoutEngine.Resize(start, ResizeEdges.Left | ResizeEdges.Top, -20, -10, 1, 7, 12).Should().Be(new Cell(0, 0, 22, 24));
        LayoutEngine.Resize(start, ResizeEdges.Bottom, 0, -30, 1, 7, 12).H.Should().Be(12);
    }

    [Fact]
    public void Move_snaps_to_the_step_and_stays_on_the_grid()
    {
        var start = new Cell(4, 8, 12, 10);

        LayoutEngine.Move(start, 3, 3, 4).Should().Be(new Cell(8, 12, 12, 10));
        LayoutEngine.Move(start, 100, -100, 1).Should().Be(new Cell(36, 0, 12, 10));
    }

    [Fact]
    public void Guides_pull_a_near_edge_onto_another_widget_and_report_the_shared_lines()
    {
        var other = new Cell(10, 0, 20, 10);

        var (cell, guides) = LayoutEngine.Guides(new Cell(11, 14, 8, 6), [other], threshold: 2);

        cell.X.Should().Be(10);
        guides.Should().Contain(new Guide(GuideAxis.Vertical, 20));
    }

    [Fact]
    public void Align_lines_the_selection_up_on_the_first_one_chosen()
    {
        var widgets = new[] { W("a", 6, 0, 10, 10), W("b", 20, 20, 10, 10) };

        var result = LayoutEngine.Align(widgets, ["a", "b"], AlignEdge.Left).ToDictionary(x => x.Id);

        result["b"].X.Should().Be(6);
    }

    [Fact]
    public void Distribute_leaves_equal_spaces_between_three_widgets()
    {
        var widgets = new[] { W("a", 0, 0, 8, 6), W("b", 10, 0, 8, 6), W("c", 40, 0, 8, 6) };

        var result = LayoutEngine.Distribute(widgets, ["a", "b", "c"], GuideAxis.Vertical).ToDictionary(x => x.Id);

        result["b"].X.Should().Be(20);
        (result["b"].X - result["a"].Cell.Right).Should().Be(result["c"].X - result["b"].Cell.Right);
    }

    [Fact]
    public void Compact_closes_empty_rows_without_changing_the_order()
    {
        var widgets = new[] { W("a", 0, 5, 24, 10), W("b", 0, 30, 24, 10) };

        var result = LayoutEngine.Compact(widgets).ToDictionary(x => x.Id);

        result["a"].Y.Should().Be(0);
        result["b"].Y.Should().Be(10);
    }

    [Fact]
    public void FreeCell_finds_the_first_gap_that_fits()
    {
        var widgets = new[] { W("a", 0, 0, 24, 10) };

        LayoutEngine.FreeCell(widgets, 24, 10).Should().Be(new Cell(24, 0, 24, 10));
        LayoutEngine.FreeCell(widgets, 30, 10).Should().Be(new Cell(0, 10, 30, 10));
    }
}

public class EditHistoryTests
{
    [Fact]
    public void Undo_and_redo_walk_the_steps_and_a_new_change_clears_redo()
    {
        var history = new EditHistory<string>("a");
        history.Push("b", "1");
        history.Push("c", "2");

        history.Undo().Should().Be("b");
        history.Undo().Should().Be("a");
        history.CanUndo.Should().BeFalse();
        history.Redo().Should().Be("b");
        history.Push("d", "3");
        history.CanRedo.Should().BeFalse();
        history.Undo().Should().Be("b");
    }

    [Fact]
    public void A_gesture_with_the_same_merge_key_is_one_step()
    {
        var history = new EditHistory<string>("start");
        history.Push("x1", "Mover", "drag");
        history.Push("x2", "Mover", "drag");
        history.Push("x3", "Mover", "drag");

        history.Undo().Should().Be("start");
        history.Seal();
    }
}
