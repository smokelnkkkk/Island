using Stopwatch = System.Diagnostics.Stopwatch;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.IO;
using System.Globalization;
using System.Windows.Threading;
using Island.Core;
using Island.Platform;

namespace Island.UI;

internal sealed class IslandWindow : Window
{
    private const double EnvelopeHeight = 160;
    private readonly Canvas stage = new() { Height = EnvelopeHeight, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Capsule primary, secondary;
    private readonly Spring opacity = new(0);
    private readonly DispatcherTimer leaveTimer;
    private IslandSettings settings;
    private ActivityView view = new(null, null, false);
    private Display? display;
    private bool suppressed, hovering, pinned, expandSecondary, rendering, economical, paused;
    private IntPtr handle;
    private long frameTime;
    private double envelopeWidth = 522;
    private double surfaceHeight = EnvelopeHeight, hubHeight, hubWidth;
    private FrameworkElement? hub;
    private readonly Button restButton;
    private readonly object restGrip;
    private readonly DispatcherTimer idleClockTimer;
    private readonly TextBlock idleTime = Ui.Text("", 13.5, Ui.Ink, true);
    private readonly TextBlock idleDate = Ui.Text("", 11.5, Ui.Muted);
    private readonly StackPanel idleClock;
    private double idleWidth = 132;
    private readonly bool inspect;
    private bool restHovered;
    private bool Resting => hub is null && view.Primary is null && settings.DisplayMode == IslandDisplayMode.Capsule;
    private int screenX, screenY, screenWidth, screenHeight;

    public IslandWindow(IslandSettings settings, Action<Activity, ActivityCommand, double> command, bool inspect = false)
    {
        this.settings = settings;
        this.inspect = inspect;
        Title = "Island · Островок";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = inspect;
        Topmost = true;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = envelopeWidth;
        Height = EnvelopeHeight;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        Content = stage;
        primary = new(stage, command);
        secondary = new(stage, command);
        leaveTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(150) };
        leaveTimer.Tick += (_, _) => { leaveTimer.Stop(); hovering = false; Retarget(); };
        RegisterPointer(primary, false, command);
        RegisterPointer(secondary, true, command);
        restButton = CreateRestButton(() => MenuRequested?.Invoke());
        restGrip = restButton.Content;
        idleTime.FontFamily = new FontFamily("Consolas");
        idleTime.VerticalAlignment = idleDate.VerticalAlignment = VerticalAlignment.Center;
        idleDate.Margin = new(8, 0, 0, 0);
        idleClock = Ui.Horizontal(idleTime, idleDate);
        idleClockTimer = new DispatcherTimer(DispatcherPriority.Background);
        idleClockTimer.Tick += (_, _) => RefreshVisibleIdleClock();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) { Position(); Paint(); } });
    }

    public bool IsAnimating => rendering;
    internal bool HubVisible => hub is not null;
    internal bool IsResting => Resting && IsVisible;
    internal Rect CapsuleBounds => primary.Bounds;
    internal double HubWidthLimit => Math.Min(440, Math.Max(145, (display?.Bounds.Width ?? 522) / PixelScale - 14));
    internal double HubHeightLimit => Math.Clamp(((display?.Bounds.Height ?? 640) / PixelScale) - 26, 70, 406);
    internal Button RestButton => restButton;
    internal bool IdleClockUpdating => idleClockTimer.IsEnabled;
    internal void SaveVisual(string path)
    {
        var area = primary.Bounds;
        if (secondary.Bounds.Width >= 3) area.Union(secondary.Bounds);
        area = stage.LayoutTransform.TransformBounds(area);
        area.Inflate(5, 5);
        var width = (int)Math.Ceiling(area.Width);
        var height = (int)Math.Ceiling(area.Height);
        var copy = new DrawingVisual();
        using (var dc = copy.RenderOpen())
        {
            var target = new Rect(0, 0, width, height);
            dc.DrawRectangle(Ui.Brush("#252A35"), null, target);
            dc.DrawRectangle(new VisualBrush(stage) { Viewbox = area, ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }, null, target);
        }
        var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(copy);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
    internal event Action? MenuRequested;
    internal event Action<bool>? HubPointer;
    internal static Button CreateRestButton(Action open)
    {
        var grip = new Border { Width = 22, Height = 2, CornerRadius = new(1), Background = Ui.Brush("#76838B98") };
        var button = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandGrip"), Content = grip,
            ToolTip = "Открыть Island", Focusable = false
        };
        System.Windows.Automation.AutomationProperties.SetName(button, "Открыть Island");
        button.Click += (_, _) => open();
        return button;
    }

    internal void ShowHub(FrameworkElement? content, double height = 0, double width = 430)
    {
        if (hub == content && hubHeight == height && hubWidth == width) return;
        if ((hub is null) != (content is null)) { hovering = false; restHovered = false; pinned = false; expandSecondary = false; }
        hub = content;
        hubHeight = height;
        hubWidth = width;
        if (height + 15 > surfaceHeight) { surfaceHeight = height + 15; Position(); }
        Retarget();
    }
    internal MusicIndicator? Indicator => primary.Indicator ?? secondary.Indicator;
    internal System.Windows.Controls.Button? MusicPlaybackButton => primary.MusicPlaybackButton ?? secondary.MusicPlaybackButton;

    public void SetDesktop(Display? selected, bool hidden, bool userPaused, bool conserve)
    {
        var changed = display != selected;
        if (!changed && suppressed == hidden && paused == userPaused && economical == conserve) return;
        display = selected;
        suppressed = hidden;
        paused = userPaused;
        economical = conserve;
        if (changed && IsVisible) Position();
        Retarget();
    }

    public void SetSettings(IslandSettings value)
    {
        settings = value;
        if (settings.Expansion == ExpansionMode.Click) hovering = false;
        if (settings.Expansion == ExpansionMode.Hover) pinned = false;
        if (IsVisible) Position();
        Retarget();
    }

    public void SetView(ActivityView value)
    {
        var layoutChanged = view.Transient != value.Transient || !SameLayout(view.Primary, value.Primary) || !SameLayout(view.Secondary, value.Secondary);
        if (view.Primary?.Key != value.Primary?.Key || view.Transient != value.Transient)
        {
            pinned = false;
            expandSecondary = false;
        }
        view = value;
        if (hub is not null) return;
        if (layoutChanged) Retarget();
        else if (IsVisible && !suppressed && !paused)
        {
            if (view.Primary is { } main) primary.SetItem(main, settings, settings.Animations, economical);
            if (view.Secondary is { } extra) secondary.SetItem(extra, settings, settings.Animations, economical);
        }
    }

    private static bool SameLayout(Activity? first, Activity? second) => first?.Key == second?.Key &&
        first?.Title == second?.Title && first?.Progress.HasValue == second?.Progress.HasValue &&
        first?.Pc?.Order == second?.Pc?.Order && first?.Pc?.Percentages == second?.Pc?.Percentages;

    internal void SetExpanded(bool expanded)
    {
        pinned = expanded;
        expandSecondary = false;
        Retarget();
    }

    internal (Native.Point Inside, Native.Point Corner, Native.Point Bottom, Native.Point? Gap) CoveragePoints()
    {
        var a = primary.Bounds;
        var b = secondary.Bounds;
        Native.Point At(double x, double y) => new() { X = screenX + (int)(x * PixelScale), Y = screenY + (int)(y * PixelScale) };
        return (At(a.Left + a.Width / 2, 7), At(a.Left + 1, 1), At(envelopeWidth / 2, 144),
            b.Width > 12 && b.Left - a.Right > 3 ? At((a.Right + b.Left) / 2, 20) : null);
    }

    private void RegisterPointer(Capsule capsule, bool extra, Action<Activity, ActivityCommand, double> command)
    {
        capsule.Frame.QueryCursor += (_, e) =>
        {
            var selected = extra ? view.Secondary : view.Primary;
            if (hub is not null || Resting || selected is null ||
                settings.Expansion == ExpansionMode.Hover && !OpensOnClick(selected)) return;

            var visual = VisualTreeHelper.HitTest(capsule.Frame, e.GetPosition(capsule.Frame))?.VisualHit;
            for (var element = visual; element is Visual && element != capsule.Frame; element = VisualTreeHelper.GetParent(element))
                if (element is ButtonBase or TextBoxBase or ComboBox or Slider or ScrollBar or PcGraph ||
                    element is UIElement { IsEnabled: false }) return;

            e.Cursor = Cursors.Hand;
            e.Handled = true;
        };
        capsule.Frame.MouseEnter += (_, _) =>
        {
            if (hub is not null) { HubPointer?.Invoke(true); return; }
            if (Resting) { restHovered = true; Retarget(); return; }
            leaveTimer.Stop();
            if (settings.Expansion == ExpansionMode.Click) return;
            if ((extra ? view.Secondary : view.Primary) is { } lesson && (lesson.Module == Module.Timely || lesson.Pc is not null))
            {
                command(lesson, ActivityCommand.OpenSection, 0);
                return;
            }
            hovering = true;
            if (!pinned) expandSecondary = extra;
            Retarget();
        };
        capsule.Frame.MouseLeave += (_, _) =>
        {
            if (hub is not null) { HubPointer?.Invoke(false); return; }
            if (restHovered) { restHovered = false; Retarget(); }
            leaveTimer.Stop(); leaveTimer.Start();
        };
        capsule.Frame.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (hub is not null || Resting) return;
            var selected = extra ? view.Secondary : view.Primary;
            if (selected is not null && OpensOnClick(selected) && !IsControl(e.OriginalSource as DependencyObject))
            {
                command(selected, ActivityCommand.OpenSection, 0);
                e.Handled = true;
                return;
            }
            if (settings.Expansion == ExpansionMode.Hover || IsControl(e.OriginalSource as DependencyObject)) return;
            pinned = !pinned || expandSecondary != extra;
            expandSecondary = extra;
            Retarget();
            e.Handled = true;
        };
        capsule.Frame.MouseRightButtonUp += (_, _) => { if (hub is null) MenuRequested?.Invoke(); };
    }

    private static bool OpensOnClick(Activity activity) =>
        activity is { Module: Module.Timely or Module.Mouse } or
            { Module: Module.Bluetooth, IsDemo: false } or { Module: Module.Pc, Policy: EventPolicy.Temporary } ||
        activity.Pc is not null;

    private static bool IsControl(DependencyObject? element)
    {
        while (element is Visual)
        {
            if (element is ButtonBase or Slider) return true;
            element = VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        handle = new WindowInteropHelper(this).Handle;
        var styles = Native.GetWindowLong(handle, Native.GwlExStyle);
        Native.SetWindowLong(handle, Native.GwlExStyle, inspect ? (styles | Native.ExNoActivate | Native.ExAppWindow) & ~Native.ExToolWindow :
            (styles | Native.ExNoActivate | Native.ExToolWindow) & ~Native.ExAppWindow);
        HwndSource.FromHwnd(handle).AddHook(Receive);
    }

    private IntPtr Receive(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x001E) Dispatcher.BeginInvoke(RefreshVisibleIdleClock);
        if (message == Native.WmMouseActivate)
        {
            handled = true;
            return new(Native.MaNoActivate);
        }
        if (message == Native.WmNcHitTest)
        {
            var coordinates = lParam.ToInt64();
            var cursorX = unchecked((short)(coordinates & 0xFFFF));
            var cursorY = unchecked((short)((coordinates >> 16) & 0xFFFF));
            var scale = PixelScale;
            var point = new Point((cursorX - screenX) / scale, (cursorY - screenY) / scale);
            if (!primary.Contains(point) && !secondary.Contains(point))
            {
                handled = true;
                return new(Native.HtTransparent);
            }
        }
        return IntPtr.Zero;
    }

    private double PixelScale => (display?.Scale ?? 1) * settings.Scale;

    private void Position()
    {
        if (display is null || handle == IntPtr.Zero) return;
        var bounds = display.Bounds;
        var scale = PixelScale;
        screenWidth = Math.Min((int)Math.Round(522 * scale), bounds.Width);
        screenHeight = Math.Min((int)Math.Round(surfaceHeight * scale), bounds.Height);
        screenX = bounds.Left + (bounds.Width - screenWidth) / 2;
        screenY = bounds.Top + Math.Clamp((int)Math.Round(settings.TopOffset * display.Scale), 0, bounds.Height - screenHeight);
        envelopeWidth = screenWidth / scale;
        stage.Width = envelopeWidth;
        stage.Height = surfaceHeight;
        stage.LayoutTransform = new ScaleTransform(settings.Scale, settings.Scale);
        Native.SetWindowPos(handle, Native.Topmost, screenX, screenY, screenWidth, screenHeight, Native.NoActivate | Native.NoOwnerZOrder);
    }

    private void Retarget()
    {
        var resting = Resting;
        var visible = display is not null && !suppressed && !paused && (view.Primary is not null || hub is not null || resting);
        if (resting && visible) UpdateIdleContent();
        else idleClockTimer.Stop();
        if (visible && hub is null && !resting && surfaceHeight < EnvelopeHeight)
        {
            surfaceHeight = EnvelopeHeight;
            Position();
        }
        opacity.Goal = visible ? 1 : 0;
        if (!visible)
        {
            pinned = hovering = expandSecondary = false;
            leaveTimer.Stop();
            if (suppressed || paused || display is null)
            {
                opacity.Settle();
                StopRendering();
                HideIsland();
                return;
            }
            if (!IsVisible) return;
        }
        else if (!IsVisible)
        {
            new WindowInteropHelper(this).EnsureHandle();
            Position();
            primary.Seed();
            secondary.Seed();
            Show();
            Position();
        }

        var main = hub is null ? view.Primary : null;
        var extra = visible && hub is null ? view.Secondary : null;
        var expanded = pinned || hovering;
        var mainExpanded = expanded && (extra is null || !expandSecondary);
        var eventDetails = view.Transient && (main?.Module is Module.Notifications or Module.Battery or Module.Usb or Module.Mouse or Module.Pc || main?.CompletionSound == true);
        var extraExpanded = expanded && extra is not null && expandSecondary;
        var left = hub is not null ? Math.Min(hubWidth, envelopeWidth - 8) : resting ?
            Math.Min(envelopeWidth - 8, idleWidth + (restHovered && settings.Animations && !economical ? 6 : 0)) :
            visible && main is not null ? WidthFor(main, mainExpanded || eventDetails, extra is not null) : 90;
        var right = extra is not null ? WidthFor(extra, extraExpanded, true) : 0;
        var gap = extra is null ? 0 : 7;
        var center = envelopeWidth / 2;
        primary.SetGoal(center - (right + gap) / 2, left, hub is not null ? hubHeight : resting ? restHovered && settings.Animations && !economical ? 34 : 32 :
            visible ? HeightFor(main!, mainExpanded || eventDetails) : 28);
        secondary.SetGoal(center + (left + gap) / 2, right, extra is not null ? HeightFor(extra, extraExpanded) : 28);
        if (hub is not null) primary.SetHub(hub, settings.Animations, economical);
        else if (resting) primary.SetHub(restButton, settings.Animations && visible, economical);
        else if (main is not null) primary.SetItem(main, settings, settings.Animations && visible, economical,
            leavingClock: ReferenceEquals(restButton.Content, idleClock) ? restButton : null);
        if (extra is not null) secondary.SetItem(extra, settings, settings.Animations && visible, economical);
        else secondary.StopIndicator();
        if (main is null) primary.StopIndicator();

        if (!settings.Animations)
        {
            opacity.Settle();
            primary.Settle();
            secondary.Settle();
            StopRendering();
        }
        Paint();
        if (AtRest) Finish();
        else if (!rendering)
        {
            rendering = true;
            frameTime = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += Step;
        }
    }

    internal void RefreshVisibleIdleClock()
    {
        if (!idleClockTimer.IsEnabled || !IsVisible) return;
        var width = idleWidth;
        UpdateIdleContent();
        if (width != idleWidth) Retarget();
    }

    private void UpdateIdleContent()
    {
        idleClockTimer.Stop();
        if (settings.IdleContent == IdleCapsuleContent.Empty)
        {
            if (restButton.Content != restGrip) restButton.Content = restGrip;
            idleWidth = 132;
            return;
        }
        var now = DateTime.Now;
        var time = IdleClock.Time(now, settings.IdleClockFormat, settings.IdleClockSeconds);
        var date = settings.IdleContent == IdleCapsuleContent.ClockAndDate
            ? IdleClock.Date(now, CultureInfo.CurrentCulture) : "";
        var remeasure = time.Length != idleTime.Text.Length || date != idleDate.Text;
        if (idleTime.Text != time) idleTime.Text = time;
        if (idleDate.Text != date) idleDate.Text = date;
        idleDate.Visibility = date.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (restButton.Content != idleClock)
        {
            restButton.Content = idleClock;
            remeasure = true;
        }
        if (remeasure)
        {
            idleClock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            idleWidth = Math.Max(104, Math.Ceiling(idleClock.DesiredSize.Width) + 28);
        }
        idleClockTimer.Interval = IdleClock.UntilNextTick(now, settings.IdleClockSeconds);
        idleClockTimer.Start();
    }

    private double WidthFor(Activity activity, bool expanded, bool paired)
    {
        if (activity.Earbuds is { } earbuds)
            return earbuds.Event == EarbudEvent.Connected ? 346 : paired ? 212 :
                earbuds.Event switch { EarbudEvent.Pinned => 234, EarbudEvent.LowBattery => 310, _ => 259 };
        if (activity.Pc is { } compact) return PcCompactView.WidthFor(compact, activity.IsDemo);
        var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var measure = new FormattedText(activity.Title, System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, typeface, 13, Brushes.White, display?.Scale ?? 1);
        var width = measure.WidthIncludingTrailingWhitespace + (activity.Progress.HasValue || activity.Module == Module.Timer ? 112 : 76);
        if (activity.Module == Module.Timely)
        {
            var subtitleMeasure = new FormattedText(activity.Subtitle, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                11, Brushes.White, display?.Scale ?? 1);
            var textWidth = Math.Max(measure.WidthIncludingTrailingWhitespace, subtitleMeasure.WidthIncludingTrailingWhitespace);
            width = textWidth == 0 ? 48 : textWidth + (activity.LessonIcon ? 76 : 48);
            return Math.Clamp(width, activity.LessonIcon && activity.Title.Length == 0 && activity.Subtitle.Length == 0 ? 48 : 76,
                Math.Max(76, paired ? Math.Min(225, envelopeWidth * .48) : envelopeWidth - 16));
        }
        if (expanded) return Math.Clamp(width + 104, 254, Math.Max(254, envelopeWidth - (paired ? 193 : 16)));
        return paired ? Math.Clamp(width, 164, 184) : Math.Clamp(width, 157, Math.Max(157, envelopeWidth - 16));
    }

    private static double HeightFor(Activity activity, bool expanded) => activity.Earbuds is { } earbuds
        ? earbuds.Event switch { EarbudEvent.Connected => 184, EarbudEvent.Pinned => 44, _ => 52 }
        : activity.Pc is not null ? 40 : expanded ? activity.Module switch
    {
        Module.Music or Module.Volume => 114,
        Module.Timer => activity.CompletionSound ? 81 : 106,
        Module.Weather when !activity.IsDemo => 106,
        Module.Mouse => 91,
        _ => activity.Progress.HasValue ? 95 : 81
    } : 44;

    private bool AtRest => opacity.AtRest && primary.AtRest && secondary.AtRest;

    private void Step(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var delta = Math.Clamp(Stopwatch.GetElapsedTime(frameTime, now).TotalSeconds, 0, .04);
        frameTime = now;
        while (delta > 0)
        {
            var dt = Math.Min(delta, 1.0 / 120);
            var step = economical ? dt * 1.65 : dt;
            opacity.Step(step);
            primary.Step(step);
            secondary.Step(step);
            delta -= dt;
        }
        Paint();
        if (AtRest) Finish();
    }

    private void Paint()
    {
        if (!IsVisible) return;
        var alpha = Math.Clamp(opacity.Value, 0, 1);
        stage.Opacity = alpha;
        primary.Paint(settings, economical);
        secondary.Paint(settings, economical);
    }

    private void Finish()
    {
        StopRendering();
        if (opacity.Goal == 0) HideIsland();
        if (secondary.WidthGoal == 0) secondary.Clear();
        var need = hub is null ? Resting ? 47 : EnvelopeHeight : Math.Max(47, hubHeight + 15);
        if (surfaceHeight != need) { surfaceHeight = need; if (IsVisible) Position(); }
    }

    private void HideIsland()
    {
        primary.Clear();
        secondary.Clear();
        if (IsVisible) Hide();
    }

    private void StopRendering()
    {
        if (!rendering) return;
        rendering = false;
        CompositionTarget.Rendering -= Step;
    }

    protected override void OnClosed(EventArgs e)
    {
        StopRendering();
        leaveTimer.Stop();
        idleClockTimer.Stop();
        primary.Clear();
        secondary.Clear();
        base.OnClosed(e);
    }

    private sealed class Spring(double value)
    {
        public double Value { get; private set; } = value;
        public double Goal { get; set; } = value;
        private double velocity;
        public bool AtRest => Value == Goal && velocity == 0;
        public void Seed(double current) { Value = current; velocity = 0; }
        public void Settle() => Seed(Goal);
        public void Step(double dt)
        {
            if (AtRest) return;
            velocity += (520 * (Goal - Value) - 38 * velocity) * dt;
            Value += velocity * dt;
            if (Math.Abs(Goal - Value) < .06 && Math.Abs(velocity) < .20) Settle();
        }
    }

    private sealed class Capsule(Canvas canvas, Action<Activity, ActivityCommand, double> command)
    {
        private readonly Spring x = new(261), width = new(0), height = new(28);
        private readonly Grid content = new();
        private readonly RectangleGeometry clip = new();
        private ActivityCard? card, outgoing;
        private FrameworkElement? hubContent;
        private FrameworkElement? outgoingHub;
        private (Module, string)? key;
        private (IslandTheme, string, double, double, bool)? style;
        public Border Frame { get; } = new() { BorderThickness = new(1), Visibility = Visibility.Collapsed, SnapsToDevicePixels = false };
        public double WidthGoal => width.Goal;
        public bool AtRest => x.AtRest && width.AtRest && height.AtRest;
        public MusicIndicator? Indicator => card?.Indicator;
        public System.Windows.Controls.Button? MusicPlaybackButton => key?.Item1 == Module.Music ? card?.PlaybackButton : null;
        public void StopIndicator() => card?.StopIndicator();

        public void Seed() { width.Seed(82); height.Seed(28); }
        public void SetGoal(double center, double w, double h)
        {
            x.Goal = center;
            width.Goal = w;
            height.Goal = h;
        }
        public void Step(double dt) { x.Step(dt); width.Step(dt); height.Step(dt); }
        public void Settle() { x.Settle(); width.Settle(); height.Settle(); }

        public void SetItem(Activity item, IslandSettings settings, bool animate, bool conserve, FrameworkElement? leavingClock = null)
        {
            var clockHandoff = hubContent is not null && hubContent == leavingClock && animate;
            if (hubContent is { } previousHub)
            {
                hubContent = null;
                if (clockHandoff)
                {
                    outgoingHub = previousHub;
                    previousHub.IsHitTestVisible = false;
                    var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(conserve ? 75 : 140));
                    fade.Completed += (_, _) => { if (outgoingHub == previousHub) RemoveOutgoingHub(); };
                    previousHub.BeginAnimation(OpacityProperty, fade);
                }
                else content.Children.Remove(previousHub);
            }
            if (card is null || key != item.Key)
            {
                if (!canvas.Children.Contains(Frame)) { Frame.Child = content; Frame.Clip = clip; canvas.Children.Add(Frame); }
                if (outgoing is not null) RemoveOutgoing(outgoing);
                var previous = card;
                var bluetoothTransition = item.Module == Module.Bluetooth || key?.Item1 == Module.Bluetooth;
                if (previous is not null)
                {
                    previous.StopIndicator();
                    previous.IsHitTestVisible = false;
                    if (animate)
                    {
                        outgoing = previous;
                        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(conserve ? 75 : bluetoothTransition ? 105 : 140));
                        fade.Completed += (_, _) => RemoveOutgoing(previous);
                        previous.BeginAnimation(OpacityProperty, fade);
                    }
                    else content.Children.Remove(previous);
                }
                card = new ActivityCard(item, command);
                content.Children.Add(card);
                if (animate && !conserve) card.EnterEarbuds();
                if (animate && (previous is not null || clockHandoff))
                    card.BeginAnimation(OpacityProperty, bluetoothTransition
                        ? EarbudModel.Motion(0, 1, conserve ? 75 : 105, conserve ? 85 : 145)
                        : new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(conserve ? 100 : 190)) { FillBehavior = FillBehavior.Stop });
                key = item.Key;
            }
            card.SetMusicAppearance(settings, conserve || !animate);
            card.Update(item, animate && !conserve);
        }

        public void SetHub(FrameworkElement element, bool animate, bool conserve)
        {
            if (hubContent == element) return;
            Clear();
            if (!canvas.Children.Contains(Frame)) { Frame.Child = content; Frame.Clip = clip; canvas.Children.Add(Frame); }
            hubContent = element;
            content.Children.Add(element);
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = 1;
            if (animate)
            {
                element.Opacity = 0;
                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(conserve ? 100 : 155))
                {
                    BeginTime = TimeSpan.FromMilliseconds(conserve ? 30 : 85),
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                };
                fade.Completed += (_, _) => { element.Opacity = 1; element.BeginAnimation(OpacityProperty, null); };
                element.BeginAnimation(OpacityProperty, fade);
            }
        }

        private void RemoveOutgoingHub()
        {
            if (outgoingHub is not { } previous) return;
            outgoingHub = null;
            previous.BeginAnimation(OpacityProperty, null);
            previous.IsHitTestVisible = true;
            content.Children.Remove(previous);
        }

        private void RemoveOutgoing(ActivityCard previous)
        {
            previous.BeginAnimation(OpacityProperty, null);
            content.Children.Remove(previous);
            if (outgoing == previous) outgoing = null;
        }

        public Rect Bounds => new(x.Value - Math.Max(0, width.Value) / 2, 0, Math.Max(0, width.Value), Math.Max(0, height.Value));
        private static double Radius(Rect rect) => Math.Min(33, Math.Min(rect.Width, rect.Height) / 2);

        public bool Contains(Point point)
        {
            var rect = Bounds;
            if ((card is null && hubContent is null) || !rect.Contains(point)) return false;
            var radius = Radius(rect);
            var dx = point.X - Math.Clamp(point.X, rect.Left + radius, rect.Right - radius);
            var dy = point.Y - Math.Clamp(point.Y, rect.Top + radius, rect.Bottom - radius);
            return dx * dx + dy * dy <= radius * radius;
        }

        public void Paint(IslandSettings settings, bool conserve)
        {
            var rect = Bounds;
            Frame.Visibility = (card is not null || hubContent is not null) && rect.Width >= 3 ? Visibility.Visible : Visibility.Collapsed;
            if (Frame.Visibility != Visibility.Visible) return;
            var radius = Radius(rect);
            Frame.Width = rect.Width;
            Frame.Height = rect.Height;
            Canvas.SetLeft(Frame, rect.X);
            Frame.CornerRadius = new(radius);
            clip.Rect = new(0, 0, rect.Width, rect.Height);
            clip.RadiusX = clip.RadiusY = radius;
            card?.Reveal(rect.Height);
            var next = (settings.Theme, settings.Tint, settings.Opacity, settings.Blur, conserve);
            if (style == next) return;
            style = next;
            if (settings.Theme == IslandTheme.Black)
            {
                Frame.Background = Ui.Brush("#F907080B");
                Frame.BorderBrush = new LinearGradientBrush(Color.FromArgb(122, 154, 163, 176), Color.FromArgb(70, 84, 91, 104), 90);
                return;
            }
            var tint = settings.Theme == IslandTheme.TintedGlass ? (Color)ColorConverter.ConvertFromString(settings.Tint) : Color.FromRgb(106, 125, 163);
            var strength = settings.Theme == IslandTheme.TintedGlass ? .52 : .36;
            var darkness = (settings.Theme == IslandTheme.TintedGlass ? .75 : .64) + settings.Opacity * .19 + settings.Blur * .05;
            Color Mix(double light, double alpha) => Color.FromArgb((byte)(255 * Math.Clamp(alpha, 0, 1)),
                (byte)(10 + tint.R * strength * light), (byte)(13 + tint.G * strength * light), (byte)(19 + tint.B * strength * light));
            if (conserve)
            {
                Frame.Background = new SolidColorBrush(Mix(.65, darkness));
                Frame.BorderBrush = Ui.Brush("#709AAAC9");
                return;
            }
            var material = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(.16, 1) };
            material.GradientStops.Add(new(Mix(.92, darkness * .94), 0));
            material.GradientStops.Add(new(Mix(.57, darkness), .33));
            material.GradientStops.Add(new(Mix(.29, darkness), .87));
            material.GradientStops.Add(new(Mix(.19, darkness), 1));
            material.Freeze();
            Frame.Background = material;
            Frame.BorderBrush = new LinearGradientBrush(Color.FromArgb(190, 225, 237, 255), Color.FromArgb(54, 156, 182, 232), 99);
        }

        public void Clear()
        {
            if (card is null && hubContent is null) return;
            card?.StopIndicator();
            if (outgoing is not null) RemoveOutgoing(outgoing);
            RemoveOutgoingHub();
            content.Children.Clear();
            card = null;
            hubContent = null;
            key = null;
            Frame.Visibility = Visibility.Collapsed;
        }
    }
}
