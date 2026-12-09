using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Figma selects show the chevron right after the selected text ("Dividendos ⌄"), not pinned to the
/// right edge. This behaviour keeps the native ComboBox (popup, keyboard, accessibility) and only moves
/// the template's DropDownGlyph next to the content.
/// </summary>
public static class InlineChevron
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(InlineChevron), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ComboBox combo && e.NewValue is true)
        {
            combo.Loaded += (_, _) => Attach(combo);
        }
    }

    private static void Attach(ComboBox combo)
    {
        var presenter = Find<ContentPresenter>(combo, "ContentPresenter");
        var glyph = Find<FrameworkElement>(combo, "DropDownGlyph");
        if (presenter is null || glyph is null) return;

        void Place()
        {
            Grid.SetColumn(glyph, 0);
            glyph.HorizontalAlignment = HorizontalAlignment.Left;
            glyph.Margin = new Thickness(presenter.Margin.Left + presenter.ActualWidth + 10, 2, 0, 0);
        }

        presenter.SizeChanged += (_, _) => Place();
        Place();
    }

    private static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T fe && fe.Name == name) return fe;
            var nested = Find<T>(child, name);
            if (nested is not null) return nested;
        }
        return null;
    }
}
