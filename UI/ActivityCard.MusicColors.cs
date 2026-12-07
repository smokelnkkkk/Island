using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.UI;

internal sealed partial class ActivityCard
{
    private static readonly Color StandardMusic = (Color)ColorConverter.ConvertFromString(Modules.All[Module.Music].Color);
    private SolidColorBrush musicFill = null!;
    private SolidColorBrush musicControlInk = null!;
    private SolidColorBrush? musicEqualizerInk;
    private ArtworkPalette? artworkColors;
    private MusicAppearance musicAppearance = new();
    private bool musicColorMotion;
    private GradientStop? musicGlowNear, musicGlowFar;
    internal (Color Equalizer, Color Progress, Color Controls, Color Glow)? MusicColors => musicEqualizerInk is { } ink
        ? (ink.Color, musicFill.Color, musicControlInk.Color, musicGlowNear!.Color) : null;

    internal void SetMusicAppearance(IslandSettings settings, bool conserve)
    {
        if (equalizer is null) return;
        var animate = settings.Animations && !conserve;
        if (musicAppearance == settings.MusicColors && musicColorMotion == animate) return;
        musicAppearance = settings.MusicColors;
        musicColorMotion = animate;
        ApplyMusicColors();
    }

    private void InitMusicColors()
    {
        musicFill = new(StandardMusic);
        musicControlInk = new(Colors.White);
        var wash = new RadialGradientBrush
        {
            Center = new Point(.16, .4), GradientOrigin = new Point(.13, .38), RadiusX = .86, RadiusY = 1.12
        };
        wash.GradientStops.Add(musicGlowNear = new(Colors.Transparent, 0));
        wash.GradientStops.Add(musicGlowFar = new(Colors.Transparent, .58));
        wash.GradientStops.Add(new(Colors.Transparent, 1));
        Children.Insert(0, new Border { Background = wash, IsHitTestVisible = false });
        foreach (var button in new[] { toggle!, previous!, next! })
        {
            SetControlInk(button);
            button.IsEnabledChanged += (_, _) => SetControlInk(button);
        }
        amount.Background = musicFill;
    }

    private void SetControlInk(Button button)
    {
        var ink = button.IsEnabled ? musicControlInk : Brushes.White;
        if (button.Content is PlaybackGlyph glyph) glyph.SetInk(ink);
        else if (button.Content is TextBlock icon) icon.Foreground = ink;
    }

    private void ApplyMusicColors()
    {
        if (musicEqualizerInk is null || musicGlowNear is null || musicGlowFar is null) return;
        var palette = musicAppearance.Mode switch
        {
            MusicColorMode.Artwork => artworkColors ?? new(StandardMusic, StandardMusic),
            MusicColorMode.Custom => CustomPalette(musicAppearance.Color),
            _ => new(StandardMusic, StandardMusic)
        };
        var enabled = musicAppearance.Mode != MusicColorMode.Standard;
        var strength = enabled && musicAppearance.Glow ? musicAppearance.Intensity : 0;
        SetColor(musicEqualizerInk, SolidColorBrush.ColorProperty, enabled && musicAppearance.Equalizer ? palette.Primary : StandardMusic);
        SetColor(musicFill, SolidColorBrush.ColorProperty, enabled && musicAppearance.Progress ? palette.Primary : StandardMusic);
        SetColor(musicControlInk, SolidColorBrush.ColorProperty, enabled ? palette.Secondary : Colors.White);
        SetColor(musicGlowNear, GradientStop.ColorProperty, WithAlpha(palette.Primary, 39 * strength));
        SetColor(musicGlowFar, GradientStop.ColorProperty, WithAlpha(palette.Secondary, 15 * strength));
        if (enabled && musicAppearance.Progress) progress.Foreground = musicFill;
        else progress.ClearValue(Control.ForegroundProperty);
    }

    private static ArtworkPalette CustomPalette(string input)
    {
        var color = ArtworkPalette.Readable((Color)ColorConverter.ConvertFromString(input));
        return new(color, color);
    }

    private static Color WithAlpha(Color color, double alpha)
    {
        color.A = (byte)Math.Round(alpha);
        return color;
    }

    private void SetColor(Animatable brush, DependencyProperty property, Color color)
    {
        if (Equals(brush.GetAnimationBaseValue(property), color) &&
            (musicColorMotion || Equals(brush.GetValue(property), color))) return;
        var from = (Color)brush.GetValue(property);
        brush.SetValue(property, color);
        brush.BeginAnimation(property, musicColorMotion && IsVisible && from != color
            ? new ColorAnimation(from, color, TimeSpan.FromMilliseconds(420))
            {
                FillBehavior = FillBehavior.Stop, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            } : null, HandoffBehavior.SnapshotAndReplace);
    }
}
