using System.Windows;
using System.Windows.Media;

namespace Island.UI;

internal sealed class MusicIndicator : FrameworkElement
{
    private static readonly double[] Periods = [.79, 1.07, .89, 1.21];
    private TimeSpan? lastFrame;
    private double time, strength, remainder;
    private bool running, subscribed;
    private readonly DrawingVisual drawing = new();
    private readonly Brush ink;
    internal int Frames { get; private set; }
    internal bool IsFlat { get; private set; }
    internal double Strength => strength;
    internal bool IsRendering => subscribed;

    public MusicIndicator(Brush ink)
    {
        this.ink = ink;
        AddVisualChild(drawing);
        Draw();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? drawing : throw new ArgumentOutOfRangeException(nameof(index));

    public void SetMotion(bool enabled, bool playing)
    {
        running = enabled && playing;
        if (!enabled) { Stop(); return; }
        if (subscribed) return;
        if (!running && strength == 0) { if (!IsFlat) Draw(); return; }
        CompositionTarget.Rendering += Step;
        subscribed = true;
    }

    private void Step(object? sender, EventArgs e)
    {
        if (!IsVisible) { Stop(); return; }
        var now = ((RenderingEventArgs)e).RenderingTime;
        var dt = lastFrame is { } past ? Math.Clamp((now - past).TotalSeconds, 0, .05) : 1.0 / 60;
        lastFrame = now;
        time += dt;
        remainder += dt;
        if (remainder < 1.0 / 60 - .0005) return;
        var elapsed = remainder;
        remainder = Math.Max(0, remainder - 1.0 / 60) % (1.0 / 60);
        strength = Math.Clamp(strength + (running ? elapsed : -elapsed) / .20, 0, 1);
        if (!running && strength == 0) { Draw(); Stop(settle: false); }
        else Draw();
    }

    public void Stop(bool settle = true)
    {
        running = false;
        if (subscribed) CompositionTarget.Rendering -= Step;
        subscribed = false;
        lastFrame = null;
        remainder = 0;
        strength = 0;
        if (settle && !IsFlat) Draw();
    }

    private void Draw()
    {
        if (subscribed) Frames++;
        using var dc = drawing.RenderOpen();
        var envelope = strength * strength * (3 - 2 * strength);
        IsFlat = strength == 0;
        if (IsFlat)
        {
            dc.DrawRoundedRectangle(ink, null, new Rect(1, 7, 16, 3), 1.5, 1.5);
            return;
        }
        for (var index = 0; index < Periods.Length; index++)
        {
            var phase = time * Math.Tau / Periods[index] + index * 1.73;
            var wave = .50 + .30 * Math.Sin(phase) + .17 * Math.Sin(phase * .53 + index * .91);
            var height = 3 + envelope * (3 + 10 * wave);
            var width = 4 - 1.5 * envelope;
            dc.DrawRoundedRectangle(ink, null, new Rect(1 + index * (4 + .5 * envelope), (17 - height) / 2, width, height), 1.25, 1.25);
        }
    }
}
