using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.UI;

internal sealed class PcGraph : FrameworkElement
{
    private static readonly Pen Guide = new(Ui.Brush("#20CBD8EF"), 1);
    private readonly TimeProvider time = TimeProvider.System;
    private readonly Pen pen;
    private readonly Brush color, shade;
    private readonly PcResource resource;
    private PcSample[] samples = [];
    private readonly List<(Point Point, PcSample Sample)> targets = [];
    private readonly TranslateTransform slide = new();
    private readonly DrawingGroup plot = new(), endpointDot = new();
    private bool dirty = true;
    private Point? pointer;
    private PcSample? hovered;
    private long endpoint;
    private int period;
    private Size built;

    public PcGraph(PcResource resource, Brush accent)
    {
        this.resource = resource;
        color = accent;
        pen = new(accent, 1.35) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        var rgb = ((SolidColorBrush)accent).Color;
        shade = new LinearGradientBrush(Color.FromArgb(76, rgb.R, rgb.G, rgb.B), Color.FromArgb(3, rgb.R, rgb.G, rgb.B), 90);
        shade.Freeze();
        plot.Transform = slide;
        endpointDot.Transform = slide;
        Height = 32;
        Unloaded += (_, _) => Stop();
    }

    public void Update(PcSample[] next, long end, int seconds, bool animate)
    {
        var shift = endpoint == 0 || seconds != period ? 0 : time.GetElapsedTime(endpoint, end).TotalSeconds;
        endpoint = end;
        period = seconds;
        samples = next;
        dirty = true;
        slide.BeginAnimation(TranslateTransform.XProperty, null);
        var distance = shift * ActualWidth / period;
        if (animate && distance >= 10 && shift < period / 3d && next.LastOrDefault()?.BreakBefore == false)
        {
            var motion = new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(130))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            };
            motion.Completed += (_, _) => slide.BeginAnimation(TranslateTransform.XProperty, null);
            slide.BeginAnimation(TranslateTransform.XProperty, motion);
        }
        endpointDot.BeginAnimation(DrawingGroup.OpacityProperty, null);
        if (animate && shift > 0 && next.LastOrDefault()?.Load(resource) is not null)
        {
            var fade = new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(110)) { FillBehavior = FillBehavior.Stop };
            fade.Completed += (_, _) => endpointDot.BeginAnimation(DrawingGroup.OpacityProperty, null);
            endpointDot.BeginAnimation(DrawingGroup.OpacityProperty, fade);
        }
        InvalidateVisual();
    }

    public void Stop()
    {
        slide.BeginAnimation(TranslateTransform.XProperty, null);
        endpointDot.BeginAnimation(DrawingGroup.OpacityProperty, null);
        pointer = null;
        hovered = null;
        ToolTip = null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        pointer = e.GetPosition(this);
        UpdateHover();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        pointer = null;
        hovered = null;
        ToolTip = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var width = RenderSize.Width;
        var height = RenderSize.Height;
        if (width < 3 || height < 3) return;
        if (dirty || built != RenderSize) Build();
        var bounds = new Rect(RenderSize);
        dc.DrawRectangle(Brushes.Transparent, null, bounds);
        dc.PushClip(new RectangleGeometry(bounds));
        dc.DrawLine(Guide, new(0, height / 2), new(width, height / 2));
        dc.DrawLine(Guide, new(0, height - 1), new(width, height - 1));
        dc.DrawDrawing(plot);
        dc.DrawDrawing(endpointDot);
        if (UpdateHover() is Point selected)
        {
            dc.DrawLine(pen, new(selected.X, 0), new(selected.X, height));
            dc.DrawEllipse(color, null, selected, 2.8, 2.8);
        }
        dc.Pop();
    }

    private Point? UpdateHover()
    {
        var offset = slide.X;
        var distance = 11d;
        (Point Point, PcSample Sample)? match = null;
        if (pointer is Point mouse)
            foreach (var candidate in targets)
            {
                var x = candidate.Point.X + offset;
                if (x < 0 || x > RenderSize.Width || Math.Abs(mouse.X - x) >= distance) continue;
                distance = Math.Abs(mouse.X - x);
                match = candidate;
            }
        if (hovered != match?.Sample)
        {
            hovered = match?.Sample;
            ToolTip = hovered is null ? null : $"{hovered.Load(resource):0.#}%  ·  {hovered.Time.ToLocalTime():HH:mm:ss.fff}";
        }
        return match is { } selected ? new Point(selected.Point.X + offset, selected.Point.Y) : null;
    }

    private void Build()
    {
        built = RenderSize;
        targets.Clear();
        dirty = false;
        var stroke = new StreamGeometry();
        var fill = new StreamGeometry();
        using (var line = stroke.Open())
        using (var area = fill.Open())
        {
            var points = new List<Point>();
            ulong? lastAdapter = null;
            foreach (var sample in samples)
            {
                if (sample.BreakBefore || sample.Load(resource) is null || resource == PcResource.Gpu && lastAdapter != sample.Adapter?.Luid)
                {
                    Segment(points, line, area, built.Height - 1);
                    points.Clear();
                }
                lastAdapter = sample.Adapter?.Luid;
                if (sample.Load(resource) is not double value) continue;
                var elapsed = time.GetElapsedTime(sample.Tick, endpoint).TotalSeconds;
                var point = new Point(2 + (1 - elapsed / Math.Max(1, period)) * (built.Width - 4),
                    2 + (1 - value / 100) * (built.Height - 4));
                if (points.Count > 0 && point.X <= points[^1].X) continue;
                points.Add(point);
                targets.Add((point, sample));
            }
            Segment(points, line, area, built.Height - 1);
        }
        stroke.Freeze();
        fill.Freeze();
        using var drawing = plot.Open();
        drawing.DrawGeometry(shade, null, fill);
        drawing.DrawGeometry(null, pen, stroke);
        using var dot = endpointDot.Open();
        if (targets.Count > 0) dot.DrawEllipse(color, null, targets[^1].Point, 2, 2);
    }

    private static void Segment(List<Point> points, StreamGeometryContext line, StreamGeometryContext area, double bottom)
    {
        if (points.Count == 0) return;
        if (points.Count == 1)
        {
            var point = points[0];
            line.BeginFigure(new(point.X - 1, point.Y), false, false);
            line.LineTo(new(point.X + 1, point.Y), true, false);
            return;
        }

        line.BeginFigure(points[0], false, false);
        area.BeginFigure(new(points[0].X, bottom), true, true);
        area.LineTo(points[0], true, false);
        for (var i = 1; i < points.Count; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            var dx = (b.X - a.X) / 3;
            var low = Math.Min(a.Y, b.Y);
            var high = Math.Max(a.Y, b.Y);
            // Monotone control points constrain each segment to its measured range.
            var left = new Point(a.X + dx, Math.Clamp(a.Y + dx * Slope(i - 1), low, high));
            var right = new Point(b.X - dx, Math.Clamp(b.Y - dx * Slope(i), low, high));
            line.BezierTo(left, right, b, true, false);
            area.BezierTo(left, right, b, true, false);
        }
        area.LineTo(new(points[^1].X, bottom), true, false);

        double Slope(int index)
        {
            if (index == 0 || index == points.Count - 1) return 0;
            var left = (points[index].Y - points[index - 1].Y) / (points[index].X - points[index - 1].X);
            var right = (points[index + 1].Y - points[index].Y) / (points[index + 1].X - points[index].X);
            return left * right <= 0 ? 0 : 2 * left * right / (left + right);
        }
    }
}
