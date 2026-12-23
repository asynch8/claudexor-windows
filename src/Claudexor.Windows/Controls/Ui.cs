using System.Windows;
using System.Windows.Controls;

namespace Claudexor.Windows;

internal static class Ui
{
    public static TextBlock Label(string text, double size = 13, bool bold = false)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 0, 8) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Foreground"); return label;
    }
    public static TextBlock Caption(string text)
    {
        var label = Label(text, 11); label.SetResourceReference(TextBlock.ForegroundProperty, "Secondary"); return label;
    }
    public static Border Card(UIElement content)
    {
        var border = new Border { Child = content, Padding = new Thickness(14), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 12) };
        border.SetResourceReference(Border.BackgroundProperty, "Raised"); border.SetResourceReference(Border.BorderBrushProperty, "Stroke"); return border;
    }
    public static Border Rule() { var rule = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 14) }; rule.SetResourceReference(Border.BackgroundProperty, "Hairline"); return rule; }
    public static Grid Row(string label, FrameworkElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 9) };
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var title = Label(label, 12); title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(title); Grid.SetColumn(control, 1); grid.Children.Add(control); return grid;
    }
    public static ComboBox Choice(IEnumerable<string> values, string selected, Action<string>? changed = null)
    {
        var combo = new ComboBox { ItemsSource = values, SelectedItem = selected, MaxWidth = 220 };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string value) changed?.Invoke(value); };
        return combo;
    }
}
