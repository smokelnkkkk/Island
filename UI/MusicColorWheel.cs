using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island.UI;

internal sealed class MusicColorWheel : FrameworkElement
{
    private const int Size = 116;
    private const double Radius = 55;
    private static readonly Lazy<BitmapSource> Palette = new(CreatePalette);
    private Color selected;
    public event Action<Color>? Changed;

    public MusicColorWheel()
    {
        Width = Height = Size;
        Cursor = Cursors.Hand;
        ToolTip = "Выбрать оттенок";
    }

    public void SetColor(Color value)
    {
        if (selected == value) return;
        selected = value;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawImage(Palette.Value, new Rect(0, 0, Size, Size));
        var max = Math.Max(selected.R, Math.Max(selected.G, selected.B));
        var delta = max - Math.Min(selected.R, Math.Min(selected.G, selected.B));
        var hue = delta == 0 ? 0 : max == selected.R ? (selected.G - selected.B) / (double)delta :
            max == selected.G ? (selected.B - selected.R) / (double)delta + 2 : (selected.R - selected.G) / (double)delta + 4;
        var angle = hue * Math.Tau / 6;
        var distance = max == 0 ? 0 : Radius * delta / max;
        var marker = new Point(Size / 2d + Math.Cos(angle) * distance, Size / 2d + Math.Sin(angle) * distance);
        dc.DrawEllipse(new SolidColorBrush(selected), new Pen(Brushes.Black, 3), marker, 4, 4);
        dc.DrawEllipse(null, new Pen(Brushes.White, 1.5), marker, 4, 4);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var position = e.GetPosition(this);
        if ((position - new Point(Size / 2d, Size / 2d)).Length > Radius + 3) return;
        CaptureMouse();
        Pick(position);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) Pick(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void Pick(Point point)
    {
        var color = At(point.X - Size / 2d, point.Y - Size / 2d);
        if (color == selected) return;
        SetColor(color);
        Changed?.Invoke(color);
    }

    private static BitmapSource CreatePalette()
    {
        var bytes = new byte[Size * Size * 4];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var dx = x + .5 - Size / 2d;
            var dy = y + .5 - Size / 2d;
            var alpha = Math.Clamp(Radius + .5 - Math.Sqrt(dx * dx + dy * dy), 0, 1);
            if (alpha <= 0) continue;
            var c = At(dx, dy);
            var offset = (y * Size + x) * 4;
            bytes[offset] = c.B;
            bytes[offset + 1] = c.G;
            bytes[offset + 2] = c.R;
            bytes[offset + 3] = (byte)(alpha * 255);
        }
        var bitmap = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, null, bytes, Size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color At(double x, double y)
    {
        var hue = (Math.Atan2(y, x) / Math.Tau * 6 + 6) % 6;
        var saturation = Math.Min(1, Math.Sqrt(x * x + y * y) / Radius);
        byte Channel(int phase)
        {
            var distance = (hue + phase) % 6;
            return (byte)Math.Round(255 * (1 - saturation * Math.Max(0, Math.Min(distance, Math.Min(4 - distance, 1)))));
        }
        return Color.FromRgb(Channel(5), Channel(3), Channel(1));
    }
}
