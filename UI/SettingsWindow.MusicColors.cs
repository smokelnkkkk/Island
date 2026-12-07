using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Island.Core;

namespace Island.UI;

internal sealed partial class SettingsWindow
{
    internal Func<Activity?>? MusicPreviewSource { get; init; }

    private void BuildMusicColorOptions(StackPanel panel)
    {
        panel.Children.Clear();
        var appearance = settings.MusicColors;
        var heading = Ui.Text("Цветовое оформление", 14, bold: true);
        heading.Margin = new(0, 14, 0, 5);
        panel.Children.Add(heading);
        var sample = (MusicPreviewSource?.Invoke() ??
            new Activity(Module.Music, "color-preview", "Предпросмотр", "Музыка", "1:46 / 2:50")) with
        {
            Running = false, Progress = .62, Controls = ActivityControls.All
        };
        var preview = new ActivityCard(sample, (_, _, _) => { }) { Height = 117, IsHitTestVisible = false };
        preview.Reveal(117);
        var custom = new StackPanel();
        var extra = new StackPanel();
        var glow = new StackPanel();
        void Refresh()
        {
            var current = settings.MusicColors;
            custom.Visibility = current.Mode == MusicColorMode.Custom ? Visibility.Visible : Visibility.Collapsed;
            extra.Visibility = current.Mode == MusicColorMode.Standard ? Visibility.Collapsed : Visibility.Visible;
            glow.IsEnabled = current.Glow;
            preview.SetMusicAppearance(settings, settings.Energy != EnergyMode.Normal && (settings.Energy == EnergyMode.Economical || Island.Platform.SystemPower.OnBattery));
        }
        void Save(MusicAppearance value)
        {
            if (settings.MusicColors == value) return;
            settings.MusicColors = value;
            Refresh();
            changed();
        }
        Row(panel, "Режим цвета", Choice(new[]
        {
            (MusicColorMode.Standard, "Стандартное"),
            (MusicColorMode.Artwork, "Адаптивное по обложке"),
            (MusicColorMode.Custom, "Пользовательский цвет")
        }, appearance.Mode, mode => Save(settings.MusicColors with { Mode = mode }), 200));

        var wheel = new MusicColorWheel();
        AutomationProperties.SetName(wheel, "Цветовой круг");
        var hex = new TextBox { Text = appearance.Color, Width = 88, MaxLength = 7 };
        wheel.SetColor((Color)ColorConverter.ConvertFromString(appearance.Color));
        hex.TextChanged += (_, _) =>
        {
            var valid = IslandSettings.IsTint(hex.Text);
            hex.BorderBrush = Ui.Resource(valid ? "Stroke" : "Accent");
            if (!valid) return;
            wheel.SetColor((Color)ColorConverter.ConvertFromString(hex.Text));
            Save(settings.MusicColors with { Color = hex.Text });
        };
        wheel.Changed += color => hex.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        wheel.Margin = new(0, 0, 12, 0);
        Row(custom, "Цвет · HEX", Ui.Horizontal(wheel, hex));
        panel.Children.Add(custom);

        Row(extra, "Акцент эквалайзера", Switch(appearance.Equalizer, on => Save(settings.MusicColors with { Equalizer = on })));
        Row(extra, "Акцент прогресса", Switch(appearance.Progress, on => Save(settings.MusicColors with { Progress = on })));
        Row(extra, "Внутреннее свечение", Switch(appearance.Glow, on => Save(settings.MusicColors with { Glow = on })));
        Row(glow, "Интенсивность свечения", Range(0, 1, appearance.Intensity, "P0", level => Save(settings.MusicColors with { Intensity = level })));
        extra.Children.Add(glow);
        panel.Children.Add(extra);
        Row(panel, "Предпросмотр", Ui.Button("Сбросить", () =>
        {
            Save(new());
            BuildMusicColorOptions(panel);
        }));
        panel.Children.Add(new Border
        {
            Background = Ui.Brush("#13151C"), CornerRadius = new(18), ClipToBounds = true,
            Child = preview, Width = 295, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 2, 0, 8)
        });
        Refresh();
    }
}
