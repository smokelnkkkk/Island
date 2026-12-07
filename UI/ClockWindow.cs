using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Island.Core;

namespace Island.UI;

internal sealed class ClockWindow : ControlWindow
{
    private readonly ClockProvider clock;
    private readonly Func<bool> enabled;
    private readonly Action openSettings;
    private bool stopwatch;
    private TextBlock? display;
    private Button? toggle, reset, close;
    private TextBox? minutes, seconds;
    private string minuteInput = "5", secondInput = "00";

    public ClockWindow(ClockProvider clock, Func<bool> enabled, Action openSettings) : base("Таймер и секундомер")
    {
        this.clock = clock;
        this.enabled = enabled;
        this.openSettings = openSettings;
        stopwatch = clock.Active && clock.Stopwatch;
        Width = 740;
        Height = 470;
        AddNav("timer", "\uE916", "Таймер", () => { stopwatch = false; Build(); });
        AddNav("stopwatch", "\uE9F5", "Секундомер", () => { stopwatch = true; Build(); });
        Build();
    }

    private void Build()
    {
        SelectPage(stopwatch ? "stopwatch" : "timer", stopwatch ? "Секундомер" : "Таймер");
        var face = Group();
        display = Ui.Text("", 54, bold: true);
        display.Margin = new(0, 10, 0, 12);
        display.HorizontalAlignment = HorizontalAlignment.Center;
        face.Children.Add(display);
        if (!stopwatch)
        {
            minutes = new TextBox { Width = 58, MaxLength = 4, Text = minuteInput, Margin = new(0, 0, 7, 0) };
            seconds = new TextBox { Width = 58, MaxLength = 2, Text = secondInput, Margin = new(8, 0, 7, 0) };
            System.Windows.Automation.AutomationProperties.SetName(minutes, "Минуты");
            System.Windows.Automation.AutomationProperties.SetName(seconds, "Секунды");
            minutes.TextChanged += (_, _) => { minuteInput = minutes.Text; Refresh(); };
            seconds.TextChanged += (_, _) => { secondInput = seconds.Text; Refresh(); };
            Row(face, "Длительность", Ui.Horizontal(minutes, Ui.Text("мин"), seconds, Ui.Text("с")));
        }
        var actions = Group();
        toggle = Ui.Button("Запустить", Toggle, true);
        reset = Ui.Button("Сбросить", () => clock.Execute(ActivityCommand.Reset, ClockProvider.Id));
        close = Ui.Button("Завершить", clock.Close);
        reset.Margin = close.Margin = new(7, 0, 0, 0);
        Row(actions, "Управление", Ui.Horizontal(toggle, reset, close));
        actions.Children.Add(Ui.Button("Открыть настройки", openSettings));
        Refresh();
    }

    public void Refresh()
    {
        if (display is null || toggle is null || reset is null || close is null) return;
        var same = clock.Active && stopwatch == clock.Stopwatch;
        var allowed = enabled();
        var valid = stopwatch || TryDuration(out _);
        double remaining = 0;
        if (same) remaining = stopwatch ? Math.Floor(clock.Elapsed.TotalSeconds) : Math.Ceiling((clock.Duration - clock.Elapsed).TotalSeconds);
        else if (!stopwatch && TryDuration(out var selected)) remaining = selected.TotalSeconds;
        var formatted = ClockProvider.Format(remaining);
        if (display.Text != formatted) display.Text = formatted;
        toggle.Content = same ? clock.Running ? "Пауза" : "Продолжить" : "Запустить";
        toggle.IsEnabled = allowed && (same || valid);
        reset.IsEnabled = close.IsEnabled = allowed && same;
        if (minutes is not null && seconds is not null) minutes.IsEnabled = seconds.IsEnabled = allowed && !same;
        Status.Text = !allowed ? "Модуль таймера отключён в настройках" : !same && !valid ? "Введите время от 1 секунды до 24 часов" :
            same && clock.Running ? "Идёт отсчёт" : same ? "Отсчёт остановлен" : "Можно начать отсчёт";
    }

    private void Toggle()
    {
        if (!enabled()) return;
        if (clock.Active && clock.Stopwatch == stopwatch) clock.Execute(ActivityCommand.Toggle, ClockProvider.Id);
        else if (stopwatch) clock.Start(TimeSpan.Zero, true);
        else if (TryDuration(out var duration)) clock.Start(duration, false);
    }

    private bool TryDuration(out TimeSpan duration)
    {
        duration = default;
        if (!int.TryParse(minuteInput, NumberStyles.None, CultureInfo.InvariantCulture, out var min) || min > 1440 ||
            !int.TryParse(secondInput, NumberStyles.None, CultureInfo.InvariantCulture, out var sec) || sec > 59) return false;
        var total = min * 60 + sec;
        if (total is < 1 or > 86400) return false;
        duration = TimeSpan.FromSeconds(total);
        return true;
    }
}
