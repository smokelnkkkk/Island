using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Timely
{
    internal enum LayoutMode { Compact, Medium, Large }

    internal sealed class GlassView : Grid
    {
        private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
        private readonly Brush white = Paint("#FFFFF8EE");
        private readonly Brush secondary = Paint("#FFE8DCCD");
        private readonly Brush quiet = Paint("#FFCDBFB1");
        private readonly Brush accent;
        private readonly LayoutMode mode;
        private readonly bool animate;
        private ScaleTransform progress;
        private Border progressTrack;
        private string progressLabel;
        private int progressPercent = -1;

        public GlassView(ScheduleView view, DateTime now, LayoutMode mode, bool clear, bool animate)
            : this(view, now, mode, new GlassSettings { Clear = clear, Animate = animate })
        { }

        public GlassView(ScheduleView view, DateTime now, LayoutMode mode, GlassSettings appearance)
        {
            this.mode = mode;
            animate = appearance.Animate && SystemParameters.ClientAreaAnimation;
            accent = new SolidColorBrush(GlassColor("#FFFFD49E", "#FFDDE9FA", appearance, false));

            var shell = new Grid { Margin = new Thickness(12) };
            shell.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(31),
                Background = Surface(appearance),
                BorderThickness = new Thickness(1),
                BorderBrush = Gradient("#EAFBF2DF", "#38FFF6EA", "#70E3B58D"),
                Effect = new DropShadowEffect { BlurRadius = 9 + 24 * Unit(appearance.Blur), ShadowDepth = 5, Opacity = 0.48 }
            });
            shell.Children.Add(new Border
            {
                Margin = new Thickness(1),
                CornerRadius = new CornerRadius(30),
                Background = Reflection(appearance),
                IsHitTestVisible = false
            });
            shell.Children.Add(new Border
            {
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(28),
                BorderThickness = new Thickness(1),
                BorderBrush = Gradient("#3EFFFFFF", "#0AFFFFFF", "#23FFFFFF"),
                IsHitTestVisible = false
            });
            Children.Add(shell);

            var content = new Grid { Margin = new Thickness(mode == LayoutMode.Compact ? 17 : 20) };
            shell.Children.Add(content);
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bool showSide = view.Main != null && mode != LayoutMode.Compact;
            if (showSide)
            {
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                content.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(mode == LayoutMode.Large ? 1.1 : 0.96, GridUnitType.Star)
                });
            }

            var main = BuildMain(view, now);
            content.Children.Add(main);
            if (showSide)
            {
                var side = BuildSide(view);
                if (side != null)
                {
                    Grid.SetColumn(side, 2);
                    content.Children.Add(side);
                }
                else
                {
                    Grid.SetColumnSpan(main, 3);
                }
            }
            SetProgress(view.ProgressAt(now), false);
        }

        public static LayoutMode LayoutFor(double width, double height)
        {
            if (width >= 660 && height >= 450)
                return LayoutMode.Large;
            return width >= 542 && height >= 248 ? LayoutMode.Medium : LayoutMode.Compact;
        }

        private FrameworkElement BuildMain(ScheduleView view, DateTime now)
        {
            if (view.Main == null)
            {
                var empty = Label("Нет уроков в расписании", 25, white, FontWeights.SemiBold);
                empty.VerticalAlignment = VerticalAlignment.Center;
                empty.TextWrapping = TextWrapping.Wrap;
                return empty;
            }

            var lesson = view.Main;
            var panel = new Grid { VerticalAlignment = VerticalAlignment.Center };
            var status = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            var signal = new Border
            {
                Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = accent,
                Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center
            };
            status.Children.Add(signal);
            status.Children.Add(Label(view.Phase == Phase.Lesson ? "Текущий урок" : "Следующий урок",
                13, accent, FontWeights.SemiBold));
            status.Children.Add(new TextBlock
            {
                Text = "·", Foreground = quiet, FontSize = 13, Margin = new Thickness(8, 0, 8, 0)
            });
            status.Children.Add(Label(Context(view, now), 13, secondary, FontWeights.Normal));
            AddRow(panel, status);

            double tileSize = mode == LayoutMode.Compact ? 47 : mode == LayoutMode.Medium ? 52 : 62;
            var subject = new Grid();
            subject.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(tileSize) });
            subject.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(11) });
            subject.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tile = new Border
            {
                Width = tileSize, Height = tileSize, CornerRadius = new CornerRadius(tileSize / 3.4),
                Background = Gradient("#47FFF5DF", "#16FFEDD9", "#18FFFFFF"),
                BorderThickness = new Thickness(1),
                BorderBrush = Gradient("#7FFFFAF0", "#1FFFFAF0", "#44FFF1DF"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = SubjectIcons.Create(lesson.Subject, tileSize * 0.49, accent)
            };
            subject.Children.Add(tile);
            var name = Label(lesson.Subject, mode == LayoutMode.Large ? 29 : 24, white, FontWeights.SemiBold);
            name.TextWrapping = TextWrapping.Wrap;
            name.LineHeight = mode == LayoutMode.Large ? 33 : 27;
            name.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            name.MaxHeight = name.LineHeight * 2 + 1;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.ToolTip = lesson.Subject;
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 2);
            subject.Children.Add(name);
            AddRow(panel, subject);

            var timing = new Grid { Margin = new Thickness(0, 9, 0, 9) };
            timing.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            timing.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var range = Label(Range(lesson), mode == LayoutMode.Large ? 31 : 25, white, FontWeights.SemiBold);
            timing.Children.Add(range);
            if (lesson.Room.Length > 0)
            {
                var room = RoomTag(lesson.Room);
                room.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(room, 1);
                timing.Children.Add(room);
            }
            AddRow(panel, timing);

            progressLabel = view.Phase == Phase.Break ? "Прогресс перемены" : "Прогресс урока";
            progressTrack = new Border
            {
                Height = 7, CornerRadius = new CornerRadius(4),
                Background = Paint("#45F3E2CB")
            };
            var fill = new Border
            {
                CornerRadius = new CornerRadius(4), Background = accent,
                RenderTransform = progress = new ScaleTransform(0, 1)
            };
            progressTrack.Child = fill;
            AddRow(panel, progressTrack);

            if (mode != LayoutMode.Compact)
                AddRow(panel, DayDots(view));
            return panel;
        }

        private FrameworkElement BuildSide(ScheduleView view)
        {
            var rows = new StackPanel();
            if (mode == LayoutMode.Large)
            {
                for (int i = 0; i < view.Day.Length; i++)
                {
                    bool current = i == view.Index && view.Phase == Phase.Lesson;
                    rows.Children.Add(SideRow(view.Day[i], current, i < view.Index));
                }
            }
            else
            {
                foreach (var lesson in view.Next)
                    rows.Children.Add(SideRow(lesson, false, false));
            }
            if (rows.Children.Count == 0)
                return null;

            var title = Label(mode == LayoutMode.Large ? "Расписание дня" : "Дальше",
                15, white, FontWeights.SemiBold);
            title.Margin = new Thickness(5, 0, 0, 7);
            FrameworkElement interior;
            if (mode == LayoutMode.Large && view.Day.Length > 7)
            {
                var list = new ScrollViewer
                {
                    Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                GlassControls.SetScrollbars(list);
                var dock = new DockPanel();
                DockPanel.SetDock(title, Dock.Top);
                dock.Children.Add(title);
                dock.Children.Add(list);
                interior = dock;
            }
            else
            {
                var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                center.Children.Add(title);
                center.Children.Add(rows);
                interior = center;
            }
            return new Border
            {
                CornerRadius = new CornerRadius(21),
                Background = Gradient("#31FFECD8", "#13FFE6CF", "#27FFFFFF"),
                BorderBrush = Gradient("#57FFF5DF", "#19FFFFFF", "#3BFFEBDA"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 9, 9, 9),
                Child = interior
            };
        }

        private FrameworkElement SideRow(Lesson lesson, bool current, bool done)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(27) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(SubjectIcons.Create(lesson.Subject, 16, accent));

            var name = Label(lesson.Subject, 13, done ? quiet : white,
                current ? FontWeights.SemiBold : FontWeights.Normal);
            name.TextWrapping = TextWrapping.Wrap;
            name.LineHeight = 16;
            name.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            name.MaxHeight = 33;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.ToolTip = lesson.Subject;
            name.Margin = new Thickness(1, 0, 5, 0);
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string time = mode == LayoutMode.Large ? Range(lesson) : Clock(lesson.Start);
            var timeLabel = Label(time, 12, current ? accent : secondary, FontWeights.SemiBold);
            timeLabel.HorizontalAlignment = HorizontalAlignment.Right;
            details.Children.Add(timeLabel);
            if (lesson.Room.Length > 0)
            {
                var room = Label(lesson.Room, 11, quiet, FontWeights.Normal);
                room.HorizontalAlignment = HorizontalAlignment.Right;
                room.MaxWidth = mode == LayoutMode.Large ? 98 : 75;
                room.TextTrimming = TextTrimming.CharacterEllipsis;
                room.ToolTip = lesson.Room;
                AutomationProperties.SetName(room, "Кабинет " + lesson.Room);
                details.Children.Add(room);
            }
            Grid.SetColumn(details, 2);
            row.Children.Add(details);
            return new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = current ? Paint("#32FFE2B8") : Brushes.Transparent,
                Padding = new Thickness(2, 1, 5, 1),
                MinHeight = mode == LayoutMode.Large ? 40 : 42,
                Child = row
            };
        }

        private Panel DayDots(ScheduleView view)
        {
            bool dense = view.Day.Length > 12;
            Panel dots = dense ? (Panel)new UniformGrid { Rows = 1 } : new StackPanel { Orientation = Orientation.Horizontal };
            dots.Margin = new Thickness(0, 13, 0, 0);
            for (int i = 0; i < view.Day.Length; i++)
            {
                bool current = i == view.Index && view.Phase == Phase.Lesson;
                bool done = i < view.Index;
                var dot = new Border
                {
                    Width = dense ? double.NaN : current ? 16 : 6, MaxWidth = current ? 16 : 6,
                    Height = 6, CornerRadius = new CornerRadius(3),
                    Margin = new Thickness(0, 0, dense ? 2 : 6, 0),
                    Background = current ? accent : Paint(done ? "#BDFFF1E2" : "#4BF8E2CD"),
                    ToolTip = view.Day[i].Slot + " • " + view.Day[i].Subject + " • " + Range(view.Day[i])
                };
                AutomationProperties.SetName(dot, view.Day[i].Subject +
                    (current ? ", текущий урок" : done ? ", завершён" : ", впереди"));
                dots.Children.Add(dot);
            }
            return dots;
        }

        public void SetProgress(double value, bool smooth)
        {
            if (progress == null)
                return;
            var previous = progress.ScaleX;
            if (progressPercent >= 0 && value == previous)
                return;
            progress.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            progress.ScaleX = value;
            if (animate && smooth && Math.Abs(value - previous) > 0 && Math.Abs(value - previous) < 0.08)
            {
                progress.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(previous, value, TimeSpan.FromMilliseconds(240))
                    { FillBehavior = FillBehavior.Stop });
            }
            int percent = (int)Math.Round(value * 100);
            if (percent != progressPercent)
            {
                AutomationProperties.SetName(progressTrack, progressLabel + " — " + percent + "%");
                progressPercent = percent;
            }
        }

        private Border RoomTag(string room)
        {
            var label = Label(room, 12, white, FontWeights.SemiBold);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.ToolTip = room;
            AutomationProperties.SetName(label, "Кабинет " + room);
            return new Border
            {
                Padding = new Thickness(7, 3, 7, 3),
                Background = Paint("#27FFF2DE"), BorderBrush = Paint("#36FFF1DB"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Child = label
            };
        }

        private static void AddRow(Grid grid, UIElement element)
        {
            Grid.SetRow(element, grid.RowDefinitions.Count);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(element);
        }

        private static string Context(ScheduleView view, DateTime now)
        {
            if (view.Phase == Phase.Break)
                return "Перемена";
            if (view.Main.Start.Date == now.Date)
                return "Сегодня";
            if (view.Main.Start.Date == now.Date.AddDays(1))
                return "Завтра";
            return Russian.TextInfo.ToTitleCase(view.Main.Start.ToString("dddd", Russian));
        }

        private static string Clock(DateTime time) { return time.ToString("HH:mm", CultureInfo.InvariantCulture); }
        private static string Range(Lesson lesson) { return Clock(lesson.Start) + "–" + Clock(lesson.End); }

        private static TextBlock Label(string text, double size, Brush color, FontWeight weight)
        {
            return new TextBlock
            {
                Text = text, FontSize = size, Foreground = color, FontWeight = weight,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static SolidColorBrush Paint(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static Brush Gradient(string light, string middle, string dark)
        {
            return Gradient((Color)ColorConverter.ConvertFromString(light), (Color)ColorConverter.ConvertFromString(middle),
                (Color)ColorConverter.ConvertFromString(dark));
        }

        internal static Brush Surface(GlassSettings appearance)
        {
            return Gradient(GlassColor("#EBA16C4C", "#EB515865", appearance, true),
                GlassColor("#EC65412F", "#EC303743", appearance, true),
                GlassColor("#F132221E", "#F11D222D", appearance, true));
        }

        internal static Brush Reflection(GlassSettings appearance)
        {
            var reflection = new RadialGradientBrush
            {
                Center = new Point(0.18, 0), GradientOrigin = new Point(0.18, 0),
                RadiusX = 0.44 + 0.40 * Unit(appearance.Blur), RadiusY = 0.54 + 0.40 * Unit(appearance.Blur)
            };
            Color glint = GlassColor("#33FFD0A1", "#2BD8E9FF", appearance, false);
            glint.A = (byte)(glint.A * Unit(appearance.Highlights) * 2);
            reflection.GradientStops.Add(new GradientStop(glint, 0));
            reflection.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 232, 199), 1));
            reflection.Freeze();
            return reflection;
        }

        internal static Color GlassColor(string amber, string clear, GlassSettings appearance, bool surface)
        {
            var color = (Color)ColorConverter.ConvertFromString(appearance.Clear ? clear : amber);
            Color tint;
            if (!appearance.Clear && TryTint(appearance.Tint, out tint))
            {
                color.R = Channel(color.R + (tint.R - 213) * 0.28);
                color.G = Channel(color.G + (tint.G - 139) * 0.28);
                color.B = Channel(color.B + (tint.B - 80) * 0.28);
            }
            if (surface)
                color.A = (byte)(color.A * (0.72 + 0.28 * Unit(appearance.Opacity)));
            return color;
        }

        internal static bool TryTint(string text, out Color color)
        {
            int rgb;
            color = Colors.Transparent;
            if (text == null || text.Length != 7 || text[0] != '#' ||
                !int.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
                return false;
            color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }

        private static double Unit(double value) { return double.IsNaN(value) ? 0.5 : Math.Max(0, Math.Min(value, 1)); }
        private static byte Channel(double value) { return (byte)Math.Max(0, Math.Min(value, 255)); }

        private static Brush Gradient(Color light, Color middle, Color dark)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0.08, 0), EndPoint = new Point(0.87, 1) };
            brush.GradientStops.Add(new GradientStop(light, 0));
            brush.GradientStops.Add(new GradientStop(middle, 0.49));
            brush.GradientStops.Add(new GradientStop(dark, 1));
            brush.Freeze();
            return brush;
        }
    }
}
