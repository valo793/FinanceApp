using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Services;

/// <summary>Keeps page actions below the title when the content pane is narrow.</summary>
public static class AdaptiveHeader
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(AdaptiveHeader), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not Grid grid) return;
        grid.SizeChanged -= OnSizeChanged;
        if ((bool)args.NewValue) grid.SizeChanged += OnSizeChanged;
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        var grid = (Grid)sender;
        if (grid.Children.Count != 2 || grid.ColumnDefinitions.Count != 2) return;
        if (grid.RowDefinitions.Count == 0)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowSpacing = 12;
        }
        var compact = args.NewSize.Width < 860;
        if (grid.Children[0] is not FrameworkElement title ||
            grid.Children[1] is not FrameworkElement actions) return;
        Grid.SetColumnSpan(title, compact ? 2 : 1);
        Grid.SetRow(actions, compact ? 1 : 0);
        Grid.SetColumn(actions, compact ? 0 : 1);
        Grid.SetColumnSpan(actions, compact ? 2 : 1);
    }
}
