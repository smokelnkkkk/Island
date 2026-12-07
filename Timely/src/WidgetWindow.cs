using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Timely
{
    internal sealed class WidgetWindow : Window
    {
        internal const double DefaultWidth = 612;
        internal const double DefaultHeight = 272;
        internal const double MinimumWidth = 320;
        internal const double MinimumHeight = 220;
        private const double Grip = 17;

        private readonly WidgetPreferences preferences;
        private readonly SharedProfile shared;
        private readonly LessonNotices notices;
        private ScheduleEngine schedule;
        private string profileRevision;
        private readonly DispatcherTimer timer;
        private PreviewClock previewClock;
        private DeveloperPanel developerPanel;
        private GlassView glass;
        private ScheduleView state;
        private LayoutMode layout;
        private DateTime previous;
        private Edge activeEdge;
        private Point pointerStart;
        private Rect windowStart;
        private Matrix fromDevice;
        private bool moving;

        [Flags]
        private enum Edge { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);

        public WidgetWindow(SharedProfile shared, WidgetPreferences preferences)
        {
            this.shared = shared;
            schedule = shared.Current.Engine();
            profileRevision = shared.Current.Revision;
            notices = new LessonNotices(shared);
            this.preferences = preferences;
            Title = "Timely";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            MinWidth = MinimumWidth;
            MinHeight = MinimumHeight;
            // Leave enough room to use the controls when restoring a window from a larger display.
            var work = SystemParameters.WorkArea;
            Width = RestoreSize(preferences.Width, MinimumWidth, work.Width, DefaultWidth);
            Height = RestoreSize(preferences.Height, MinimumHeight, work.Height, DefaultHeight);
            if (preferences.Width > 0 && Finite(preferences.Left) && Finite(preferences.Top))
            {
                Left = preferences.Left;
                Top = preferences.Top;
            }
            else
            {
                PlaceAtDefault();
            }

            ContextMenu = BuildMenu();
            PreviewMouseLeftButtonDown += StartGesture;
            PreviewMouseMove += UpdateGesture;
            PreviewMouseLeftButtonUp += EndGesture;
            LostMouseCapture += CancelGesture;
            SizeChanged += delegate { Refresh(CurrentTime, false); };
            Loaded += delegate { KeepOnScreen(); };
            Closed += delegate { Save(); };

            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += delegate
            {
                DateTime now = CurrentTime;
                Refresh(now, false);
                if (developerPanel != null)
                    developerPanel.ShowTime(now, false);
                notices.Tick(now, schedule, previewClock != null);
            };
            shared.Changed += OnProfileChanged;
            Closed += delegate
            {
                timer.Stop();
                notices.Dispose();
                shared.Changed -= OnProfileChanged;
            };
            Refresh(DateTime.Now, true);
            timer.Start();
        }

        private DateTime CurrentTime { get { return previewClock == null ? DateTime.Now : previewClock.Time; } }

        private void Refresh(DateTime now, bool force, bool smooth = true)
        {
            bool newMinute = force || state == null || now.Ticks / TimeSpan.TicksPerMinute != previous.Ticks / TimeSpan.TicksPerMinute;
            var nextState = newMinute ? schedule.At(now) : state;
            var nextLayout = GlassView.LayoutFor(Width, Height);
            bool changed = state == null || state.Phase != nextState.Phase ||
                (state.Main == null ? DateTime.MinValue : state.Main.Start) !=
                (nextState.Main == null ? DateTime.MinValue : nextState.Main.Start) ||
                previous.Date != now.Date;

            var appearance = shared.Current.Glass;
            bool animate = appearance.Animate && SystemParameters.ClientAreaAnimation;
            if (force || nextLayout != layout || changed)
            {
                glass = new GlassView(nextState, now, nextLayout, appearance)
                {
                    // A transparent hit target keeps the narrow resize margin reachable.
                    Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
                };
                Content = glass;
                if (changed && state != null && animate && !force && nextLayout == layout)
                    glass.BeginAnimation(OpacityProperty, new DoubleAnimation(0.65, 1, TimeSpan.FromMilliseconds(200)));
                layout = nextLayout;
            }
            else
            {
                glass.SetProgress(nextState.ProgressAt(now), smooth);
            }
            state = nextState;
            previous = now;
        }

        private ContextMenu BuildMenu()
        {
            var menu = new ContextMenu();
            var palette = new GlassControls(shared.Current.Glass);
            palette.Skin(menu);
            var open = new MenuItem { Header = "Открыть Timely" };
            open.Click += delegate { DesktopLaunch.Open("Timely.exe"); };
            var settings = new MenuItem { Header = "Настройки" };
            settings.Click += delegate { DesktopLaunch.Open("Timely.exe", "--settings"); };
            menu.Items.Add(open);
            menu.Items.Add(settings);
            menu.Items.Add(new Separator());
            var tinted = new MenuItem { Header = "Янтарное стекло", IsCheckable = true };
            var clear = new MenuItem { Header = "Прозрачное стекло", IsCheckable = true };
            menu.Items.Add(tinted);
            menu.Items.Add(clear);
            menu.Items.Add(new Separator());
            var developer = new MenuItem { Header = "Режим разработчика" };
            developer.Click += delegate { OpenDeveloperPanel(); };
            menu.Items.Add(developer);
            var reset = new MenuItem { Header = "Сбросить размер" };
            reset.Click += delegate
            {
                Width = DefaultWidth;
                Height = DefaultHeight;
                KeepOnScreen();
                Save();
            };
            menu.Items.Add(reset);
            var close = new MenuItem { Header = "Закрыть виджет" };
            close.Click += delegate { Close(); };
            menu.Items.Add(close);
            menu.Opened += delegate
            {
                palette.Apply(shared.Current.Glass);
                clear.IsChecked = shared.Current.Glass.Clear;
                tinted.IsChecked = !shared.Current.Glass.Clear;
            };
            tinted.Click += delegate { SetGlass(false); };
            clear.Click += delegate { SetGlass(true); };
            return menu;
        }

        private void SetGlass(bool clear)
        {
            shared.Update(profile => profile.Glass.Clear = clear);
        }

        private void OnProfileChanged()
        {
            if (profileRevision == shared.Current.Revision)
                return;
            profileRevision = shared.Current.Revision;
            schedule = shared.Current.Engine();
            Refresh(CurrentTime, true);
        }

        private void OpenDeveloperPanel()
        {
            if (developerPanel != null)
            {
                developerPanel.Activate();
                return;
            }

            previewClock = new PreviewClock(DateTime.Now);
            developerPanel = new DeveloperPanel(() => schedule, previewClock, delegate
            {
                timer.Interval = TimeSpan.FromMilliseconds(previewClock.Running ? 120 : 1000);
                bool synced = shared.SetPreview(PreviewSnapshot.Capture(previewClock));
                DateTime now = CurrentTime;
                Refresh(now, false, false);
                if (synced)
                    notices.Tick(now, schedule, true);
            }, shared.Current.Glass) { Owner = this, WindowStartupLocation = WindowStartupLocation.Manual };
            developerPanel.Loaded += delegate { PlaceDeveloperPanel(); };
            developerPanel.Closed += delegate
            {
                developerPanel = null;
                previewClock = null;
                shared.SetPreview(null);
                timer.Interval = TimeSpan.FromSeconds(1);
                Refresh(CurrentTime, false, false);
            };
            shared.SetPreview(PreviewSnapshot.Capture(previewClock));
            developerPanel.Show();
        }

        private void PlaceDeveloperPanel()
        {
            const double gap = 8;
            var monitor = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            var transform = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            var area = monitor.WorkingArea;
            var work = new Rect(transform.Transform(new Point(area.Left, area.Top)),
                transform.Transform(new Point(area.Right, area.Bottom)));
            double width = developerPanel.ActualWidth;
            double height = developerPanel.ActualHeight;
            double left = Left;
            double top = Top;

            if (Left + ActualWidth + gap + width <= work.Right)
                left = Left + ActualWidth + gap;
            else if (Left - gap - width >= work.Left)
                left = Left - gap - width;
            else if (Top + ActualHeight + gap + height <= work.Bottom)
                top = Top + ActualHeight + gap;
            else
                top = Top - gap - height;

            developerPanel.Left = Math.Max(work.Left, Math.Min(left, work.Right - width));
            developerPanel.Top = Math.Max(work.Top, Math.Min(top, work.Bottom - height));
        }

        private Edge AtEdge(Point point)
        {
            var horizontal = point.X < Grip ? Edge.Left : point.X > ActualWidth - Grip ? Edge.Right : Edge.None;
            var vertical = point.Y < Grip ? Edge.Top : point.Y > ActualHeight - Grip ? Edge.Bottom : Edge.None;
            return horizontal | vertical;
        }

        private static Cursor GripCursor(Edge edge)
        {
            switch (edge)
            {
                case Edge.Left:
                case Edge.Right: return Cursors.SizeWE;
                case Edge.Top:
                case Edge.Bottom: return Cursors.SizeNS;
                case Edge.Left | Edge.Top:
                case Edge.Right | Edge.Bottom: return Cursors.SizeNWSE;
                case Edge.Right | Edge.Top:
                case Edge.Left | Edge.Bottom: return Cursors.SizeNESW;
                default: return Cursors.Arrow;
            }
        }

        private void StartGesture(object sender, MouseButtonEventArgs e)
        {
            var point = e.GetPosition(this);
            activeEdge = AtEdge(point);
            if (activeEdge == Edge.None)
            {
                moving = true;
                pointerStart = point;
            }
            else
            {
                fromDevice = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
                pointerStart = PointToScreen(point);
                windowStart = new Rect(Left, Top, ActualWidth, ActualHeight);
            }
            CaptureMouse();
            e.Handled = true;
        }

        private void UpdateGesture(object sender, MouseEventArgs e)
        {
            var point = e.GetPosition(this);
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                Cursor = GripCursor(AtEdge(point));
                return;
            }
            if (moving)
            {
                Vector drag = point - pointerStart;
                if (Math.Abs(drag.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(drag.Y) >= SystemParameters.MinimumVerticalDragDistance)
                {
                    ReleaseMouseCapture();
                    DragMove();
                }
                return;
            }
            if (activeEdge == Edge.None)
                return;

            Vector delta = fromDevice.Transform(PointToScreen(point) - pointerStart);
            double left = windowStart.Left, right = windowStart.Right;
            double top = windowStart.Top, bottom = windowStart.Bottom;
            if ((activeEdge & Edge.Left) != 0) left = Math.Min(right - MinWidth, left + delta.X);
            if ((activeEdge & Edge.Right) != 0) right = Math.Max(left + MinWidth, right + delta.X);
            if ((activeEdge & Edge.Top) != 0) top = Math.Min(bottom - MinHeight, top + delta.Y);
            if ((activeEdge & Edge.Bottom) != 0) bottom = Math.Max(top + MinHeight, bottom + delta.Y);
            Left = left;
            Top = top;
            Width = right - left;
            Height = bottom - top;
        }

        private void EndGesture(object sender, MouseButtonEventArgs e)
        {
            if (IsMouseCaptured)
            {
                bool open = moving && AtEdge(e.GetPosition(this)) == Edge.None;
                ReleaseMouseCapture();
                e.Handled = true;
                if (open)
                    DesktopLaunch.Open("Timely.exe");
            }
        }

        private void CancelGesture(object sender, MouseEventArgs e)
        {
            if (IsMouseCaptured)
                return;
            moving = false;
            activeEdge = Edge.None;
        }

        private void PlaceAtDefault()
        {
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left, area.Right - Width - 32);
            Top = area.Top + 48;
        }

        private void KeepOnScreen()
        {
            NativeRect bounds;
            if (!GetWindowRect(new WindowInteropHelper(this).Handle, out bounds))
                return;
            var window = System.Drawing.Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            bool reachable = System.Windows.Forms.Screen.AllScreens.Any(screen =>
            {
                var visible = System.Drawing.Rectangle.Intersect(window, screen.WorkingArea);
                return visible.Width >= 100 && visible.Height >= 60;
            });
            if (!reachable)
                PlaceAtDefault();
        }

        private void Save()
        {
            preferences.Left = Left;
            preferences.Top = Top;
            preferences.Width = Width;
            preferences.Height = Height;
            preferences.Save();
        }

        private static double RestoreSize(double value, double minimum, double available, double fallback)
        {
            return Finite(value) && value >= minimum ? Math.Max(minimum, Math.Min(value, available)) : fallback;
        }

        private static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
    }
}
