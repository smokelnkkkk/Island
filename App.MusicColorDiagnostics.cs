using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Island.Core;
using Island.UI;

namespace Island;

public partial class App
{
    private async Task ProbeMusicColors(string path, List<string> log)
    {
        realSuspended = true;
        ReconcileProviders();
        settings.MusicColors = new(MusicColorMode.Artwork);
        settings.DisplayMode = IslandDisplayMode.Capsule;
        var red = Cover(Color.FromRgb(224, 47, 54), Color.FromRgb(54, 112, 219));
        var green = Cover(Color.FromRgb(25, 192, 100), Color.FromRgb(192, 60, 206));
        var gray = Cover(Colors.DimGray, Colors.White);
        var standard = (Color)ColorConverter.ConvertFromString(Modules.All[Module.Music].Color);
        var track = new Activity(Module.Music, "color-smoke", "Island · тест палитры", "Обложка", "01:42 / 03:09",
            .54, Controls: ActivityControls.All, Artwork: red);
        ActivityCard? Card() => Descendants<ActivityCard>(island).FirstOrDefault(c => c.MusicColors is not null);
        bool Red() => Card()?.MusicColors is { } p && p.Equalizer.R > p.Equalizer.G + 45 && p.Controls.B > p.Controls.R + 10;
        bool Green() => Card()?.MusicColors is { } p && p.Equalizer.G > p.Equalizer.R + 45;

        await Show(track, Red, "red cover supplies a dominant color and a separate accent");
        Check(log, Card()?.MusicColors is { } redColors && redColors.Progress == redColors.Equalizer && redColors.Glow.A > 0,
            "derived accents reach the seek bar and soft glow");
        foreach (var theme in Enum.GetValues<IslandTheme>())
        {
            settings.Theme = theme;
            island.SetSettings(settings);
            Check(log, await WaitFor(() => island.IsVisible && !island.IsAnimating && Red()), $"{theme} preserves the artwork palette");
            island.UpdateLayout();
            island.SaveVisual(Path.Combine(Path.GetDirectoryName(path)!, $"music-colors-{theme}.png"));
        }

        island.SetExpanded(true);
        Check(log, await WaitFor(() => island.MusicPlaybackButton is { IsVisible: true, IsEnabled: true } && !island.IsAnimating),
            "expanded transport remains available");
        island.SaveVisual(Path.Combine(Path.GetDirectoryName(path)!, "music-colors-expanded.png"));
        manager.Publish(new(Module.Timer, "color-pair", "Таймер", "", "02:00"));
        Check(log, await WaitFor(() => manager.View.Secondary?.Module == Module.Music && Red() && !island.IsAnimating),
            "paired music keeps its palette");
        island.SaveVisual(Path.Combine(Path.GetDirectoryName(path)!, "music-colors-paired.png"));
        manager.Remove(Module.Timer, "color-pair");

        await Show(track with { Artwork = green }, Green, "green artwork changes the visible accents");
        island.SetExpanded(true);
        Check(log, await WaitFor(() => !island.IsAnimating && island.MusicPlaybackButton is { IsVisible: true }), "green seek accent is shown in expanded mode");
        island.SaveVisual(Path.Combine(Path.GetDirectoryName(path)!, "music-colors-green.png"));
        manager.Publish(track with { Artwork = red });
        manager.Publish(track with { Artwork = gray });
        await Show(track with { Artwork = green }, Green, "rapid replacements settle on the latest cover");
        await Show(track with { Artwork = gray }, () => Card()?.MusicColors?.Equalizer == standard, "monochrome artwork uses fallback");
        await Show(track with { Artwork = null }, () => Card()?.MusicColors?.Equalizer == standard, "missing artwork uses fallback");
        settings.MusicColors = new(MusicColorMode.Custom, "#42BCD9", Equalizer: false, Progress: false, Glow: false);
        island.SetSettings(settings);
        Check(log, await WaitFor(() => Card()?.MusicColors is { } colors && colors.Controls.B > colors.Controls.R &&
            colors.Progress == standard && colors.Equalizer == standard && colors.Glow.A == 0),
            "custom HEX respects all three switches");
        settings.MusicColors = new();
        island.SetSettings(settings);
        Check(log, await WaitFor(() => Card()?.MusicColors is { } colors && colors.Controls == Colors.White && colors.Glow.A == 0),
            "standard appearance restores neutral controls and no glow");

        var previewSettings = new IslandSettings { MusicColors = new(MusicColorMode.Custom, "#42BCD9"), Energy = EnergyMode.Normal };
        var settingsProbe = new SettingsWindow(previewSettings, () => { }, () => { }, () => { }, () => { }, _ => true,
            () => Task.CompletedTask, () => null, DiscoverPcAdapters, () => { }) { MusicPreviewSource = () => track };
        try
        {
            settingsProbe.Show();
            settingsProbe.UpdateLayout();
            var nav = Descendants<Button>(settingsProbe).First(b => Descendants<TextBlock>(b).Any(t => t.Text == "Активности"));
            nav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            settingsProbe.UpdateLayout();
            var hex = Descendants<TextBox>(settingsProbe).Single(x => x.Text == "#42BCD9");
            Check(log, Descendants<MusicColorWheel>(settingsProbe).Single().IsVisible, "custom mode exposes the color wheel and HEX input");
            hex.Text = "#61DF89";
            Check(log, await WaitFor(() => Descendants<ActivityCard>(settingsProbe).Any(card =>
                card.MusicColors is { } colors && colors.Controls.G > colors.Controls.B + 50)),
                "changing HEX updates the settings preview live");
            Descendants<Button>(settingsProbe).First(b => Equals(b.Content, "Сбросить")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(log, previewSettings.MusicColors == new MusicAppearance(), "reset restores the standard music appearance");
        }
        finally { settingsProbe.Close(); }

        async Task Show(Activity sample, Func<bool> expect, string label)
        {
            manager.Publish(sample);
            Check(log, await WaitFor(() => island.IsVisible && expect() && !island.IsAnimating), label);
        }

        static byte[] Cover(Color main, Color accent)
        {
            const int size = 32;
            var pixels = new byte[size * size * 4];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var c = x < 21 ? main : accent;
                var offset = (y * size + x) * 4;
                pixels[offset] = c.B;
                pixels[offset + 1] = c.G;
                pixels[offset + 2] = c.R;
                pixels[offset + 3] = 255;
            }
            var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
    }
}
