using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Island.Core;
using Island.Platform;
using Microsoft.Win32;

namespace Island.UI;

internal sealed partial class SettingsWindow
{
    internal void ShowTimely()
    {
        section = "timely";
        SelectPage(section, "Timely", "Первый урок в капсуле и расписание выбранного дня");
        var options = settings.Timely;
        var module = settings.For(Module.Timely);
        BuildTimelyPin(Group("Закрепление"), options);
        var source = Group("Расписание");
        Row(source, "Включить Timely", Switch(module.Enabled, v => { module.Enabled = v; changed(); }));
        Row(source, "Показывать в главном меню", Switch(!settings.HubDisabled.Contains(HubSection.Timely), v =>
        {
            settings.HubDisabled.Remove(HubSection.Timely);
            if (!v) settings.HubDisabled.Add(HubSection.Timely);
            changed();
        }));
        var path = new TextBox { Width = 245, Text = options.Path, ToolTip = TimelyProvider.DefaultProfile };
        void SavePath()
        {
            if (options.Path == path.Text.Trim()) return;
            options.Path = path.Text.Trim();
            changed();
        }
        path.LostKeyboardFocus += (_, _) => SavePath();
        path.KeyDown += (_, e) => { if (e.Key == Key.Enter) SavePath(); };
        Row(source, "Путь к файлу", Ui.Horizontal(path, Ui.Button("Обзор", () =>
        {
            var dialog = new OpenFileDialog { Filter = "Расписание Timely (*.json)|*.json", CheckFileExists = true };
            if (dialog.ShowDialog(this) != true) return;
            path.Text = dialog.FileName;
            SavePath();
        })), "Пустое поле включает автообнаружение профиля Timely и базового расписания.");
        Row(source, "Приоритет активности", Range(0, 100, module.Priority, "0", v => { module.Priority = (int)v; changed(); }, 1));

        var compact = Group("Компактная капсула");
        Row(compact, "Иконка предмета", Switch(options.Icon, v => Edit(() => options.Icon = v)));
        Row(compact, "Название предмета", Switch(options.Subject, v => Edit(() => options.Subject = v)));
        Row(compact, "Время урока", Switch(options.Time, v => Edit(() => options.Time = v)));
        Row(compact, "Кабинет", Switch(options.Room, v => Edit(() => options.Room = v)));
        void Edit(Action update)
        {
            update();
            var empty = !options.Icon && !options.Subject && !options.Time && !options.Room;
            options.Normalize();
            changed();
            if (empty) Dispatcher.BeginInvoke(ShowTimely);
        }

    }

    private void BuildTimelyPin(StackPanel pin, TimelySettings options)
    {
        var dayChoices = new[] { (-1, "Без закрепления") }
            .Concat(App.TimelyDays.Zip(App.TimelyDayNames, (day, name) => ((int)day, name)));
        var manual = Choice(dayChoices, options.PinnedDay is { } pinned ? (int)pinned : -1, v =>
        {
            options.PinnedDay = v < 0 ? null : (DayOfWeek)v;
            options.SuppressUntil = null;
            changed();
        }, 203);
        AutomationProperties.SetName(manual, "Закрепить вручную");
        var manualRow = new Grid { Margin = new(0, 6, 0, 6) };
        manualRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        manualRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        manualRow.Children.Add(new TextBlock
        {
            Text = "Закрепить вручную", FontWeight = FontWeights.SemiBold, Foreground = Ui.Ink,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0)
        });
        Ui.At(manualRow, manual, 0, 1);
        pin.Children.Add(manualRow);
        Row(pin, "Автоматически по дням", Switch(options.Automatic, v =>
        {
            options.Automatic = v;
            options.SuppressUntil = null;
            changed();
        }));
        var columns = new List<(Grid Grid, FrameworkElement Name, FrameworkElement Toggle, FrameworkElement Start, FrameworkElement Dash, FrameworkElement End)>();
        var pickers = new Dictionary<DayOfWeek, (TimePicker Start, TimePicker End, Action UpdateHint)>();
        TimelyInterval Interval(DayOfWeek day) => options.Intervals.GetValueOrDefault(day) ?? new();
        void Save()
        {
            options.SuppressUntil = null;
            changed();
        }
        void Format(bool narrow)
        {
            for (var i = 0; i < columns.Count; i++)
            {
                var (grid, name, toggle, start, dash, end) = columns[i];
                var header = i == 0;
                grid.ColumnDefinitions.Clear();
                grid.RowDefinitions.Clear();
                foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(45),
                    new GridLength(TimePicker.PickerWidth), new GridLength(20), new GridLength(TimePicker.PickerWidth) })
                    grid.ColumnDefinitions.Add(new() { Width = width });
                grid.RowDefinitions.Add(new() { Height = narrow && !header ? GridLength.Auto : new(1, GridUnitType.Star) });
                if (narrow && !header) grid.RowDefinitions.Add(new() { Height = new(38) });
                if (narrow && !header)
                {
                    Grid.SetColumnSpan(name, 4);
                    Grid.SetColumn(toggle, 4);
                    toggle.HorizontalAlignment = HorizontalAlignment.Right;
                    foreach (var input in new[] { start, dash, end }) Grid.SetRow(input, 1);
                    grid.MinHeight = 64;
                }
                else
                {
                    Grid.SetColumnSpan(name, 1);
                    Grid.SetColumn(toggle, 1);
                    toggle.HorizontalAlignment = HorizontalAlignment.Center;
                    foreach (var input in new[] { start, dash, end }) Grid.SetRow(input, 0);
                    grid.MinHeight = header ? 24 : 45;
                }
            }
        }
        var week = new StackPanel { Margin = new(0, 6, 0, 4) };
        pin.Children.Add(week);
        var headingStart = Ui.Text("Начало", 12, Ui.Muted, true);
        var headingEnd = Ui.Text("Конец", 12, Ui.Muted, true);
        headingStart.HorizontalAlignment = headingEnd.HorizontalAlignment = HorizontalAlignment.Center;
        AddRow(new TextBlock(), new TextBlock(), headingStart, new TextBlock(), headingEnd, false);

        for (var index = 0; index < App.TimelyDays.Length; index++)
        {
            var day = App.TimelyDays[index];
            var name = App.TimelyDayNames[index];
            var interval = Interval(day);
            var start = new TimePicker(interval.Start, name + " · Начало") { IsEnabled = interval.Enabled };
            var end = new TimePicker(interval.End, name + " · Конец") { IsEnabled = interval.Enabled };
            var label = Ui.Text(name, 13, bold: true);
            label.TextWrapping = TextWrapping.Wrap;
            var toggle = Switch(interval.Enabled, enabled =>
            {
                options.Intervals[day] = Interval(day) with { Enabled = enabled };
                start.IsEnabled = end.IsEnabled = enabled;
                UpdateHint();
                Save();
            });
            AutomationProperties.SetName(toggle, name + " · Автозакрепление");
            void UpdateHint()
            {
                var current = Interval(day);
                if (current.Enabled && current.Start == current.End)
                {
                    label.ToolTip = "Начало и конец совпадают. Закрепление в этот день не сработает.";
                    label.Foreground = Ui.Brush("#EDB9A5");
                }
                else { label.ToolTip = null; label.Foreground = Ui.Ink; }
            }
            start.ValueChanged += value => { options.Intervals[day] = Interval(day) with { Start = value }; UpdateHint(); Save(); };
            end.ValueChanged += value => { options.Intervals[day] = Interval(day) with { End = value }; UpdateHint(); Save(); };
            UpdateHint();
            var dash = Ui.Text("–", 13, Ui.Muted);
            dash.HorizontalAlignment = HorizontalAlignment.Center;
            AddRow(label, toggle, start, dash, end, true);
            pickers.Add(day, (start, end, UpdateHint));
        }

        void AddRow(FrameworkElement name, FrameworkElement toggle, FrameworkElement start, FrameworkElement dash, FrameworkElement end, bool line)
        {
            var grid = new Grid();
            foreach (var item in new[] { name, toggle, start, dash, end }) item.VerticalAlignment = VerticalAlignment.Center;
            Ui.At(grid, name, 0, 0); Ui.At(grid, toggle, 0, 1); Ui.At(grid, start, 0, 2);
            Ui.At(grid, dash, 0, 3); Ui.At(grid, end, 0, 4);
            columns.Add((grid, name, toggle, start, dash, end));
            week.Children.Add(new Border { Child = grid, BorderBrush = Ui.Resource("Stroke"), BorderThickness = new(0, line ? 1 : 0, 0, 0) });
        }
        bool? previous = null;
        week.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 400;
            if (previous == narrow) return;
            previous = narrow;
            Format(narrow);
        };
        Format(narrow: false);

        var sourceDay = App.TimelyDays.FirstOrDefault(day => Interval(day).Enabled, DayOfWeek.Monday);
        var quick = new WrapPanel { Margin = new(0, 8, 0, 5) };
        var source = Choice(App.TimelyDays.Zip(App.TimelyDayNames), sourceDay, day => sourceDay = day, 145);
        AutomationProperties.SetName(source, "День, из которого копируется интервал");
        source.ToolTip = "День, из которого копируется интервал";
        source.Margin = new(0, 0, 5, 5);
        quick.Children.Add(new TextBlock
        {
            Text = "Интервал из", Foreground = Ui.Muted, FontSize = 12,
            Margin = new(0, 8, 7, 0)
        });
        quick.Children.Add(source);
        void Copy(IEnumerable<DayOfWeek> days)
        {
            var original = Interval(sourceDay);
            foreach (var day in days.Where(day => day != sourceDay))
            {
                options.Intervals[day] = Interval(day) with { Start = original.Start, End = original.End };
                var fields = pickers[day];
                fields.Start.Value = original.Start;
                fields.End.Value = original.End;
                fields.UpdateHint();
            }
            Save();
        }
        Button QuickButton(string text, Action run)
        {
            var button = Ui.Button(text, run);
            button.Margin = new(0, 0, 5, 5); button.Padding = new(9, 5, 9, 5);
            return button;
        }
        var targets = new StackPanel { Visibility = Visibility.Collapsed };
        quick.Children.Add(QuickButton("На будни", () => Copy(App.TimelyDays.Take(5))));
        quick.Children.Add(QuickButton("На всю неделю", () => Copy(App.TimelyDays)));
        quick.Children.Add(QuickButton("Выбрать дни", () => targets.Visibility =
            targets.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible));
        pin.Children.Add(quick);
        var choices = new WrapPanel();
        var checks = App.TimelyDays.Zip(App.TimelyDayNames).Select(pair =>
        {
            var check = Switch(false, _ => { }, pair.Second);
            check.Margin = new(0, 2, 10, 3);
            choices.Children.Add(check);
            return (pair.First, Check: check);
        }).ToArray();
        targets.Children.Add(choices);
        targets.Children.Add(QuickButton("Скопировать на выбранные", () =>
        {
            Copy(checks.Where(entry => entry.Check.IsChecked == true).Select(entry => entry.First));
            targets.Visibility = Visibility.Collapsed;
        }));
        pin.Children.Add(targets);
    }
}
