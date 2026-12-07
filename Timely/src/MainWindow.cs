using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Timely
{
    internal sealed class MainWindow : Window
    {
        private static readonly string[] ShortDays = { "Пн", "Вт", "Ср", "Чт", "Пт" };
        private readonly SharedProfile shared;
        private readonly LessonNotices notices;
        private readonly DispatcherTimer timer;
        private readonly Grid root = new Grid();
        private readonly PageTransition pages = new PageTransition(180);
        private readonly Grid schedulePage = new Grid();
        private readonly ContentControl scheduleHeader = new ContentControl();
        private readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly Border scene;
        private readonly Border reflection = new Border { IsHitTestVisible = false };
        private TimelyUi ui;
        private SettingsPage settings;
        private bool showingSettings;
        private double scheduleOffset;
        private ScheduleEngine schedule;
        private string revision;
        private int? selected;
        private DateTime displayDate;
        private DateTime clockDate;
        private int currentSlot = -1;
        private int doneCount = -1;
        private bool previewing;
        private PreviewSnapshot preview;
        private ScaleTransform progress;
        private ScaleTransform activeSegment;

        public MainWindow(SharedProfile shared, bool startInSettings = false)
        {
            this.shared = shared;
            notices = new LessonNotices(shared);
            Title = "Timely — расписание";
            Width = 820;
            Height = 940;
            MinWidth = 500;
            MinHeight = 440;
            MaxHeight = SystemParameters.WorkArea.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            UseLayoutRounding = true;
            GlassControls.SetScrollbars(scroll);
            WindowStyle = WindowStyle.None;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 0, ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false
            });
            Content = root;
            var layers = new Grid();
            scene = TimelyUi.Card(layers, null, 0, 0);
            root.Children.Add(scene);
            layers.Children.Add(reflection);
            layers.Children.Add(pages);
            schedulePage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            schedulePage.RowDefinitions.Add(new RowDefinition());
            schedulePage.Children.Add(scheduleHeader);
            Grid.SetRow(scroll, 1);
            schedulePage.Children.Add(scroll);
            shared.Changed += OnProfile;
            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += delegate
            {
                if (preview != null && !preview.IsActive())
                {
                    preview = null;
                    timer.Interval = TimeSpan.FromSeconds(1);
                }
                Update(false);
                notices.Tick(preview == null ? DateTime.Now : preview.Now, schedule, preview != null);
            };
            OnProfile();
            if (startInSettings)
                ShowSettings(false);
            else
                pages.Show(schedulePage, -1, false);
            timer.Start();
            Closed += delegate
            {
                timer.Stop();
                notices.Dispose();
                shared.Changed -= OnProfile;
                if (settings != null)
                    settings.Dispose();
            };
        }

        private void OnProfile()
        {
            var profile = shared.Current;
            bool changed = schedule == null || revision != profile.Revision;
            preview = profile.Preview != null && profile.Preview.IsActive() ? profile.Preview : null;
            timer.Interval = TimeSpan.FromMilliseconds(preview != null && preview.Rate > 0 ? 120 : 1000);
            if (changed)
            {
                revision = profile.Revision;
                schedule = profile.Engine();
                ui = new TimelyUi(profile.Glass);
                root.Background = ui.Base;
                scene.Background = GlassView.Surface(profile.Glass);
                reflection.Background = GlassView.Reflection(profile.Glass);
            }
            Update(changed);
        }

        public void BringForward(bool openSettings)
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            if (openSettings)
                ShowSettings(true);
        }

        private bool AnimateNavigation
        {
            get { return shared.Current.Glass.Animate && SystemParameters.ClientAreaAnimation; }
        }

        private void ShowSettings(bool animate)
        {
            if (showingSettings)
                return;
            scheduleOffset = scroll.VerticalOffset;
            showingSettings = true;
            if (settings == null)
                settings = new SettingsPage(shared, ShowSchedule, () => WindowActions(false));
            settings.SetActive(true);
            Title = "Timely — настройки";
            pages.Show(settings, 1, animate && AnimateNavigation);
        }

        private void ShowSchedule()
        {
            if (!showingSettings)
                return;
            showingSettings = false;
            settings.SetActive(false);
            Title = "Timely — расписание";
            pages.Show(schedulePage, -1, AnimateNavigation);
            scroll.ScrollToVerticalOffset(scheduleOffset);
        }

        private void Update(bool rebuild)
        {
            DateTime now = preview == null ? DateTime.Now : preview.Now;
            var view = schedule.At(now);
            DateTime nearest = view.Main == null ? now.Date : view.Main.Start.Date;
            DateTime date = selected.HasValue ? PreviewScenarios.AtDay(nearest, selected.Value) : nearest;
            var lessons = schedule.ForDate(date);
            int current = view.Phase == Phase.Lesson && date == now.Date ? view.Main.Slot : -1;
            int done = lessons.Count(lesson => lesson.End <= now);
            if (rebuild || displayDate != date || clockDate != now.Date || currentSlot != current ||
                doneCount != done || previewing != (preview != null))
            {
                displayDate = date;
                clockDate = now.Date;
                currentSlot = current;
                doneCount = done;
                previewing = preview != null;
                Rebuild(lessons, now);
            }
            double value = current == -1 ? 0 : view.ProgressAt(now);
            SetProgress(progress, value);
            SetProgress(activeSegment, value);
        }

        private void SetProgress(ScaleTransform transform, double value)
        {
            if (transform == null || Math.Abs(transform.ScaleX - value) < 0.00001)
                return;
            double previous = transform.ScaleX;
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            transform.ScaleX = value;
            if (shared.Current.Glass.Animate && SystemParameters.ClientAreaAnimation && Math.Abs(value - previous) < 0.1)
                transform.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(previous, value, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop });
        }

        private void Rebuild(Lesson[] lessons, DateTime now)
        {
            progress = activeSegment = null;
            double offset = showingSettings ? scheduleOffset : scroll.VerticalOffset;
            scheduleHeader.Content = Header(now);
            var body = new StackPanel { Margin = new Thickness(24, 0, 24, 20) };
            body.Children.Add(DayCard(lessons, now));
            body.Children.Add(DayButtons());
            foreach (var lesson in lessons)
                body.Children.Add(LessonCard(lesson, now));
            if (lessons.Length == 0)
                body.Children.Add(TimelyUi.Card(TimelyUi.Label("На этот день уроков нет.", 16), TimelyUi.Brush("#20FFF1DB"), 18));
            scroll.Content = body;
            scroll.ScrollToVerticalOffset(offset);
        }

        private FrameworkElement Header(DateTime now)
        {
            var header = new DockPanel { Margin = new Thickness(24, 18, 18, 16) };
            var actions = WindowActions(true);
            DockPanel.SetDock(actions, Dock.Right);
            header.Children.Add(actions);

            var brand = new StackPanel { Background = Brushes.Transparent };
            brand.Children.Add(TimelyUi.Label("Timely  ·  7Г", 24, null, true));
            string date = now.ToString("d MMMM yyyy", TimelyUi.Russian);
            brand.Children.Add(TimelyUi.Label(previewing ? "Тестовое время · " + date : date, 13, TimelyUi.Muted));
            brand.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2)
                    WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                else
                    DragMove();
            };
            header.Children.Add(brand);
            return header;
        }

        private StackPanel WindowActions(bool scheduleActions)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            if (scheduleActions)
            {
                AddAction(actions, "Открыть виджет", () => DesktopLaunch.Open("TimelyWidget.exe"));
                var button = AddAction(actions, "Настройки", () => ShowSettings(true));
                button.Content = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M7 1H11L12 3L14 3L16 6L15 8L16 10L14 13L12 13L11 15H7L6 13H4L2 10L3 8L2 6L4 3H6Z M9 5A3 3 0 1 1 9 11A3 3 0 1 1 9 5Z"),
                    Width = 17, Height = 17, Stretch = Stretch.Uniform, Stroke = ui.Accent,
                    StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round
                };
                button.ToolTip = "Настройки";
                AutomationProperties.SetName(button, "Настройки");
            }
            AddAction(actions, "—", () => WindowState = WindowState.Minimized).ToolTip = "Свернуть";
            AddAction(actions, "×", Close).ToolTip = "Закрыть";
            return actions;
        }

        private Button AddAction(Panel actions, string text, Action click)
        {
            var button = ui.Button(text, click);
            button.Margin = new Thickness(5, 0, 0, 0);
            actions.Children.Add(button);
            return button;
        }

        private FrameworkElement DayCard(Lesson[] lessons, DateTime now)
        {
            var block = new StackPanel();
            block.Children.Add(TimelyUi.Label(displayDate.ToString("d MMMM", TimelyUi.Russian), 13, TimelyUi.Muted));
            block.Children.Add(TimelyUi.Label(TimelyUi.Russian.TextInfo.ToTitleCase(
                displayDate.ToString("dddd", TimelyUi.Russian)), 25, null, true));
            if (lessons.Length > 0)
            {
                var meta = new DockPanel { Margin = new Thickness(0, 8, 0, 9) };
                var hours = TimelyUi.Label(lessons[0].Start.ToString("HH:mm") + "–" +
                    lessons[lessons.Length - 1].End.ToString("HH:mm"), 13, TimelyUi.Muted);
                DockPanel.SetDock(hours, Dock.Right);
                meta.Children.Add(hours);
                meta.Children.Add(TimelyUi.Label(doneCount + " из " + lessons.Length + " завершено", 13, TimelyUi.Muted));
                block.Children.Add(meta);
                var bar = new UniformGrid { Rows = 1 };
                foreach (var lesson in lessons)
                {
                    ScaleTransform fill;
                    var segment = ProgressBar(out fill);
                    segment.Margin = new Thickness(0, 0, 4, 0);
                    if (lesson.Slot == currentSlot)
                        activeSegment = fill;
                    else if (lesson.End <= now)
                        fill.ScaleX = 1;
                    bar.Children.Add(segment);
                }
                block.Children.Add(bar);
            }
            return TimelyUi.Card(block, ui.Selected, 15, 20);
        }

        private FrameworkElement DayButtons()
        {
            var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, -6, 12) };
            for (int i = 0; i < ShortDays.Length; i++)
            {
                int day = i;
                var button = ui.Button(ShortDays[i], () =>
                {
                    selected = day;
                    Update(true);
                    scroll.ScrollToTop();
                }, PreviewScenarios.DayIndex(displayDate) == i);
                button.ToolTip = TimelyUi.Days[i];
                button.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(button);
            }
            return row;
        }

        private FrameworkElement LessonCard(Lesson lesson, DateTime now)
        {
            bool current = lesson.Slot == currentSlot;
            bool done = lesson.End <= now;
            var content = new StackPanel();
            var row = new DockPanel();
            content.Children.Add(row);
            var tile = TimelyUi.Card(SubjectIcons.Create(lesson.Subject, 22, ui.Accent), ui.Selected, 0, 12);
            tile.Width = tile.Height = 45;
            tile.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(tile);
            if (lesson.Room.Length > 0)
            {
                var roomText = TimelyUi.Label(lesson.Room, 13);
                roomText.TextWrapping = TextWrapping.NoWrap;
                roomText.TextTrimming = TextTrimming.CharacterEllipsis;
                roomText.ToolTip = lesson.Room;
                var room = TimelyUi.Card(roomText, TimelyUi.Brush("#28FFE7C7"), 7, 9);
                room.MaxWidth = 135;
                room.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(room, Dock.Right);
                row.Children.Add(room);
            }
            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            details.Children.Add(TimelyUi.Label(lesson.Subject, 17, done ? TimelyUi.Quiet : TimelyUi.Text, true));
            string line = lesson.Slot + "-й урок · " + lesson.Start.ToString("HH:mm") + "–" + lesson.End.ToString("HH:mm");
            details.Children.Add(TimelyUi.Label(line, 13, TimelyUi.Muted));
            row.Children.Add(details);
            if (current)
            {
                var bar = ProgressBar(out progress);
                bar.Margin = new Thickness(0, 11, 0, 4);
                content.Children.Add(bar);
                content.Children.Add(TimelyUi.Label("Текущий урок", 12, ui.Accent));
            }
            var card = TimelyUi.Card(content, current ? ui.Selected : TimelyUi.Brush("#2C241E"), 11, 16);
            if (done)
                card.Opacity = 0.75;
            card.Margin = new Thickness(0, 0, 0, 8);
            return card;
        }

        private Border ProgressBar(out ScaleTransform progress)
        {
            return new Border
            {
                Height = 5, Background = TimelyUi.Brush("#43FFE0BC"), CornerRadius = new CornerRadius(3),
                Child = new Border
                {
                    CornerRadius = new CornerRadius(3), Background = ui.Accent,
                    RenderTransform = progress = new ScaleTransform(0, 1)
                }
            };
        }
    }
}
