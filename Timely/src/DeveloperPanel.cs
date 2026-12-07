using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Timely
{
    internal sealed class DeveloperPanel : Window
    {
        private readonly PreviewClock clock;
        private readonly Action changed;
        private readonly FrameworkElement surface;
        private readonly ComboBox day;
        private readonly TextBox hours;
        private readonly TextBox minutes;
        private readonly TextBlock inputError;
        private readonly Slider slider;
        private bool syncing;

        public DeveloperPanel(ScheduleEngine schedule, PreviewClock clock, Action changed)
            : this(() => schedule, clock, changed)
        { }

        public DeveloperPanel(Func<ScheduleEngine> schedule, PreviewClock clock, Action changed, GlassSettings appearance = null)
        {
            this.clock = clock;
            this.changed = changed;
            Title = "Timely — режим разработчика";
            Width = 388;
            MaxHeight = SystemParameters.WorkArea.Height;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(37, 31, 29));
            UseLayoutRounding = true;
            using (var markup = typeof(DeveloperPanel).Assembly.GetManifestResourceStream("Timely.DeveloperPanel.xaml"))
                Content = surface = (FrameworkElement)XamlReader.Load(markup);

            day = Control<ComboBox>("Day");
            hours = Control<TextBox>("Hours");
            minutes = Control<TextBox>("Minutes");
            inputError = Control<TextBlock>("InputError");
            slider = Control<Slider>("TimeSlider");
            var glass = new GlassControls(appearance ?? new GlassSettings());
            glass.Skin(day);
            glass.Skin(hours);
            glass.Skin(minutes);
            glass.Skin(slider);
            GlassControls.SetScrollbars(surface);
            foreach (var name in new[] { "SpeedOne", "SpeedTen", "SpeedSixty" })
                glass.Skin(Control<RadioButton>(name));
            day.ItemsSource = new[] { "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье" };
            Control<RadioButton>("SpeedOne").IsChecked = true;
            ShowTime(clock.Time, true);

            day.SelectionChanged += delegate
            {
                if (!syncing && day.SelectedIndex >= 0)
                    Seek(PreviewScenarios.AtDay(clock.Time, day.SelectedIndex));
            };
            slider.ValueChanged += delegate
            {
                if (!syncing)
                    Seek(clock.Time.Date.AddMinutes(slider.Value));
            };
            hours.TextChanged += EditTime;
            minutes.TextChanged += EditTime;

            foreach (PreviewPreset preset in Enum.GetValues(typeof(PreviewPreset)))
            {
                PreviewPreset selected = preset;
                Control<Button>(preset.ToString()).Click += delegate
                {
                    Seek(PreviewScenarios.AtPreset(schedule(), clock.Time, selected));
                };
            }

            Control<RadioButton>("SpeedOne").Checked += delegate { SetSpeed(1); };
            Control<RadioButton>("SpeedTen").Checked += delegate { SetSpeed(10); };
            Control<RadioButton>("SpeedSixty").Checked += delegate { SetSpeed(60); };
            var play = Control<Button>("Play");
            play.Click += delegate
            {
                clock.Toggle();
                play.Content = clock.Running ? "Пауза" : "Запустить";
                ShowTime(clock.Time, true);
                changed();
            };
            const string testLabel = "Разрешить тестовые уведомления";
            var noticeRow = new DockPanel();
            var testSwitch = glass.Switch(testLabel, clock.AllowTestNotices, enabled =>
            {
                clock.AllowTestNotices = enabled;
                changed();
            });
            DockPanel.SetDock(testSwitch, Dock.Right);
            noticeRow.Children.Add(testSwitch);
            noticeRow.Children.Add(TimelyUi.Label(testLabel, 13));
            Control<ContentControl>("TestNotices").Content = noticeRow;
            Control<Button>("ExitPreview").Click += delegate { Close(); };
        }

        public void ShowTime(DateTime time, bool syncInput)
        {
            syncing = true;
            day.SelectedIndex = PreviewScenarios.DayIndex(time);
            slider.Value = time.Hour * 60 + time.Minute;
            if (syncInput || (!hours.IsKeyboardFocusWithin && !minutes.IsKeyboardFocusWithin))
            {
                hours.Text = time.Hour.ToString("D2", CultureInfo.InvariantCulture);
                minutes.Text = time.Minute.ToString("D2", CultureInfo.InvariantCulture);
                inputError.Visibility = Visibility.Collapsed;
            }
            syncing = false;
        }

        private void EditTime(object sender, TextChangedEventArgs args)
        {
            if (syncing)
                return;
            int hour, minute;
            if (!ReadNumber(hours.Text, 23, out hour) || !ReadNumber(minutes.Text, 59, out minute))
            {
                inputError.Text = "Введите часы 00–23 и минуты 00–59";
                inputError.Visibility = Visibility.Visible;
                return;
            }
            clock.Time = clock.Time.Date.AddHours(hour).AddMinutes(minute);
            // Preserve the text and caret while typing.
            syncing = true;
            slider.Value = hour * 60 + minute;
            inputError.Visibility = Visibility.Collapsed;
            syncing = false;
            changed();
        }

        private static bool ReadNumber(string text, int maximum, out int value)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= maximum;
        }

        private void Seek(DateTime time)
        {
            clock.Time = time;
            ShowTime(time, true);
            changed();
        }

        private void SetSpeed(int speed)
        {
            clock.SetSpeed(speed);
            changed();
        }

        private T Control<T>(string name) where T : FrameworkElement
        {
            return (T)surface.FindName(name);
        }
    }
}
