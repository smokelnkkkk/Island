using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Island.UI;

internal sealed class PlaybackGlyph : Grid
{
    private static readonly Geometry PlayShape = Shape("M 5,2.4 Q 4.2,2 4.2,3 L 4.2,13 Q 4.2,14 5.1,13.55 L 13.1,8.85 Q 14.5,8 13.1,7.15 Z");
    private static readonly Geometry PauseShape = Shape("M 4.2,2.8 H 6 Q 6.7,2.8 6.7,3.5 V 12.5 Q 6.7,13.2 6,13.2 H 4.2 Q 3.5,13.2 3.5,12.5 V 3.5 Q 3.5,2.8 4.2,2.8 Z M 10,2.8 H 11.8 Q 12.5,2.8 12.5,3.5 V 12.5 Q 12.5,13.2 11.8,13.2 H 10 Q 9.3,13.2 9.3,12.5 V 3.5 Q 9.3,2.8 10,2.8 Z");
    private readonly Path play = new() { Data = PlayShape, Fill = Brushes.White };
    private readonly Path pause = new() { Data = PauseShape, Fill = Brushes.White, Opacity = 0 };
    private bool isPause;

    public PlaybackGlyph()
    {
        Width = Height = 16;
        Children.Add(play);
        Children.Add(pause);
    }

    public void SetPlaying(bool playing, bool animate)
    {
        if (isPause == playing) return;
        isPause = playing;
        Fade(play, playing ? 0 : 1, animate && IsVisible);
        Fade(pause, playing ? 1 : 0, animate && IsVisible);
    }

    public void SetInk(Brush ink) => play.Fill = pause.Fill = ink;

    private static Geometry Shape(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    private static void Fade(Path path, double target, bool animate)
    {
        var current = path.Opacity;
        path.BeginAnimation(OpacityProperty, null);
        path.Opacity = target;
        if (animate) path.BeginAnimation(OpacityProperty, new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(125))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }
}
