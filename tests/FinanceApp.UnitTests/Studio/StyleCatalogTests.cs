using FinanceApp.Desktop.Studio.Model;
using Xunit;

namespace FinanceApp.UnitTests.Studio;

public class StyleCatalogTests
{
    private static WidgetPlacement Chart(params (string Key, string Value)[] style) =>
        new("overview.chart.worth", "overview.chart.worth", 0, 0, 31, 45) { Style = Bag.Of(style.Select(x => new KeyValuePair<string, string>(x.Key, x.Value))) };

    [Fact]
    public void Widget_values_win_over_presets_dashboard_and_theme()
    {
        var layout = new DashboardLayout("a", "A") { Theme = "grafite", Style = Bag.Of([new("card.radius", "10")]) };
        var widget = Chart(("preset.card", "plano"), ("card.radius", "30"));
        var style = StyleCatalog.Resolve(layout, widget);
        Assert.Equal("30", style["card.radius"]);          // own value
        Assert.Equal("none", style["card.shadow"]);        // preset
        Assert.Equal("#1B1C22", style["card.background"]); // theme
        Assert.Equal("8", StyleCatalog.Inherited(layout, widget)["card.radius"]); // the preset wins over the dashboard
    }

    [Fact]
    public void The_default_theme_sets_nothing()
    {
        var style = StyleCatalog.Resolve(new DashboardLayout("a", "A"), Chart());
        Assert.Empty(style);
        Assert.Null(StyleCatalog.SeriesColor(style, 0));
    }

    [Fact]
    public void Series_colour_comes_from_the_series_then_the_palette()
    {
        var style = Bag.Of([new("chart.palette", "oceano"), new("series.1.color", "#123456")]);
        Assert.Equal("#4FA3F7", StyleCatalog.SeriesColor(style, 0));
        Assert.Equal("#123456", StyleCatalog.SeriesColor(style, 1));
        Assert.Equal("#4FA3F7", StyleCatalog.SeriesColor(style, 6)); // wraps around
    }

    [Fact]
    public void Content_and_data_are_not_formatting()
    {
        Assert.False(StyleCatalog.IsFormatting(WidgetBodiesKeys.Content));
        Assert.False(StyleCatalog.IsFormatting("data.period"));
        Assert.True(StyleCatalog.IsFormatting("line.width"));
    }

    [Fact]
    public void Every_property_key_is_unique_per_widget_kind()
    {
        foreach (var kind in WidgetCatalog.All)
        {
            var keys = PropertySchema.For(kind).SelectMany(g => g.Properties).Select(p => p.Key).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
            if (!kind.IsChart) Assert.DoesNotContain(keys, k => k.StartsWith("line.") || k.StartsWith("bar."));
        }
    }
}
