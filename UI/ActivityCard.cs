using System.Windows;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Island.Core;

namespace Island.UI;

internal sealed partial class ActivityCard : Grid
{
    private static readonly ConditionalWeakTable<byte[], Lazy<Task<MusicCover?>>> decodedCovers = new();
    private static readonly FontFamily TextFamily = new("Segoe UI Variable, Segoe UI");
    private static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private readonly TextBlock title = Ui.Text("", 13, Brushes.White, true);
    private readonly TextBlock subtitle = Ui.Text("", 11, Ui.Brush("#C8CFDF"));
    private readonly TextBlock metric = Ui.Text("", 12, Brushes.White, true);
    private readonly TextBlock details = Ui.Text("", 12, Ui.Brush("#E3E9F8"));
    private readonly TextBlock source = Ui.Text("", 10, Ui.Brush("#BBC7E4"), true);
    private readonly StackPanel expanded;
    private readonly StackPanel controls = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Slider progress = new() { Minimum = 0, Maximum = 1, Height = 22, Focusable = false };
    private readonly Border meter = new() { Height = 4, Background = Ui.Brush("#5A657B"), CornerRadius = new(2) };
    private readonly Border amount = new() { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new(2) };
    private readonly Border tile = null!;
    private readonly Image? coverImage;
    private byte[]? requestedCover;
    private readonly TextBlock? deviceIcon;
    private int? renderedWeather;
    private readonly PcCompactView? pc;
    private readonly EarbudActivityView? earbuds;
    private readonly MusicIndicator? equalizer;
    private readonly Action<Activity, ActivityCommand, double> command;
    private Activity activity;
    private Button? toggle, previous, next, mute, timerMode;
    private bool updating, motion;

    public ActivityCard(Activity initial, Action<Activity, ActivityCommand, double> command)
    {
        activity = initial;
        this.command = command;
        if (initial.Earbuds is { } earbud)
        {
            Children.Add(earbuds = new(earbud.Event));
            expanded = new();
            earbuds.Update(initial, false);
            return;
        }
        if (initial.Pc is not null)
        {
            Children.Add(pc = new());
            expanded = new();
            Update(initial, false);
            return;
        }
        var metadata = Modules.All[initial.Module];
        var accent = Ui.Brush(metadata.Color);
        var expandedAccent = Ui.Brush(metadata.Color);
        source.Foreground = expandedAccent;
        var header = new Grid { Height = 44, Margin = new(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        tile = new Border { Width = 28, Height = 28, CornerRadius = new(9), VerticalAlignment = VerticalAlignment.Center };
        if (initial.Module == Module.Music)
        {
            musicEqualizerInk = new SolidColorBrush(((SolidColorBrush)accent).Color);
            equalizer = new MusicIndicator(musicEqualizerInk) { Width = 19, Height = 17, VerticalAlignment = VerticalAlignment.Center };
            if (initial.IsDemo)
            {
                tile.Background = new LinearGradientBrush(Color.FromRgb(240, 139, 165), Color.FromRgb(77, 67, 151), 55);
                var art = new Grid { ClipToBounds = true };
                art.Children.Add(new Ellipse { Width = 21, Height = 21, Fill = Ui.Brush("#705881"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(3, 0, 0, 0) });
                art.Children.Add(new Ellipse { Width = 16, Height = 16, Stroke = Ui.Brush("#FFBCA9"), StrokeThickness = 1.2 });
                art.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = Ui.Brush("#FFD4BB") });
                tile.Child = art;
            }
            else
            {
                tile.Background = Ui.Brush("#4D2940");
                var art = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, 28, 28), 9, 9) };
                art.Children.Add(Ui.Icon(metadata.Symbol, 15, accent));
                coverImage = new Image { Width = 28, Height = 28, Stretch = Stretch.UniformToFill };
                art.Children.Add(coverImage);
                tile.Child = art;
            }
        }
        else
        {
            var color = ((SolidColorBrush)accent).Color;
            tile.Background = new SolidColorBrush(Color.FromArgb(43, color.R, color.G, color.B));
            if (initial.Module == Module.Pc) tile.Child = IslandGlyph.Icon(Glyph.Pc, 18, accent);
            else if (initial.Module == Module.Mouse) tile.Child = IslandGlyph.Icon(Glyph.Mouse, 18, accent);
            else if (initial.Module != Module.Weather) tile.Child = deviceIcon = Ui.Icon(metadata.Symbol, 15, accent);
        }
        Ui.At(header, tile, 0, 0);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 6, 0) };
        labels.Children.Add(title);
        labels.Children.Add(subtitle);
        Ui.At(header, labels, 0, 1);
        metric.VerticalAlignment = VerticalAlignment.Center;
        metric.MaxWidth = 66;
        Ui.At(header, metric, 0, 2);

        if (equalizer is not null) Ui.At(header, equalizer, 0, 2);
        Children.Add(header);

        expanded = new StackPanel { Margin = new(15, 44, 15, 0), VerticalAlignment = VerticalAlignment.Top };
        var info = new Grid();
        info.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        info.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        details.Margin = new(0, 0, 7, 0);
        details.TextWrapping = TextWrapping.Wrap;
        details.MaxHeight = 32;
        Ui.At(info, details, 0, 0);
        Ui.At(info, source, 0, 1);
        source.VerticalAlignment = VerticalAlignment.Top;
        expanded.Children.Add(info);
        amount.Background = accent;
        meter.Child = amount;
        meter.Margin = new(0, 8, 0, 5);
        meter.SizeChanged += (_, _) => SetMeter();
        expanded.Children.Add(meter);
        expanded.Children.Add(progress);
        AutomationProperties.SetName(progress, initial.Module == Module.Music ? "Позиция трека" : "Уровень громкости");
        progress.ValueChanged += (_, _) => { if (!updating) Send(ActivityCommand.SetLevel, progress.Value); };
        expanded.Children.Add(controls);
        switch (initial.Module)
        {
            case Module.Music:
                previous = AddButton("\uE892", "Предыдущий трек", ActivityCommand.Previous);
                toggle = BuildPlaybackButton();
                controls.Children.Add(toggle);
                next = AddButton("\uE893", "Следующий трек", ActivityCommand.Next);
                InitMusicColors();
                break;
            case Module.Volume:
                mute = AddButton("\uE74F", "Выключить звук", ActivityCommand.Mute);
                break;
            case Module.Timer when !initial.CompletionSound:
                toggle = BuildPlaybackButton();
                controls.Children.Add(toggle);
                AddButton("\uE72C", "Сбросить", ActivityCommand.Reset);
                if (initial.IsDemo) timerMode = AddButton("\uE916", "Секундомер", ActivityCommand.ToggleStopwatch);
                else
                {
                    AddButton("\uE8BB", "Отменить", ActivityCommand.Cancel);
                    if (initial.Stopwatch) AddButton("\uE7C1", "Круг", ActivityCommand.Lap);
                    AddButton("\uE8A7", "Управление отсчётом", ActivityCommand.OpenSection);
                }
                break;
            case Module.Weather when !initial.IsDemo:
                AddButton("\uE8A7", "Открыть прогноз", ActivityCommand.OpenSection);
                break;
        }
        Children.Add(expanded);
        Update(initial, false);
    }

    public void Update(Activity item, bool animate)
    {
        if (earbuds is not null)
        {
            earbuds.Update(item, animate);
            return;
        }
        activity = item;
        if (pc is not null && item.Pc is { } compact)
        {
            pc.Update(compact, item.IsDemo, animate);
            return;
        }
        motion = animate;
        updating = true;
        title.Text = item.Title;
        subtitle.Text = item.IsDemo ? "Демо · " + item.Subtitle : item.Subtitle;
        details.Text = item.Details;
        source.Text = item.IsDemo ? "ДЕМО" : "";
        if (deviceIcon is not null) deviceIcon.Text = item.Symbol ?? Modules.All[item.Module].Symbol;
        if (item is { Module: Module.Mouse, Progress: { } charge })
            metric.Foreground = amount.Background = Ui.Brush(charge <= .10 ? "#FA9AA7" : charge <= .20 ? "#FFD18D" : "#ADE6CC");
        if (item.Module == Module.Weather && (tile.Child is null || renderedWeather != item.WeatherCode))
        {
            renderedWeather = item.WeatherCode;
            tile.Child = IslandGlyph.Icon(IslandGlyph.Weather(item.WeatherCode ?? 2), 19, Ui.Brush("#A9D9F7"));
        }
        if (item.Module == Module.Timely)
        {
            tile.Visibility = item.LessonIcon ? Visibility.Visible : Visibility.Collapsed;
            tile.Child = item.LessonIcon ? TimelyIcons.Icon(item.Lesson?.Subject ?? item.Title, 18, Ui.Brush("#C0DE9B")) : null;
            title.Visibility = title.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            subtitle.Visibility = subtitle.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        if (coverImage is not null && requestedCover != item.Artwork) SetCover(item.Artwork);
        metric.Text = item.Module == Module.Timer ? item.Details : item.Progress is double value ? $"{value:P0}" : "";
        if (item.Muted) metric.Text = "\uE74F";
        metric.FontFamily = item.Muted ? Symbols : TextFamily;
        metric.Visibility = item.Module == Module.Music || item.CompletionSound ? Visibility.Collapsed : Visibility.Visible;
        var slider = item.Module == Module.Volume || item.Module == Module.Music && item.Controls.HasFlag(ActivityControls.Seek);
        progress.Visibility = item.Progress.HasValue && slider ? Visibility.Visible : Visibility.Collapsed;
        meter.Visibility = item.Progress.HasValue && progress.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (expanded.Visibility == Visibility.Visible) SetProgress();
        var playLabel = item.Module == Module.Music ? "Воспроизвести" : (item.Progress > 0 || item.Stopwatch) ? "Продолжить" : "Запустить";
        UpdatePlaybackButton(toggle);
        UpdateButton(mute, item.Muted ? "\uE767" : "\uE74F", item.Muted ? "Включить звук" : "Выключить звук");
        UpdateButton(timerMode, "\uE916", item.Stopwatch ? "Переключить на таймер" : "Переключить на секундомер");
        if (item.Module == Module.Music)
        {
            toggle!.IsEnabled = item.Controls.HasFlag(ActivityControls.Toggle);
            previous!.IsEnabled = item.Controls.HasFlag(ActivityControls.Previous);
            next!.IsEnabled = item.Controls.HasFlag(ActivityControls.Next);
        }
        updating = false;
        if (equalizer is not null)
        {
            equalizer.Visibility = animate ? Visibility.Visible : Visibility.Collapsed;
            equalizer.SetMotion(animate, item.Running);
        }

        void UpdatePlaybackButton(Button? button)
        {
            if (button?.Content is not PlaybackGlyph glyph) return;
            glyph.SetPlaying(item.Running, animate);
            var label = item.Running ? "Пауза" : playLabel;
            if (button.ToolTip as string == label) return;
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
        }
    }

    public void Reveal(double height)
    {
        if (pc is not null || earbuds is not null) return;
        expanded.Opacity = Math.Clamp((height - 51) / 23, 0, 1);
        var interactive = height >= 105 || activity is { Module: Module.Weather, IsDemo: false } && height >= 79;
        expanded.IsHitTestVisible = interactive;
        var old = expanded.Visibility;
        expanded.Visibility = height <= 46 ? Visibility.Collapsed : Visibility.Visible;
        if (expanded.Visibility == Visibility.Visible && old != Visibility.Visible) SetProgress();
    }

    public void StopIndicator()
    {
        equalizer?.Stop(settle: false);
        pc?.Stop();
    }
    public MusicIndicator? Indicator => equalizer;
    public void EnterEarbuds() => earbuds?.Enter();
    internal Button? PlaybackButton => expanded.IsHitTestVisible ? toggle : null;

    private void SetProgress()
    {
        var wasUpdating = updating;
        updating = true;
        if (progress.Visibility == Visibility.Visible && !progress.IsMouseCaptureWithin) progress.Value = activity.Progress ?? 0;
        if (meter.Visibility == Visibility.Visible) SetMeter();
        updating = wasUpdating;
    }

    private void SetMeter()
    {
        var width = meter.ActualWidth * Math.Clamp(activity.Progress ?? 0, 0, 1);
        if (amount.Width == width) return;
        var current = amount.ActualWidth;
        amount.BeginAnimation(WidthProperty, null);
        amount.Width = width;
        if (motion && activity is { Module: Module.Timer, Running: true, IsDemo: false } && current > 0)
            amount.BeginAnimation(WidthProperty, new DoubleAnimation(current, width, TimeSpan.FromMilliseconds(400)) { FillBehavior = FillBehavior.Stop });
    }

    private async void SetCover(byte[]? data)
    {
        requestedCover = data;
        coverImage!.Source = null;
        if (data is null)
        {
            artworkColors = null;
            ApplyMusicColors();
            return;
        }
        var cover = await decodedCovers.GetValue(data, static bytes => new Lazy<Task<MusicCover?>>(() => Task.Run(() => Decode(bytes)))).Value;
        if (requestedCover != data) return;
        coverImage.Source = cover?.Image;
        artworkColors = cover?.Palette;
        ApplyMusicColors();
    }

    private static MusicCover? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return new(image, ArtworkPalette.Extract(image));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException) { return null; }
    }

    private Button AddButton(string icon, string label, ActivityCommand action)
    {
        var button = Ui.IconButton(icon, label, () => Send(action));
        StyleButton(button);
        controls.Children.Add(button);
        return button;
    }

    private Button BuildPlaybackButton()
    {
        var button = new Button { Content = new PlaybackGlyph(), HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => Send(ActivityCommand.Toggle);
        StyleButton(button);
        return button;
    }

    private static void StyleButton(Button button)
    {
        button.Margin = new(4, 1, 4, 0);
        button.MinHeight = 24;
        button.MinWidth = 29;
        button.Padding = new(5, 3, 5, 3);
        button.Background = Ui.Brush("#343B4B");
        button.BorderBrush = Ui.Brush("#485267");
        button.Focusable = false;
    }

    private static void UpdateButton(Button? button, string glyph, string label)
    {
        if (button is null) return;
        var icon = (TextBlock)button.Content;
        if (icon.Text != glyph) icon.Text = glyph;
        if (button.ToolTip as string == label) return;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
    }

    private void Send(ActivityCommand action, double value = 0) => command(activity, action, value);
}
