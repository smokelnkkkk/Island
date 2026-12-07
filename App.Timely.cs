using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Island.Core;
using Island.Platform;
using Island.UI;
using Microsoft.Win32;

namespace Island;

public partial class App
{
    private TimelyProvider? timely;
    private DayOfWeek timelyDay;
    private bool timelyDemoPage;
    internal static readonly DayOfWeek[] TimelyDays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];
    internal static readonly string[] TimelyDayNames = ["Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"];

    private void ConfigureTimely()
    {
        if (!TimelyAvailable || !settings.For(Module.Timely).Enabled)
        {
            StopTimely();
            if (hubShown && hubPage == HubSection.Timely) OpenHub();
            return;
        }
        if (timely is null)
        {
            timely = new(Dispatcher);
            Register(timely);
            timely.Changed += TimelyChanged;
            SystemEvents.TimeChanged += TimelyClockChanged;
        }
        timely.Configure(settings.Timely);
    }

    private void TimelyClockChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => timely?.RefreshPin());

    private void TimelyChanged()
    {
        if (hubShown && hubPage == HubSection.Timely && !timelyDemoPage) DrawTimely();
    }

    private void StopTimely()
    {
        if (timely is null) return;
        SystemEvents.TimeChanged -= TimelyClockChanged;
        timely.Changed -= TimelyChanged;
        timely.Dispose();
        timely = null;
        if (!quitting) Removed(Module.Timely, TimelyProvider.ActivityId);
    }

    private void OpenTimely(DayOfWeek day, bool demo = false) => OpenHub(HubSection.Timely, day, demo);

    private void DrawTimely()
    {
        if (hubBody is not { } body) return;
        body.Children.Clear();

        var weekdays = new UniformGrid { Rows = 1, Columns = 7, Margin = new(0, 0, 0, 8) };
        var labels = new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };
        for (var index = 0; index < TimelyDays.Length; index++)
        {
            var day = TimelyDays[index];
            var button = Ui.Button(labels[index], () => { timelyDay = day; DrawTimely(); }, day == timelyDay);
            button.Padding = new(2, 5, 2, 5);
            button.MinWidth = 0;
            button.Margin = new(0, 0, index == 6 ? 0 : 3, 0);
            button.ToolTip = TimelyDayNames[index];
            System.Windows.Automation.AutomationProperties.SetName(button, TimelyDayNames[index]);
            weekdays.Children.Add(button);
        }
        body.Children.Add(weekdays);

        var controls = Ui.Horizontal(Ui.Button("Сегодня", () => { timelyDay = DateTime.Today.DayOfWeek; DrawTimely(); }));
        var lessons = timelyDemoPage ? TimelyDemo(timelyDay) : timely?.Schedule?.Day(timelyDay);
        if (!timelyDemoPage && (lessons is { Count: > 0 } || settings.Timely.PinnedDay == timelyDay))
        {
            var pinned = timely?.PinnedDay == timelyDay || settings.Timely.PinnedDay == timelyDay;
            controls.Children.Add(ToolButton(Glyph.Pin, pinned ? "Открепить" : "Закрепить", () => ToggleTimelyPin(pinned), showLabel: true));
        }
        controls.Margin = new(0, 0, 0, 8);
        body.Children.Add(controls);

        if (timelyDemoPage) body.Children.Add(Ui.Text("Демо · расписание для проверки", 12, Ui.Accent, true));
        if (lessons is null || lessons.Count == 0)
        {
            var hint = Ui.Text(lessons is null ? timely?.Status ?? "Расписание недоступно" : "В этот день уроков нет", 13, Ui.Muted);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new(0, 6, 0, 4);
            body.Children.Add(hint);
        }
        else
        {
            foreach (var lesson in lessons) body.Children.Add(LessonRow(lesson));
        }
        RefreshHubSize();
    }

    private void ToggleTimelyPin(bool pinned)
    {
        if (timely?.Schedule is not { } schedule) return;
        var options = settings.Timely;
        options.SuppressUntil = null;
        options.PinnedDay = pinned ? null : timelyDay;
        if (pinned)
        {
            var (automatic, next) = schedule.Pin(options, DateTime.Now);
            if (automatic == timelyDay) options.SuppressUntil = next;
        }
        ApplySettings();
        if (diagnosticMode) timely.RefreshPin();
        DrawTimely();
    }

    private static FrameworkElement LessonRow(TimelyLesson lesson)
    {
        var row = new Grid { Margin = new(8, 4, 8, 4) };
        row.ColumnDefinitions.Add(new() { Width = new(21) });
        row.ColumnDefinitions.Add(new() { Width = new(25) });
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var slot = Ui.Text(lesson.Slot.ToString(), 12, Ui.Muted);
        slot.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(slot);
        Ui.At(row, TimelyIcons.Icon(lesson.Subject, 17, Ui.Brush("#C0DE9B")), 0, 1);
        var subject = Ui.Text(lesson.Subject, 13, bold: true);
        subject.TextWrapping = TextWrapping.Wrap;
        var subtitle = Ui.Text(string.Join("  ·  ", new[] { lesson.Hours, lesson.Room }.Where(s => s.Length > 0)), 11, Ui.Muted);
        Ui.At(row, new StackPanel { Children = { subject, subtitle } }, 0, 2);
        return new Border
        {
            Background = Ui.Brush("#183E5872"), CornerRadius = new(11), Margin = new(0, 0, 0, 3), Child = row
        };
    }

    private static IReadOnlyList<TimelyLesson> TimelyDemo(DayOfWeek day) => day is DayOfWeek.Saturday or DayOfWeek.Sunday ? [] :
        [new(1, "Алгебра", "305", new(8, 0), new(8, 40)), new(2, "История", "106", new(8, 50), new(9, 30))];
}
