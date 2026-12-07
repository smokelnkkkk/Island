using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Island.Core;

namespace Island.UI;

internal sealed partial class SettingsWindow
{
    private readonly Func<IReadOnlyList<EarbudDevice>> bluetoothDevices;
    private ContentControl? earbudTarget, earbudAppearance;
    private string? appearanceDevice;

    internal void ShowBluetoothSettings()
    {
        section = "bluetooth";
        SelectPage(section, "Bluetooth");
        var module = settings.For(Module.Bluetooth);
        var options = settings.Bluetooth;
        var device = Group();
        Row(device, "Включить Bluetooth", Switch(module.Enabled, v => { module.Enabled = v; changed(); }));
        Row(device, "Целевое устройство", earbudTarget = new ContentControl());

        var visuals = Group("Внешний вид наушников");
        visuals.Children.Add(earbudAppearance = new ContentControl());
        appearanceDevice = null;
        UpdateBluetoothDevices();

        var behavior = Group("Активности");
        Row(behavior, "Показывать в главном меню", Switch(!settings.HubDisabled.Contains(HubSection.Bluetooth), enabled =>
        {
            settings.HubDisabled.Remove(HubSection.Bluetooth);
            if (!enabled) settings.HubDisabled.Add(HubSection.Bluetooth);
            changed();
        }));
        Row(behavior, "Показывать подключение", Switch(options.NotifyConnect, v => { options.NotifyConnect = v; changed(); }));
        Row(behavior, "Показывать отключение", Switch(options.NotifyDisconnect, v => { options.NotifyDisconnect = v; changed(); }));
        Row(behavior, "Длительность, с", Range(1, 30, module.Seconds, "0", v => { module.Seconds = (int)v; changed(); }, 1));
        Row(behavior, "Приоритет", Range(0, 100, module.Priority, "0", v => { module.Priority = (int)v; changed(); }, 1));
        Row(behavior, "Звук событий", Switch(options.Sounds, v => { options.Sounds = v; changed(); }),
            "Использует общую громкость и переключатель звука событий Island.");

        var pin = Group("Компактная капсула");
        Row(pin, "Закрепить наушники", Switch(options.Pinned, v => { options.Pinned = v; changed(); }));
        foreach (var part in new[] { BatteryParts.Left, BatteryParts.Right, BatteryParts.Case, BatteryParts.Overall })
            Row(pin, EarbudCharge.Label(part), Switch(options.CompactParts.HasFlag(part), v =>
            {
                if (v) options.CompactParts |= part; else options.CompactParts &= ~part;
                changed();
            }));

        var warnings = Group("Предупреждения о заряде");
        Row(warnings, "20%", Switch(options.Warn20, v => { options.Warn20 = v; changed(); }));
        Row(warnings, "10%", Switch(options.Warn10, v => { options.Warn10 = v; changed(); }));
        Row(warnings, "5%", Switch(options.Warn5, v => { options.Warn5 = v; changed(); }));
    }

    public void UpdateBluetoothDevices()
    {
        if (section != "bluetooth" || earbudTarget is null || earbudAppearance is null) return;
        var options = settings.Bluetooth;
        var list = bluetoothDevices();
        var items = new List<(string, string)> { ("", "Автоматически") };
        items.AddRange(list.Select(d => (d.Id, d.Name)));
        if (options.Target.Length > 0 && !list.Any(d => d.Id == options.Target)) items.Add((options.Target, "Сохранённое устройство недоступно"));
        var selector = Choice(items, options.Target, id =>
        {
            options.Target = id;
            UpdateBluetoothDevices();
            changed();
        }, 215);
        AutomationProperties.SetName(selector, "Целевое устройство Bluetooth");
        earbudTarget.Content = selector;
        var selected = options.Target.Length > 0 ? options.Target : list.FirstOrDefault()?.Id ?? "";
        if (appearanceDevice == selected) return;
        appearanceDevice = selected;
        earbudAppearance.Content = new EarbudAppearanceEditor(options.For(selected), value =>
        {
            if (selected.Length > 0) options.Appearances[selected] = value;
            else options.Preview = value;
            changed();
        }, settings.Animations, selected.Length == 0 ? "Предпросмотр FreeBuds 7i" : null);
    }
}

internal sealed class EarbudAppearanceEditor : StackPanel
{
    internal static readonly (string Hex, string Name)[] Colors =
    [
        ("#23272D", "Чёрный"), ("#EFF0EC", "Белый"), ("#747C86", "Серый"), ("#B8BEC7", "Серебристый"),
        ("#3C67AA", "Синий"), ("#51946E", "Зелёный"), ("#8261B3", "Фиолетовый"), ("#C57598", "Розовый")
    ];
    internal static readonly (EarbudCase, string)[] Shapes =
    [
        (EarbudCase.Round, "Круглая"), (EarbudCase.HorizontalOval, "Горизонтальный овал"),
        (EarbudCase.VerticalOval, "Вертикальный овал"), (EarbudCase.Rectangle, "Скруглённый прямоугольник"),
        (EarbudCase.Square, "Скруглённый квадрат"), (EarbudCase.Capsule, "Капсула")
    ];
    internal static readonly (EarbudFinish, string)[] Finishes =
        [(EarbudFinish.Matte, "Матовый"), (EarbudFinish.Gloss, "Глянцевый"), (EarbudFinish.Metal, "Металлический")];

    private readonly EarbudModel model = new() { Height = 117 };
    private readonly ComboBox shape, finish;
    private readonly TextBox budHex, caseHex;
    private EarbudAppearance appearance;
    private readonly Action<EarbudAppearance> changed;
    private readonly bool animate;
    private bool updating;

    public EarbudAppearanceEditor(EarbudAppearance initial, Action<EarbudAppearance> changed, bool animate, string? previewLabel = null)
    {
        appearance = initial;
        this.changed = changed;
        this.animate = animate;
        var stage = new StackPanel { Children = { model } };
        if (previewLabel is not null)
        {
            var label = Ui.Text(previewLabel, 11, Ui.Muted);
            label.TextAlignment = TextAlignment.Center;
            stage.Children.Add(label);
        }
        Children.Add(new Border
        {
            CornerRadius = new(11), Margin = new(0, 6, 0, 5), Padding = new(0, 2, 0, 7),
            Background = new LinearGradientBrush(EarbudModel.Parse("#333B49"), EarbudModel.Parse("#222831"), 90),
            BorderBrush = Ui.Brush("#485263"), BorderThickness = new(1), Child = stage
        });
        budHex = ColorRow("Наушники", appearance.BudColor, color => Change(appearance with { BudColor = color }));
        caseHex = ColorRow("Кейс", appearance.CaseColor, color => Change(appearance with { CaseColor = color }));
        shape = Selector(Shapes, appearance.Shape, value => Change(appearance with { Shape = value }));
        finish = Selector(Finishes, appearance.Finish, value => Change(appearance with { Finish = value }));
        AddRow("Форма кейса", shape);
        AddRow("Поверхность", finish);
        var reset = Ui.Button("Сбросить внешний вид", Reset);
        reset.HorizontalAlignment = HorizontalAlignment.Right;
        reset.Margin = new(0, 3, 0, 6);
        Children.Add(reset);
        model.Show(appearance);
    }

    private void Change(EarbudAppearance value)
    {
        if (updating || appearance == value) return;
        appearance = value;
        model.Show(value, animate);
        changed(value);
    }

    private void Reset()
    {
        Change(new());
        updating = true;
        budHex.Text = appearance.BudColor;
        caseHex.Text = appearance.CaseColor;
        shape.SelectedValue = appearance.Shape;
        finish.SelectedValue = appearance.Finish;
        updating = false;
    }

    private void AddRow(string label, FrameworkElement field)
    {
        var row = new Grid { Margin = new(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.Children.Add(Ui.Text(label, 13, bold: true));
        Ui.At(row, field, 0, 1);
        AutomationProperties.SetName(field, label);
        Children.Add(row);
    }

    private TextBox ColorRow(string label, string initial, Action<string> change)
    {
        var hex = new TextBox { Text = initial, Width = 81, MaxLength = 7, CharacterCasing = CharacterCasing.Upper,
            VerticalContentAlignment = VerticalAlignment.Center, Margin = new(4, 0, 0, 0), Padding = new(6, 2, 6, 2),
            FontFamily = new("Consolas"), FontSize = 13 };
        AutomationProperties.SetName(hex, label + " · HEX");
        var swatches = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (color, name) in Colors)
        {
            var swatch = Ui.Button(name, () => hex.Text = color);
            swatch.Content = new Border { Width = 13, Height = 13, CornerRadius = new(5), Background = Ui.Brush(color),
                BorderBrush = Ui.Brush("#65D9E3F0"), BorderThickness = new(1) };
            swatch.ToolTip = name;
            AutomationProperties.SetName(swatch, label + " · " + name);
            swatch.Padding = new(4, 3, 4, 3);
            swatch.Margin = new(0, 0, 2, 0);
            swatches.Children.Add(swatch);
        }
        var palette = Ui.Button("Палитра", () => { });
        palette.Margin = new(2, 0, 0, 0);
        palette.Padding = new(7, 4, 7, 4);
        palette.Click += (_, _) => ShowPalette(palette, hex);
        hex.TextChanged += (_, _) =>
        {
            var valid = IslandSettings.IsTint(hex.Text);
            hex.BorderBrush = valid ? Ui.Resource("Stroke") : Ui.Brush("#E7A186");
            if (valid) change(hex.Text);
        };
        AddRow(label, Ui.Horizontal(swatches, palette, hex));
        return hex;
    }

    private static void ShowPalette(Button anchor, TextBox hex)
    {
        var color = EarbudModel.Parse(IslandSettings.IsTint(hex.Text) ? hex.Text : "#23272D");
        var panel = new StackPanel();
        var sample = new Border { Height = 25, CornerRadius = new(6), Background = new SolidColorBrush(color), Margin = new(0, 0, 0, 8) };
        panel.Children.Add(sample);
        var channels = new[] { color.R, color.G, color.B };
        foreach (var (label, index) in new[] { ("Красный", 0), ("Зелёный", 1), ("Синий", 2) })
        {
            var name = Ui.Text(label, 11, Ui.Muted);
            panel.Children.Add(name);
            var slider = new Slider { Width = 188, Minimum = 0, Maximum = 255, Value = channels[index] };
            AutomationProperties.SetName(slider, label);
            slider.ValueChanged += (_, e) =>
            {
                channels[index] = (byte)Math.Round(e.NewValue);
                hex.Text = $"#{channels[0]:X2}{channels[1]:X2}{channels[2]:X2}";
                sample.Background = Ui.Brush(hex.Text);
            };
            panel.Children.Add(slider);
        }
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
            Child = new Border { Child = panel, Background = Ui.Brush("#292E37"), BorderBrush = Ui.Brush("#596576"),
                BorderThickness = new(1), Padding = new(11), CornerRadius = new(9) } };
        panel.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) popup.IsOpen = false; };
        popup.IsOpen = true;
    }

    private static ComboBox Selector<T>(IEnumerable<(T Value, string Label)> items, T value, Action<T> change)
    {
        var combo = new ComboBox { Width = 220, SelectedValuePath = nameof(ComboBoxItem.Tag) };
        foreach (var (key, label) in items) combo.Items.Add(new ComboBoxItem { Content = label, Tag = key });
        combo.SelectedValue = value;
        combo.SelectionChanged += (_, _) => { if (combo.SelectedValue is T selection) change(selection); };
        return combo;
    }
}
