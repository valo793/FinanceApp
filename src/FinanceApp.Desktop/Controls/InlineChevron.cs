using System;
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

        // Layout is left exactly as the native template builds it (glyph in its own 38 px column);
        // only a render transform slides the glyph back to just after the selected text.
        void Place()
        {
            var text = FindAny<TextBlock>(presenter);
            if (text is null || glyph.ActualWidth <= 0) return;
            var textEnd = text.TransformToVisual(combo).TransformPoint(new Windows.Foundation.Point(text.ActualWidth, 0)).X;
            var glyphLeft = glyph.TransformToVisual(combo).TransformPoint(new Windows.Foundation.Point(0, 0)).X
                            - (glyph.RenderTransform is TranslateTransform old ? old.X : 0);
            glyph.RenderTransform = new TranslateTransform { X = Math.Min(0, textEnd + 10 - glyphLeft) };
        }

        presenter.SizeChanged += (_, _) => Place();
        combo.SizeChanged += (_, _) => Place();
        combo.SelectionChanged += (_, _) => combo.DispatcherQueue.TryEnqueue(Place);
        combo.DispatcherQueue.TryEnqueue(Place);
    }

    private static T? FindAny<T>(DependencyObject root) where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T fe) return fe;
            var nested = FindAny<T>(child);
            if (nested is not null) return nested;
        }
        return null;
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
