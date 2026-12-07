using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island.UI;

internal sealed record MusicCover(BitmapSource Image, ArtworkPalette? Palette);

internal sealed record ArtworkPalette(Color Primary, Color Secondary)
{
    public static ArtworkPalette? Extract(BitmapSource image)
    {
        const int size = 32;
        var thumbnail = new TransformedBitmap(image, new ScaleTransform((double)size / image.PixelWidth, (double)size / image.PixelHeight));
        var pixels = new FormatConvertedBitmap(thumbnail, PixelFormats.Bgra32, null, 0);
        var stride = pixels.PixelWidth * 4;
        var data = new byte[stride * pixels.PixelHeight];
        pixels.CopyPixels(data, stride, 0);

        // Hue bins favor recurring, saturated colors over isolated pixels or shadows.
        var bins = new (double Weight, double Red, double Green, double Blue)[24];
        for (var offset = 0; offset < data.Length; offset += 4)
        {
            if (data[offset + 3] < 128) continue;
            var r = data[offset + 2] / 255d;
            var g = data[offset + 1] / 255d;
            var b = data[offset] / 255d;
            var min = Math.Min(r, Math.Min(g, b));
            var max = Math.Max(r, Math.Max(g, b));
            var delta = max - min;
            if (max < .26 || min > .84 || delta < .14 || delta / max < .24) continue;
            var hue = max == r ? (g - b) / delta : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
            var index = (int)Math.Floor((hue + 6) % 6 * 4);
            var weight = delta * (.55 + .45 * max) * data[offset + 3] / 255d;
            ref var bin = ref bins[index];
            bin.Weight += weight;
            bin.Red += r * weight;
            bin.Green += g * weight;
            bin.Blue += b * weight;
        }

        var strongest = 0;
        for (var i = 1; i < bins.Length; i++)
            if (bins[i].Weight > bins[strongest].Weight) strongest = i;
        if (bins[strongest].Weight < 2) return null;
        var other = -1;
        for (var i = 0; i < bins.Length; i++)
        {
            var distance = Math.Abs(i - strongest);
            if (Math.Min(distance, bins.Length - distance) < 3 || bins[i].Weight < Math.Max(2, bins[strongest].Weight * .20)) continue;
            if (other < 0 || bins[i].Weight > bins[other].Weight) other = i;
        }
        var primary = Read(strongest);
        return new(primary, other < 0 ? primary : Read(other));

        Color Read(int index)
        {
            var bin = bins[index];
            return Readable(Color.FromRgb((byte)(255 * bin.Red / bin.Weight), (byte)(255 * bin.Green / bin.Weight),
                (byte)(255 * bin.Blue / bin.Weight)));
        }
    }

    // Keep small transport glyphs and the thin seek fill readable on the dark capsule materials.
    public static Color Readable(Color color)
    {
        color.A = 255;
        const double minimum = .52;
        if (Luminance(color) >= minimum) return color;
        var low = 0d;
        var high = 1d;
        for (var i = 0; i < 8; i++)
        {
            var next = (low + high) / 2;
            if (Luminance(MixWhite(color, next)) < minimum) low = next;
            else high = next;
        }
        return MixWhite(color, high);
    }

    private static Color MixWhite(Color color, double amount) => Color.FromRgb(
        (byte)Math.Round(color.R + (255 - color.R) * amount),
        (byte)Math.Round(color.G + (255 - color.G) * amount),
        (byte)Math.Round(color.B + (255 - color.B) * amount));

    private static double Luminance(Color color)
    {
        static double Linear(byte value) => value <= 10 ? value / (255d * 12.92) : Math.Pow((value / 255d + .055) / 1.055, 2.4);
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }
}
