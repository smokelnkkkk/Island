using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Island.Platform;

namespace Island.UI;

internal abstract class ControlWindow : Window
{
    protected readonly StackPanel Navigation = new();
    protected readonly StackPanel Page = new();
    protected readonly TextBlock Status = Ui.Text("", 12, Ui.Muted);
    private readonly ScrollViewer scroll;
    private readonly Dictionary<string, Button> navigation = [];

    protected ControlWindow(string title)
    {
        Title = $"Island · {title}";
        Width = 844;
        Height = 680;
        MinWidth = 720;
        MinHeight = 465;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        FontSize = 14;
        Foreground = Ui.Ink;
        Background = Ui.Brush("#15161A");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new(6), GlassFrameThickness = new(0), UseAeroCaptionButtons = false });
        var root = new Grid { Background = Background };
        root.ColumnDefinitions.Add(new() { Width = new(209) });
        root.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = new(54) });
        root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = new(35) });
        Content = root;

        var toolbar = new Grid { Background = Ui.Brush("#1C1D22") };
        toolbar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var brand = Ui.Horizontal(new Border
        {
            Width = 31, Height = 18, CornerRadius = new(9), Background = Ui.Brush("#A9BAFF"), Margin = new(0, 0, 9, 0),
            Child = new Border { Width = 6, Height = 6, Background = Ui.Brush("#263872"), CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 5, 0) }
        }, Ui.Text("Island", 18, bold: true));
        brand.Margin = new(22, 0, 0, 0);
        brand.VerticalAlignment = VerticalAlignment.Center;
        toolbar.Children.Add(brand);
        var min = Ui.IconButton("\uE921", "Свернуть", () => WindowState = WindowState.Minimized);
        var close = Ui.IconButton("\uE8BB", "Закрыть", Close);
        foreach (var button in new[] { min, close })
        {
            button.Width = 38;
            button.Background = Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
            button.Margin = new(2, 0, 2, 0);
        }
        var windowButtons = Ui.Horizontal(min, close);
        windowButtons.Margin = new(0, 0, 8, 0);
        windowButtons.VerticalAlignment = VerticalAlignment.Center;
        Ui.At(toolbar, windowButtons, 0, 1);
        toolbar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Grid.SetColumnSpan(toolbar, 2);
        root.Children.Add(toolbar);

        Navigation.Margin = new(13, 16, 13, 0);
        Ui.At(root, new Border { Background = Ui.Brush("#1C1D22"), BorderBrush = Ui.Resource("Stroke"), BorderThickness = new(0, 0, 1, 0), Child = Navigation }, 1, 0);
        Page.Margin = new(26, 19, 24, 21);
        scroll = new ScrollViewer { Content = Page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Ui.At(root, scroll, 1, 1);
        Status.Margin = new(21, 0, 18, 0);
        Status.VerticalAlignment = VerticalAlignment.Center;
        var footer = new Border { Background = Ui.Brush("#1C1D22"), BorderBrush = Ui.Resource("Stroke"), BorderThickness = new(0, 1, 0, 0), Child = Status };
        Grid.SetColumnSpan(footer, 2);
        Ui.At(root, footer, 2, 0);
    }

    protected void AddNav(string id, string glyph, string title, Action click) => AddNav(id, Ui.Icon(glyph, 15, Ui.Accent), title, click);
    protected void AddNav(string id, Glyph glyph, string title, Action click) =>
        AddNav(id, IslandGlyph.Icon(glyph, 15, Ui.Accent), title, click);

    private void AddNav(string id, FrameworkElement icon, string title, Action click)
    {
        var button = Ui.Button(title, click);
        icon.Margin = new(0, 0, 9, 0);
        button.Content = Ui.Horizontal(icon, Ui.Text(title, 13, bold: true));
        button.Padding = new(9, 7, 9, 7);
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Margin = new(0, 0, 0, 7);
        Navigation.Children.Add(button);
        navigation.Add(id, button);
    }

    protected void SelectPage(string id, string title, string? description = null)
    {
        foreach (var (key, button) in navigation)
        {
            button.Background = key == id ? Ui.Brush("#30343C") : Brushes.Transparent;
            button.BorderBrush = key == id ? Ui.Brush("#58616C") : Brushes.Transparent;
        }
        Page.Children.Clear();
        scroll.ScrollToTop();
        Page.Children.Add(Ui.Text(title, 30, bold: true));
        if (description is not null)
        {
            var intro = Ui.Text(description, 13, Ui.Muted);
            intro.TextWrapping = TextWrapping.Wrap;
            intro.Margin = new(0, 6, 0, 13);
            Page.Children.Add(intro);
        }
    }

    protected StackPanel Group(string? name = null)
    {
        if (name is not null)
        {
            var heading = Ui.Text(name, 15, bold: true);
            heading.Margin = new(0, 17, 0, 7);
            Page.Children.Add(heading);
        }
        var panel = new StackPanel();
        Page.Children.Add(new Border { Background = Ui.Resource("Panel"), BorderBrush = Ui.Resource("Stroke"), BorderThickness = new(1), CornerRadius = new(13), Padding = new(12, 4, 12, 5), Child = panel, Margin = new(0, 5, 0, 6) });
        return panel;
    }

    protected static void Row(Panel panel, string title, FrameworkElement control, string? caption = null)
    {
        var grid = new Grid { Margin = new(0, 6, 0, 6), MinHeight = 29 };
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 12, 0) };
        text.Children.Add(Ui.Text(title, 14, bold: true));
        if (caption is not null)
        {
            var detail = Ui.Text(caption, 12, Ui.Muted);
            detail.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(detail);
        }
        AutomationProperties.SetName(control, title);
        grid.Children.Add(text);
        Ui.At(grid, control, 0, 1);
        panel.Children.Add(grid);
    }

    protected static CheckBox Switch(bool value, Action<bool> use, string? text = null)
    {
        var check = new CheckBox { IsChecked = value, Content = text, VerticalAlignment = VerticalAlignment.Center };
        check.Checked += (_, _) => use(true);
        check.Unchecked += (_, _) => use(false);
        return check;
    }

    protected static FrameworkElement Range(double minimum, double maximum, double value, string format, Action<double> use, double step = 0)
    {
        var label = Ui.Text(value.ToString(format), 12, Ui.Accent, true);
        label.Width = 55;
        label.TextAlignment = TextAlignment.Right;
        label.VerticalAlignment = VerticalAlignment.Center;
        var slider = new Slider { Width = 124, Minimum = minimum, Maximum = maximum, Value = value, SmallChange = step > 0 ? step : (maximum - minimum) / 100, LargeChange = (maximum - minimum) / 10 };
        if (step > 0) { slider.TickFrequency = step; slider.IsSnapToTickEnabled = true; }
        slider.ValueChanged += (_, e) => { label.Text = e.NewValue.ToString(format); use(e.NewValue); };
        return Ui.Horizontal(slider, label);
    }

    protected static ComboBox Choice<T>(IEnumerable<(T Value, string Label)> items, T current, Action<T> use, double width = 185)
    {
        var combo = new ComboBox { Width = width, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (value, label) in items)
        {
            var item = new ComboBoxItem { Content = label, Tag = value };
            combo.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(value, current)) combo.SelectedItem = item;
        }
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is ComboBoxItem { Tag: T value }) use(value); };
        return combo;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int dark = 1, corners = 2;
        var handle = new WindowInteropHelper(this).Handle;
        Native.DwmSetWindowAttribute(handle, 20, ref dark, 4);
        Native.DwmSetWindowAttribute(handle, 33, ref corners, 4);
    }
}
