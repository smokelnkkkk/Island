using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Island.UI;

internal static class Ui
{
    public static Brush Brush(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;
    public static Brush Ink => Resource("Ink");
    public static Brush Muted => Resource("Muted");
    public static Brush Accent => Resource("Accent");
    public static Brush Resource(string key) => (Brush)Application.Current.FindResource(key);

    public static TextBlock Text(string text, double size = 14, Brush? foreground = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = foreground ?? Ink,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis
    };

    public static TextBlock Icon(string glyph, double size, Brush? foreground = null)
    {
        var text = Text(glyph, size, foreground);
        text.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        text.TextTrimming = TextTrimming.None;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.HorizontalAlignment = HorizontalAlignment.Center;
        return text;
    }

    public static Button Button(string label, Action click, bool prominent = false)
    {
        var button = new Button { Content = label };
        if (prominent)
        {
            button.Background = Brush("#E4EDF3");
            button.Foreground = Brush("#18232B");
        }
        button.Click += (_, _) => click();
        return button;
    }

    public static Button IconButton(string glyph, string label, Action click)
    {
        var button = Button(label, click);
        button.Content = Icon(glyph, 15);
        button.ToolTip = label;
        button.Padding = new Thickness(7, 4, 7, 4);
        AutomationProperties.SetName(button, label);
        return button;
    }

    public static StackPanel Horizontal(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    public static void At(Grid parent, UIElement child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        parent.Children.Add(child);
    }
}
