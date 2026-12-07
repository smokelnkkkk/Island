using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.UI;

internal sealed class EarbudModel : Grid
{
    private const double SceneWidth = 280;
    private const double SceneHeight = 124;
    private readonly Image left = Part(), right = Part(), shell = Part();
    private readonly Canvas stage = new() { Width = SceneWidth, Height = SceneHeight };
    private EarbudAppearance? current;

    public EarbudModel()
    {
        IsHitTestVisible = false;
        Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = stage });
        stage.Children.Add(shell);
        stage.Children.Add(left);
        stage.Children.Add(right);
    }

    private static Image Part() => new() { Width = SceneWidth, Height = SceneHeight, Stretch = Stretch.Fill, RenderTransformOrigin = new(.5, .62) };

    public void Show(EarbudAppearance appearance, bool animate = false)
    {
        if (current == appearance) return;
        var first = current is null;
        current = appearance;
        var finish = appearance.Finish;
        var buds = MakeBud(Parse(appearance.BudColor), finish);
        Replace(shell, MakeCase(Parse(appearance.CaseColor), appearance.Shape, finish), animate && !first);
        Replace(left, Transform(buds, new Matrix(.80, -.07, .07, .80, 12, 37)), animate && !first);
        Replace(right, Transform(buds, new Matrix(-.81, -.13, -.08, .81, 265, 29)), animate && !first);
    }

    public void Enter()
    {
        Animate(shell, 0, 7, .95, 75, 270);
        Animate(left, 9, 10, .94, 120, 285);
        Animate(right, -9, 11, .94, 145, 290);
    }

    private void Replace(Image image, Drawing drawing, bool animate)
    {
        var old = image.Source;
        var scene = new DrawingGroup { Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new(0, 0, SceneWidth, SceneHeight))), drawing } };
        var source = new DrawingImage(scene);
        source.Freeze();
        image.Source = source;
        if (!animate || old is null) return;
        var outgoing = new Image { Width = SceneWidth, Height = SceneHeight, Source = old };
        stage.Children.Insert(stage.Children.IndexOf(image), outgoing);
        var fade = Motion(1, 0, 0, 165);
        fade.Completed += (_, _) => stage.Children.Remove(outgoing);
        outgoing.BeginAnimation(OpacityProperty, fade);
        image.BeginAnimation(OpacityProperty, Motion(0, 1, 0, 165));
    }

    private static void Animate(Image part, double x, double y, double scale, int delay, int duration)
    {
        var shift = new TranslateTransform();
        var zoom = new ScaleTransform();
        part.RenderTransform = new TransformGroup { Children = { zoom, shift } };
        shift.BeginAnimation(TranslateTransform.XProperty, Motion(x, 0, delay, duration));
        shift.BeginAnimation(TranslateTransform.YProperty, Motion(y, 0, delay, duration));
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion(scale, 1, delay, duration));
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion(scale, 1, delay, duration));
        part.BeginAnimation(OpacityProperty, Motion(0, 1, delay, duration));
    }

    internal static DoubleAnimationUsingKeyFrames Motion(double from, double to, int delay, int duration) => new()
    {
        FillBehavior = FillBehavior.Stop,
        KeyFrames =
        {
            new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)),
            new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))),
            new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + duration)),
                new CubicEase { EasingMode = EasingMode.EaseOut })
        }
    };

    private static Drawing MakeBud(Color tone, EarbudFinish finish)
    {
        var art = new DrawingGroup();
        using var dc = art.Open();
        dc.DrawEllipse(Halo(Color.FromArgb(92, 0, 0, 0), new(.5, .5), .49, .47), null, new(34, 84), 29, 6);
        // The short stem narrows into a bevel around the metallic charging contact.
        var stem = Outline("M18,33 C13,37 11,43 14,49 C17,56 27,64 34,72 L44,82 C48,86 53,86 57,82 C61,78 60,73 57,69 L38,43 C33,35 25,30 18,33 Z");
        dc.DrawGeometry(Coat(tone, finish, new(.09, .33), new(.86, .46)), Edge(tone, .95), stem);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(65, 224, 236, 255)), 1.5),
            Outline("M17,47 C23,56 32,64 39,72 L47,80"));
        dc.DrawGeometry(Linear(new(.08, .05), new(.9, 1), (0, Color.FromRgb(78, 83, 91)), (.55, Color.FromRgb(179, 183, 184)), (1, Color.FromRgb(31, 34, 39))),
            new Pen(new SolidColorBrush(Color.FromRgb(14, 15, 17)), .8), Outline("M51,76 C53,74 56,75 57,78 C58,80 55,83 53,83 C50,83 49,79 51,76 Z"));
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(166, 241, 241, 237)), null, new(54.4, 77.8), 1.08, .73);
        dc.DrawGeometry(Coat(Shade(tone, .59), EarbudFinish.Matte, new(.4, 0), new(.58, 1)), Edge(tone, .8),
            Outline("M53,17 C58,15 64,13 69,15 C74,17 78,22 79,27 C80,32 78,35 74,38 C70,41 64,40 57,40 L52,34 Z"));
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(108, 0, 0, 0)), 1),
            Outline("M69,16 C75,20 78,29 75,35"));
        var body = Outline("M15,14 C22,8 32,7 43,9 C55,10 62,16 65,25 C68,36 61,44 52,49 C44,54 33,53 25,50 C14,46 9,40 7,31 C6,23 9,18 15,14 Z");
        dc.DrawGeometry(Coat(tone, finish, new(.28, .02), new(.7, 1)), Edge(tone, 1), body);
        dc.PushClip(body);
        dc.DrawRectangle(Halo(Color.FromArgb(finish == EarbudFinish.Matte ? (byte)84 : (byte)130, 175, 207, 248), new(.31, .10), .67, .48),
            null, new Rect(7, 9, 60, 46));
        dc.DrawRectangle(Halo(Color.FromArgb(125, 0, 0, 0), new(.63, .94), .76, .41),
            null, new Rect(7, 14, 58, 42));
        dc.Pop();
        dc.DrawGeometry(Linear(new(0, 0), new(.56, 1), (0, Tint(tone, .27)), (.52, Shade(tone, .56)), (1, Shade(tone, .39))),
            new Pen(new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), .7),
            Outline("M14,21 C19,15 27,14 36,17 C43,19 49,23 51,26 C45,27 40,27 34,25 C26,23 21,23 16,25 Z"));
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(72, 205, 224, 247)), .82),
            Outline("M13,20 C20,13 33,13 44,19"));
        dc.DrawEllipse(Brushes.Black, null, new(56, 39), 1.3, .85);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(106, 126, 142, 162)), .66),
            Outline("M26,49 C32,51 43,52 49,49"));
        return art;
    }

    private static Drawing MakeCase(Color tone, EarbudCase shape, EarbudFinish finish)
    {
        var (w, h, radiusX, radiusY, seamRatio) = shape switch
        {
            EarbudCase.HorizontalOval => (122d, 78d, 57d, 39d, .39),
            EarbudCase.VerticalOval => (80d, 108d, 40d, 52d, .36),
            EarbudCase.Rectangle => (118d, 82d, 26d, 23d, .36),
            EarbudCase.Square => (95d, 94d, 27d, 28d, .35),
            EarbudCase.Capsule => (126d, 68d, 34d, 34d, .43),
            _ => (106d, 104d, 53d, 52d, .355)
        };
        var x = (SceneWidth - w) / 2;
        var y = 62 - h / 2;
        var rounded = new RectangleGeometry(new(x, y, w, h), radiusX, radiusY);
        var bottom = y + h;
        var seam = y + h * seamRatio;
        var art = new DrawingGroup();
        using var dc = art.Open();
        dc.DrawEllipse(Halo(Color.FromArgb(142, 0, 0, 0), new(.5, .5), .50, .47), null, new(140, bottom - 1), w * .57, 11);
        dc.DrawGeometry(Coat(tone, finish, new(.20, .08), new(.67, .95)), Edge(tone, 1.25), rounded);
        dc.PushClip(rounded);
        var lid = Outline(FormattableString.Invariant($"M{x - 3},{y - 3} H{x + w + 3} V{seam - 1} Q140,{seam - 6} {x - 3},{seam + 6} Z"));
        dc.DrawGeometry(Coat(Tint(tone, .045), finish, new(.32, .02), new(.67, .93)), null, lid);
        dc.DrawRectangle(Halo(Color.FromArgb(finish == EarbudFinish.Matte ? (byte)113 : (byte)163, 144, 181, 231), new(.36, .16), .66, .51),
            null, new Rect(x, y, w, h));
        dc.DrawRectangle(Halo(Color.FromArgb(67, 191, 213, 238), new(.82, .63), .48, .37), null, new Rect(x, y, w, h));
        dc.DrawRectangle(Halo(Color.FromArgb(186, 0, 0, 0), new(.41, 1), .82, .50), null, new Rect(x, y, w, h));
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(70, 229, 236, 247)), 1.3),
            new Rect(x + 1.1, y + 1.1, w - 2.2, h - 2.2), radiusX - 1, radiusY - 1);
        var divide = Outline(FormattableString.Invariant($"M{x - 2},{seam + 6} Q140,{seam - 6} {x + w + 2},{seam - 1}"));
        dc.PushTransform(new TranslateTransform(0, 1.2));
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(42, 231, 240, 254)), 1.25), divide);
        dc.Pop();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(191, 8, 11, 15)), 1), divide);
        var led = new Point(140, seam + 11);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(82, 211, 225, 240)), null, new(led.X, led.Y + .47), 1.56, 1.46);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(10, 14, 17)), null, led, 1.25, 1.17);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(74, 98, 97)), null, new(led.X - .17, led.Y - .20), .48, .43);
        dc.Pop();
        return art;
    }

    private static Drawing Transform(Drawing drawing, Matrix placement) => new DrawingGroup { Transform = new MatrixTransform(placement), Children = { drawing } };
    private static Geometry Outline(string data) => Geometry.Parse(data);
    internal static Color Parse(string hex) => Color.FromRgb(byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber), byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber),
        byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber));
    private static Color Tint(Color color, double mix) => Blend(color, Color.FromRgb(238, 244, 254), mix);
    private static Color Shade(Color color, double light) => Blend(Colors.Black, color, light);
    internal static Color Blend(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
    private static Pen Edge(Color tone, double width) => new(new SolidColorBrush(Shade(tone, .45)), width);

    private static LinearGradientBrush Coat(Color tone, EarbudFinish finish, Point from, Point to) => finish switch
    {
        EarbudFinish.Gloss => Linear(from, to, (0, Tint(tone, .48)), (.19, Tint(tone, .16)), (.37, Shade(tone, .68)), (.65, tone), (1, Shade(tone, .44))),
        EarbudFinish.Metal => Linear(from, to, (0, Tint(tone, .42)), (.22, Shade(tone, .75)), (.37, Tint(tone, .48)), (.50, Tint(tone, .16)),
            (.72, Shade(tone, .62)), (.90, Tint(tone, .27)), (1, Shade(tone, .47))),
        _ => Linear(from, to, (0, Tint(tone, .15)), (.37, tone), (.73, Shade(tone, .84)), (1, Shade(tone, .49)))
    };

    private static LinearGradientBrush Linear(Point from, Point to, params (double Stop, Color Color)[] stops) =>
        new(new GradientStopCollection(stops.Select(s => new GradientStop(s.Color, s.Stop))), from, to);

    private static RadialGradientBrush Halo(Color tint, Point center, double x, double y) => new()
    {
        Center = center, GradientOrigin = center, RadiusX = x, RadiusY = y,
        GradientStops = { new(tint, 0), new(Color.FromArgb((byte)(tint.A * .45), tint.R, tint.G, tint.B), .55), new(Color.FromArgb(0, tint.R, tint.G, tint.B), 1) }
    };
}
