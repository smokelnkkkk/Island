using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.UI;

internal sealed class HubTileGrid : Canvas
{
    internal const double RowHeight = 75;
    private sealed record Tile(HubSection Section, Grid View, ScaleTransform Scale, TranslateTransform Offset);
    private readonly List<Tile> tiles = [];
    private readonly List<Tile> preview = [];
    private readonly int columns;
    private readonly double slot;
    private readonly Func<bool> animate;
    private readonly Border insertion;
    private Tile? pressed, dragged;
    private Point pressPoint;
    private Vector grabOffset;
    private int targetIndex;

    internal event Action<bool>? DraggingChanged;
    internal event Action<IReadOnlyList<HubSection>>? OrderChanged;

    public HubTileGrid(IEnumerable<HubSection> sections, int columns, double slot, bool editing, Func<bool> animate,
        Func<HubSection, Button> createButton, Func<HubSection, FrameworkElement?> decorate)
    {
        this.columns = columns;
        this.slot = slot;
        this.animate = animate;
        Width = columns * slot;
        HorizontalAlignment = HorizontalAlignment.Center;
        Background = Brushes.Transparent;
        insertion = new Border
        {
            Width = Math.Max(0, slot - 9), Height = RowHeight - 9, CornerRadius = new(12), BorderThickness = new(1),
            BorderBrush = Ui.Brush("#7897C8DB"), Background = Ui.Brush("#181CC3DA"),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        Children.Add(insertion);
        foreach (var section in sections)
        {
            var button = createButton(section);
            var scale = new ScaleTransform(1, 1);
            var move = new TranslateTransform();
            var transforms = new TransformGroup { Children = { scale, move } };
            var view = new Grid { Width = slot, Height = RowHeight, RenderTransform = transforms, RenderTransformOrigin = new(.5, .5) };
            view.Children.Add(button);
            if (editing && decorate(section) is { } badge) view.Children.Add(badge);
            var tile = new Tile(section, view, scale, move);
            tiles.Add(tile);
            Children.Add(view);
            if (!editing) continue;
            button.Cursor = Cursors.SizeAll;
            button.PreviewMouseLeftButtonDown += (_, e) =>
            {
                pressed = tile;
                pressPoint = e.GetPosition(this);
                grabOffset = pressPoint - TopLeft(tile);
                e.Handled = true;
            };
        }
        Height = ((tiles.Count + columns - 1) / columns) * RowHeight;
        Layout(tiles, motion: false);
        if (!editing) return;
        PreviewMouseMove += (_, e) =>
        {
            if (pressed is null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { Cancel(); return; }
            var position = e.GetPosition(this);
            if (dragged is null)
            {
                if (Math.Abs(position.X - pressPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(position.Y - pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                if (!CaptureMouse()) { pressed = null; return; }
                BeginDrag(pressed.Section);
            }
            DragTo(position - grabOffset + new Vector(slot / 2, RowHeight / 2));
            e.Handled = true;
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (pressed is null) return;
            var point = e.GetPosition(this);
            Finish(dragged is not null && point.X >= 0 && point.X <= ActualWidth && point.Y >= 0 && point.Y <= ActualHeight);
            e.Handled = true;
        };
        MouseLeave += (_, _) => { if (dragged is null) pressed = null; };
        LostMouseCapture += (_, _) => Cancel();
        PreviewMouseWheel += (_, e) => { if (dragged is not null) e.Handled = true; };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Cancel(); e.Handled = true; } };
        Unloaded += (_, _) => Cancel();
    }

    private Point Slot(int index) => new(HubGridLayout.Left(index, tiles.Count, columns, slot), index / columns * RowHeight);
    private static Point TopLeft(Tile tile) => new(GetLeft(tile.View) + tile.Offset.X, GetTop(tile.View) + tile.Offset.Y);

    internal void BeginDrag(HubSection section)
    {
        if (dragged is not null) return;
        var tile = tiles.FirstOrDefault(value => value.Section == section);
        if (tile is null) return;
        dragged = tile;
        preview.Clear();
        preview.AddRange(tiles);
        targetIndex = tiles.IndexOf(tile);
        SetZIndex(tile.View, 2);
        Change(tile.Scale, ScaleTransform.ScaleXProperty, animate() ? 1.055 : 1, 125);
        Change(tile.Scale, ScaleTransform.ScaleYProperty, animate() ? 1.055 : 1, 125);
        insertion.Visibility = Visibility.Visible;
        UpdateMarker();
        DraggingChanged?.Invoke(true);
    }

    internal void DragTo(Point center)
    {
        if (dragged is not { } tile) return;
        var index = HubGridLayout.Closest(center.X, center.Y, tiles.Count, columns, slot, RowHeight);
        var x = Math.Clamp(center.X - slot / 2, 0, Math.Max(0, Width - slot));
        var y = Math.Clamp(center.Y - RowHeight / 2 - (animate() ? 3 : 0), -2, Math.Max(0, Height - RowHeight));
        SetOffset(tile.Offset, TranslateTransform.XProperty, x - GetLeft(tile.View));
        SetOffset(tile.Offset, TranslateTransform.YProperty, y - GetTop(tile.View));
        if (index == targetIndex) return;
        preview.Remove(tile);
        preview.Insert(index, tile);
        targetIndex = index;
        UpdateMarker();
        Layout(preview, motion: true);
    }

    internal void Cancel() => Finish(commit: false);

    internal void Finish(bool commit)
    {
        pressed = null;
        if (dragged is not { } tile) return;
        dragged = null;
        insertion.Visibility = Visibility.Collapsed;
        var changed = commit && !tiles.SequenceEqual(preview);
        if (changed) { tiles.Clear(); tiles.AddRange(preview); }
        preview.Clear();
        if (IsMouseCaptured) ReleaseMouseCapture();
        SetZIndex(tile.View, 0);
        Change(tile.Scale, ScaleTransform.ScaleXProperty, 1, 170);
        Change(tile.Scale, ScaleTransform.ScaleYProperty, 1, 170);
        Layout(tiles, motion: true);
        DraggingChanged?.Invoke(false);
        if (changed) OrderChanged?.Invoke(tiles.Select(entry => entry.Section).ToArray());
    }

    private void UpdateMarker()
    {
        var p = Slot(targetIndex);
        SetLeft(insertion, p.X + 4.5);
        SetTop(insertion, p.Y + 4.5);
    }

    private void Layout(IReadOnlyList<Tile> order, bool motion)
    {
        for (var i = 0; i < order.Count; i++)
        {
            var tile = order[i];
            if (tile == dragged) continue;
            var next = Slot(i);
            if (GetLeft(tile.View) == next.X && GetTop(tile.View) == next.Y &&
                tile.Offset.X == 0 && tile.Offset.Y == 0) continue;
            var old = TopLeft(tile);
            SetLeft(tile.View, next.X);
            SetTop(tile.View, next.Y);
            SetOffset(tile.Offset, TranslateTransform.XProperty, motion && double.IsFinite(old.X) ? old.X - next.X : 0);
            SetOffset(tile.Offset, TranslateTransform.YProperty, motion && double.IsFinite(old.Y) ? old.Y - next.Y : 0);
            Change(tile.Offset, TranslateTransform.XProperty, 0, 170);
            Change(tile.Offset, TranslateTransform.YProperty, 0, 170);
        }
    }

    private static void SetOffset(TranslateTransform transform, DependencyProperty property, double value)
    {
        transform.BeginAnimation(property, null);
        transform.SetValue(property, value);
    }

    private void Change(Animatable transform, DependencyProperty property, double value, int milliseconds)
    {
        var from = (double)transform.GetValue(property);
        transform.SetValue(property, value);
        transform.BeginAnimation(property, animate() && from != value ? new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        } : null, HandoffBehavior.SnapshotAndReplace);
    }
}
