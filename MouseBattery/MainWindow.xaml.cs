using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;
using Island.UI;

namespace MouseBattery;

public partial class MainWindow : Window
{
    private readonly App app;
    private readonly Dictionary<Material, Button> themeButtons = [];
    private MouseCharge last = new(false, null, null);
    private string feedback = "";
    internal bool AllowClose { get; set; }

    internal MainWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        var settings = app.Settings;
        MouseIcon.Content = IslandGlyph.Icon(Glyph.Mouse, 21, Brush("#A9DFC8"));
        HideButton.Content = IslandGlyph.Icon(Glyph.Close, 16, Brush("#D9E4F0"));
        AutomationProperties.SetName(HideButton, "Свернуть в трей");
        HideButton.Click += (_, _) => Hide();
        Caption.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        RefreshButton.Click += (_, _) => { app.Refresh(); Report(last.IsFresh(DateTimeOffset.Now) ? "Показан последний отчёт ресивера" : "Ожидание входящего отчёта"); };
        SettingsButton.Click += (_, _) => Toggle(Options, Demo);
        DemoButton.Click += (_, _) => Toggle(Demo, Options);
        foreach (var (theme, name) in new[] { (Material.Black, "Black"), (Material.ClearGlass, "Clear Glass"), (Material.TintedGlass, "Tinted Glass") })
        {
            var button = ButtonFor(name, () => { settings.Theme = theme; DrawMaterial(); app.ChangePreferences(); });
            themeButtons.Add(theme, button);
            Themes.Children.Add(button);
        }
        TintInput.Text = settings.Tint;
        OpacityInput.Text = settings.Opacity.ToString(CultureInfo.CurrentCulture);
        StartupInput.IsChecked = settings.Autostart;
        IntervalInput.Text = settings.RefreshMinutes.ToString(CultureInfo.CurrentCulture);
        TintInput.TextChanged += (_, _) => { if (IslandSettings.IsTint(TintInput.Text)) { settings.Tint = TintInput.Text; UpdateMaterial(); } };
        OpacityInput.TextChanged += (_, _) => { if (Number(OpacityInput, 20, 100) is { } value) { settings.Opacity = value; UpdateMaterial(); } };
        IntervalInput.TextChanged += (_, _) => { if (Number(IntervalInput, 1, 60) is { } value) { settings.RefreshMinutes = value; app.ChangePreferences(); } };
        StartupInput.Click += (_, _) => { settings.Autostart = StartupInput.IsChecked == true; app.ChangePreferences(startupChanged: true); };
        AddThreshold.Click += (_, _) =>
        {
            if (Number(NewThreshold, 1, 100) is not { } value) { Report("Введите порог от 1 до 100%"); return; }
            settings.Thresholds[value] = true;
            NewThreshold.Clear();
            DrawThresholds();
            app.ChangePreferences();
        };
        DemoPercent.TextChanged += (_, _) => RenderCharge(last);
        TestAlert.Click += async (_, _) =>
        {
            if (Number(DemoPercent, 0, 100) is not { } value) { Report("Введите демонстрационный заряд от 0 до 100%"); return; }
            TestAlert.IsEnabled = false;
            var delivered = await app.Notify(new(Guid.NewGuid(), value, Math.Max(1, value), Demo: true));
            TestAlert.IsEnabled = true;
            Report(delivered ? "Island принял демонстрационное событие" : "Отправлено тестовое уведомление Windows");
        };
        DrawMaterial();
        DrawThresholds();
        RenderCharge(last);

        void UpdateMaterial() { DrawMaterial(); app.ChangePreferences(); }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (AllowClose) return;
        e.Cancel = true;
        Hide();
    }

    private void Toggle(FrameworkElement panel, FrameworkElement other)
    {
        panel.Visibility = panel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        other.Visibility = Visibility.Collapsed;
        Report("");
        RenderCharge(last);
    }

    internal void RenderCharge(MouseCharge value)
    {
        last = value;
        var now = DateTimeOffset.Now;
        var demo = Demo.Visibility == Visibility.Visible;
        var percent = demo ? Number(DemoPercent, 0, 100) : value.Percent;
        var main = percent.HasValue ? $"{percent}%" : "—";
        if (PercentText.Text != main)
        {
            PercentText.Text = main;
            var width = (percent ?? 0) * .61;
            var from = ChargeBar.Width;
            ChargeBar.BeginAnimation(WidthProperty, null);
            ChargeBar.Width = width;
            if (IsVisible && SystemParameters.ClientAreaAnimation)
                ChargeBar.BeginAnimation(WidthProperty, new DoubleAnimation(from, width, TimeSpan.FromMilliseconds(220))
                { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        var color = percent is <= 10 ? "#FA94A4" : percent is <= 20 ? "#FFD08D" : "#9AE6C6";
        PercentText.Foreground = Brush(!demo && !value.IsFresh(now) ? "#A4AEBE" : "#F5F7FB");
        ChargeBar.Background = Brush(!demo && !value.IsFresh(now) ? "#687489" : color);
        Connection.Text = demo ? "Демо · симуляция заряда" : value.ConnectionLabel(now);
        Updated.Text = demo ? "Симуляция видна в этом окне. Уведомление отправляется только кнопкой." :
            value.DataLabel(now) + (percent.HasValue ? " · шаг 10%" : "");
    }

    internal void Report(string text)
    {
        if (feedback == text) return;
        feedback = text;
        Feedback.Text = text;
        Feedback.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DrawThresholds()
    {
        ThresholdRows.Children.Clear();
        foreach (var (threshold, enabled) in app.Settings.Thresholds.OrderByDescending(pair => pair.Key))
        {
            var row = new DockPanel { Margin = new(0, 0, 0, 3) };
            var remove = ButtonFor($"{threshold}% · убрать", () =>
            {
                app.Settings.Thresholds.Remove(threshold);
                DrawThresholds();
                app.ChangePreferences();
            });
            remove.Padding = new(7, 3, 7, 3);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var check = new CheckBox { IsChecked = enabled, Content = $"Порог {threshold}%", VerticalAlignment = VerticalAlignment.Center };
            check.Click += (_, _) => { app.Settings.Thresholds[threshold] = check.IsChecked == true; app.ChangePreferences(); };
            row.Children.Add(check);
            ThresholdRows.Children.Add(row);
        }
    }

    private void DrawMaterial()
    {
        var settings = app.Settings;
        var tint = (Color)ColorConverter.ConvertFromString(settings.Tint);
        var alpha = (byte)(142 + settings.Opacity * 1.13);
        var top = settings.Theme switch
        {
            Material.ClearGlass => Color.FromArgb(alpha, 48, 59, 74),
            Material.TintedGlass => Color.FromArgb(alpha, (byte)(tint.R * .45 + 18), (byte)(tint.G * .45 + 18), (byte)(tint.B * .45 + 18)),
            _ => Color.FromRgb(16, 17, 21)
        };
        Surface.Background = new LinearGradientBrush(top,
            settings.Theme == Material.Black ? Color.FromRgb(9, 10, 13) : Color.FromArgb(alpha, 13, 19, 30), 115);
        Surface.BorderBrush = Brush(settings.Theme == Material.Black ? "#3CFFFFFF" : "#70CCDFFF");
        foreach (var (theme, button) in themeButtons)
            button.Background = Brush(settings.Theme == theme ? "#476892B3" : "#286E7F9D");
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private static Button ButtonFor(string text, Action action)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => action();
        return button;
    }

    private static int? Number(TextBox input, int min, int max) =>
        int.TryParse(input.Text, out var value) && value >= min && value <= max ? value : null;
}
