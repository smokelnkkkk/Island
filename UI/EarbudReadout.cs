using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.UI;

internal static class EarbudReadout
{
    public static FrameworkElement Bars(EarbudCharge charge)
    {
        var values = charge.Values().ToArray();
        if (values.Length == 0)
        {
            var empty = Ui.Text("Заряд недоступен", 11, Ui.Muted);
            empty.TextAlignment = TextAlignment.Center;
            return empty;
        }
        var bars = new UniformGrid { Rows = 1, Columns = values.Length, MaxWidth = values.Length == 1 ? 172 : 324 };
        foreach (var (part, level) in values)
        {
            var block = new StackPanel { Margin = new(4, 0, 4, 0) };
            var label = Ui.Text(EarbudCharge.Label(part), 10, Ui.Muted);
            label.TextAlignment = TextAlignment.Center;
            var text = Ui.Text(level + "%", 13, Brushes.White, true);
            text.TextAlignment = TextAlignment.Center;
            var track = new Grid { Height = 3, Margin = new(0, 4, 0, 0) };
            var ratio = level / 100d;
            var fill = new Border
            {
                Background = new SolidColorBrush(ratio < .42
                    ? EarbudModel.Blend(Color.FromRgb(249, 124, 130), Color.FromRgb(249, 194, 117), ratio / .42)
                    : EarbudModel.Blend(Color.FromRgb(249, 194, 117), Color.FromRgb(127, 223, 174), (ratio - .42) / .58)),
                CornerRadius = new(1.5), HorizontalAlignment = HorizontalAlignment.Left
            };
            track.Children.Add(new Border { Background = Ui.Brush("#4674849B"), CornerRadius = new(1.5) });
            track.Children.Add(fill);
            track.SizeChanged += (_, _) => fill.Width = ratio * track.ActualWidth;
            block.Children.Add(label);
            block.Children.Add(text);
            block.Children.Add(track);
            bars.Children.Add(block);
        }
        return bars;
    }
}

internal sealed class EarbudActivityView : Grid
{
    private readonly EarbudModel model = new();
    private readonly TextBlock title = Ui.Text("", 13.5, Brushes.White, true);
    private readonly TextBlock status = Ui.Text("", 10.5, Ui.Brush("#BDCEE5"));
    private readonly ContentControl battery = new();
    private readonly FrameworkElement? badge;
    private EarbudCharge? charge;

    public EarbudActivityView(EarbudEvent kind)
    {
        VerticalAlignment = VerticalAlignment.Top;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        if (kind == EarbudEvent.Connected)
        {
            Height = 167;
            Margin = new(14, 9, 14, 0);
            badge = IslandGlyph.Icon(Glyph.Bluetooth, 15, Ui.Brush("#A6CDFF"));
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            model.Height = 71;
            title.FontSize = 15.5;
            title.TextAlignment = TextAlignment.Center;
            status.TextAlignment = TextAlignment.Center;
            battery.Margin = new(0, 5, 0, 0);
            Children.Add(new StackPanel { Children = { badge, model, title, status, battery } });
        }
        else
        {
            Height = kind == EarbudEvent.Pinned ? 44 : 52;
            Margin = new(7, 0, 10, 0);
            model.Width = kind == EarbudEvent.Pinned ? 48 : 67;
            model.Margin = new(0, 0, 4, 0);
            var columns = new Grid { VerticalAlignment = VerticalAlignment.Center };
            columns.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            columns.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            columns.Children.Add(model);
            Ui.At(columns, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, status } }, 0, 1);
            Children.Add(columns);
        }
    }

    public void Update(Activity activity, bool animate)
    {
        var data = activity.Earbuds!;
        title.Text = activity.Title;
        title.ToolTip = activity.Title;
        var compact = data.Charge.Values(data.Parts).ToArray();
        var line = data.Event == EarbudEvent.Pinned && compact.Length > 0
            ? string.Join("  ", compact.Select(x => (x.Part switch
            {
                BatteryParts.Left => "Л ", BatteryParts.Right => "П ", BatteryParts.Case => "К ", _ => ""
            }) + x.Value + "%")) : activity.Subtitle;
        status.Text = activity.IsDemo ? "Демо · " + line : line;
        status.ToolTip = status.Text;
        model.Show(data.Appearance, animate);
        if (badge is not null && charge != data.Charge)
        {
            charge = data.Charge;
            battery.Content = EarbudReadout.Bars(data.Charge);
        }
    }

    public void Enter()
    {
        if (badge is null) return;
        model.Enter();
        badge.BeginAnimation(OpacityProperty, EarbudModel.Motion(0, 1, 34, 200));
        title.BeginAnimation(OpacityProperty, EarbudModel.Motion(0, 1, 140, 250));
        status.BeginAnimation(OpacityProperty, EarbudModel.Motion(0, 1, 150, 245));
        battery.BeginAnimation(OpacityProperty, EarbudModel.Motion(0, 1, 194, 250));
    }
}
