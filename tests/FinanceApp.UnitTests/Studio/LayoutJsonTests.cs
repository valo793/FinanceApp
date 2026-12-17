using System.Collections.Immutable;
using FinanceApp.Desktop.Studio.Model;
using Xunit;

namespace FinanceApp.UnitTests.Studio;

public class LayoutJsonTests
{
    private static DashboardLayout Sample() => new("l1", "Meu layout")
    {
        Theme = "papel", Gap = 20, Snap = 4, Style = Bag.Of([new("chart.palette", "terra")]),
        Widgets =
        [
            new WidgetPlacement("overview.chart.worth", "overview.chart.worth", 0, 0, 31, 45) { AutoHeight = true, Style = Bag.Of([new("line.width", "4")]) },
            new WidgetPlacement("overview.chart.worth#2", "overview.chart.worth", 31, 0, 17, 40) { Source = "overview", Data = Bag.Of([new("data.period", "24"), new("data.class", "Renda fixa"), new("data.scope", "local")]) },
            new WidgetPlacement("text.note", "text.note", 0, 45, 48, 12) { Hidden = true, Style = Bag.Of([new("text.content", "Olá")]) },
        ]
    };

    [Fact]
    public void A_document_survives_a_round_trip()
    {
        var document = new StudioDocument("overview") { ActiveLayoutId = "l1", FavoriteLayoutId = "l1", Layouts = [Sample()] };
        var read = LayoutJson.Read(LayoutJson.Write(document), "overview");
        Assert.True(read.Ok);
        Assert.Empty(read.Notes);
        var layout = Assert.Single(read.Document!.Layouts);
        Assert.True(layout.Equivalent(Sample()));
        Assert.Equal("l1", read.Document.ActiveLayoutId);
        Assert.Equal("l1", read.Document.FavoriteLayoutId);
    }

    [Fact]
    public void A_widget_keeps_its_own_filters_in_an_exported_file()
    {
        var read = LayoutJson.Read(LayoutJson.Export("overview", Sample()), "overview");
        var widget = read.Document!.Layouts[0].Widgets.Single(x => x.Id == "overview.chart.worth#2");
        Assert.Equal("local", widget.Data["data.scope"]);
        Assert.Equal("24", widget.Data["data.period"]);
        Assert.Equal("Renda fixa", widget.Data["data.class"]);
        Assert.Empty(read.Document.Layouts[0].Widgets.Single(x => x.Id == "overview.chart.worth").Data);
    }

    [Fact]
    public void A_file_of_another_tab_is_refused()
    {
        var json = LayoutJson.Export("overview", Sample());
        var read = LayoutJson.Read(json, "performance");
        Assert.False(read.Ok);
        Assert.Contains("outra aba", read.Error);
    }

    [Fact]
    public void Garbage_and_other_formats_are_refused()
    {
        Assert.False(LayoutJson.Read("not json", null).Ok);
        Assert.False(LayoutJson.Read("{\"format\":\"something-else\",\"version\":1}", null).Ok);
    }

    [Fact]
    public void Unknown_kinds_are_left_out_and_overlaps_pushed_apart()
    {
        var json = """
        {"format":"financeapp.dashboard-studio","version":3,"dashboard":"overview","future":{"x":1},
         "layouts":[{"id":"a","name":"A","widgets":[
            {"id":"w1","kind":"overview.chart.worth","x":0,"y":0,"w":31,"h":45},
            {"id":"w2","kind":"overview.card.month","x":10,"y":5,"w":20,"h":36},
            {"id":"w3","kind":"future.widget","x":0,"y":0,"w":10,"h":10},
            {"id":"w4","kind":"overview.kpi.worth","x":60,"y":-4,"w":2,"h":2}]}]}
        """;
        var read = LayoutJson.Read(json, "overview");
        Assert.True(read.Ok);
        var widgets = read.Document!.Layouts[0].Widgets;
        Assert.Equal(["w1", "w2", "w4"], widgets.Select(x => x.Id).Order().ToArray());
        Assert.Contains(read.Notes, n => n.Contains("future.widget"));
        Assert.Contains(read.Notes, n => n.Contains("versão mais nova"));
        Assert.False(widgets.Any(a => widgets.Any(b => a != b && a.Cell.Overlaps(b.Cell))));
        var kpi = widgets.Single(x => x.Id == "w4");
        var kind = WidgetCatalog.Find("overview.kpi.worth")!;
        Assert.True(kpi.W >= kind.MinW && kpi.H >= kind.MinH && kpi.X + kpi.W <= StudioGrid.Columns && kpi.Y >= 0);
    }

    [Fact]
    public void The_factory_layout_is_never_read_from_a_file()
    {
        var json = LayoutJson.Export("overview", Sample() with { Id = DashboardLayout.FactoryId });
        var read = LayoutJson.Read(json, "overview");
        Assert.True(read.Ok);
        Assert.Empty(read.Document!.Layouts);
    }

    [Fact]
    public void Files_hold_no_figures()
    {
        var json = LayoutJson.Write(new StudioDocument("overview") { Layouts = [Sample()] });
        Assert.DoesNotContain("R$", json);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
    }
}
