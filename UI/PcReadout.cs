using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.UI;

internal static class PcStyle
{
    public static (Glyph Icon, string Name, Brush Accent) For(PcResource resource) => resource switch
    {
        PcResource.Cpu => (Glyph.Cpu, "CPU", Cpu),
        PcResource.Ram => (Glyph.Ram, "RAM", Ram),
        _ => (Glyph.Gpu, "GPU", Gpu)
    };

    private static readonly Brush Cpu = Accent("#9BC5F4");
    private static readonly Brush Ram = Accent("#C5ACEB");
    private static readonly Brush Gpu = Accent("#9AD8BC");
    private static Brush Accent(string color) { var brush = Ui.Brush(color); brush.Freeze(); return brush; }
}

internal sealed class PcReadout : Grid
{
    private static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        "Value", typeof(double), typeof(PcReadout), new PropertyMetadata(-1d, (d, e) => ((PcReadout)d).Paint((double)e.NewValue)));
    private readonly PcNumber number;
    private readonly Border track;
    private readonly ScaleTransform fill = new(0, 1);
    private readonly string name;
    private double target = -1;

    public PcReadout(PcResource resource, bool compact, bool percentages = true, bool indicators = false)
    {
        var (glyph, label, accent) = PcStyle.For(resource);
        name = label;
        number = new PcNumber(compact ? 11 : 24, accent)
        {
            Width = compact ? 35 : 76, Height = compact ? 14 : 29,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        number.Visibility = percentages ? Visibility.Visible : Visibility.Collapsed;
        var line = compact ? Ui.Horizontal(IslandGlyph.Icon(glyph, 14, accent), number) : Ui.Horizontal(number);
        line.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        var inset = new Border { Background = accent, CornerRadius = new(1.5), RenderTransform = fill };
        track = new Border { Background = Ui.Brush("#34DAE6FF"), Height = 2.5, CornerRadius = new(1.5),
            Child = inset, Margin = new(2, 3, 2, 0), Visibility = indicators ? Visibility.Visible : Visibility.Collapsed };
        Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { line, track } });
        Unloaded += (_, _) => Stop();
        Paint(-1);
    }

    public void Set(double? value, bool animate)
    {
        var next = value ?? -1;
        var previous = (double)GetValue(ValueProperty);
        if (next == target && animate) return;
        target = next;
        BeginAnimation(ValueProperty, null);
        SetValue(ValueProperty, target);
        ToolTip = next < 0 ? $"{name} · нет данных" : $"{name} · {next:0.#}%";
        AutomationProperties.SetName(this, (string)ToolTip);
        if (!animate || next < 0 || previous < 0 || Math.Abs(previous - next) < .3) return;
        var transition = new DoubleAnimation(previous, target, TimeSpan.FromMilliseconds(115))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        transition.Completed += (_, _) => BeginAnimation(ValueProperty, null);
        BeginAnimation(ValueProperty, transition);
    }

    public void Stop() => BeginAnimation(ValueProperty, null);

    private void Paint(double value)
    {
        number.Set(value < 0 ? -1 : (int)Math.Round(value));
        fill.ScaleX = value < 0 ? 0 : value / 100;
    }
    private sealed class PcNumber(double fontSize, Brush color) : FrameworkElement
    {
        private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable, Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        private const string Glyphs = "0123456789%—";
        private readonly FormattedText?[] glyphs = new FormattedText?[Glyphs.Length];
        private double dpi, digitWidth;
        private int value = -1;

        public void Set(int next)
        {
            if (value == next) return;
            value = next;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (glyphs[0] is null || scale != dpi)
            {
                dpi = scale;
                for (var i = 0; i < Glyphs.Length; i++)
                    glyphs[i] = new(Glyphs[i].ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, fontSize, color, dpi);
                digitWidth = glyphs.Take(10).Max(glyph => glyph!.WidthIncludingTrailingWhitespace);
            }

            var suffix = glyphs[value < 0 ? 11 : 10]!;
            var x = ActualWidth - suffix.WidthIncludingTrailingWhitespace;
            var y = (ActualHeight - suffix.Height) / 2;
            dc.DrawText(suffix, new(x, y));
            if (value < 0) return;
            var remaining = value;
            do
            {
                var digit = glyphs[remaining % 10]!;
                x -= digitWidth;
                dc.DrawText(digit, new(x + (digitWidth - digit.WidthIncludingTrailingWhitespace) / 2, y));
                remaining /= 10;
            } while (remaining > 0);
        }
    }
}

internal sealed class PcCompactView : StackPanel
{
    private readonly Dictionary<PcResource, PcReadout> readouts = [];
    private (string Order, bool Percents, bool Indicators) layout;

    public PcCompactView()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    public static double WidthFor(PcCompact model, bool demo) =>
        Math.Max(49, 22 + model.Order.Length * (model.Percentages ? 55 : 30) + (demo ? 33 : 0));

    public void Update(PcCompact model, bool demo, bool animate)
    {
        var options = (model.Order, model.Percentages, model.Indicators);
        if (layout != options)
        {
            Stop();
            layout = options;
            Children.Clear();
            readouts.Clear();
            if (demo) Children.Add(Ui.Text("Демо", 10, Ui.Accent, true));
            foreach (var resource in model.Resources)
            {
                var readout = new PcReadout(resource, true, model.Percentages, model.Indicators) { Width = model.Percentages ? 55 : 30 };
                readouts.Add(resource, readout);
                Children.Add(readout);
            }
            if (readouts.Count == 0) Children.Add(IslandGlyph.Icon(Glyph.Pc, 19, Ui.Accent));
        }
        foreach (var (resource, readout) in readouts) readout.Set(model.Load(resource), animate);
    }

    public void Stop() { foreach (var readout in readouts.Values) readout.Stop(); }
}
