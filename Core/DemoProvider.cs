namespace Island.Core;

public sealed class DemoProvider : IActivityProvider
{
    private static readonly (string Title, string Artist)[] Tracks =
        [("After the Rain", "Aerial Forms"), ("Violet Hours", "Aerial Forms"), ("Soft Orbit", "Glass Gardens")];
    private double elapsed;
    private int track;

    public DemoProvider(Module module)
    {
        Module = module;
        Sample = Default();
    }

    public Module Module { get; }
    public bool Active { get; private set; }
    public bool AnimateProgress { get; private set; }
    public Activity Sample { get; private set; }
    public bool NeedsTicks => Active && (Sample.Running && Module is Module.Timer or Module.Music || AnimateProgress);
    public event Action<Activity, bool>? Published;
    public event Action<Module, string>? Removed;
    public event Action? Changed;

    private Activity Default()
    {
        var (title, subtitle, details, progress) = Module switch
        {
            Module.Music => (Tracks[0].Title, Tracks[0].Artist, "2:58", (double?).31),
            Module.Volume => ("Громкость", "Динамики", "Уровень звука", .64),
            Module.Downloads => ("Glass Studio.zip", "12,4 МБ/с", "842 МБ из 1,4 ГБ", .60),
            Module.Timer => ("Таймер", "Осталось", "05:00", 0),
            Module.Battery => ("Батарея", "От сети · зарядка", "До полной зарядки 28 мин", .78),
            Module.Notifications => ("Встреча в 15:30", "Календарь", "Обсуждение макетов · Переговорная 2", null),
            Module.Timely => ("Алгебра", "08:00–08:40 · 305", "", null),
            Module.Pc => ("Мониторинг ПК", "CPU 24% · GPU 41% · RAM 58%", "CPU 52 °C · GPU 61 °C", .24),
            Module.Weather => ("+18 °C", "Переменная облачность", "Сейчас +18° · 15:00 +20° · 18:00 +16°", null),
            Module.Usb => ("USB-накопитель", "Устройство подключено", "Съёмный накопитель · 64 ГБ", null),
            Module.Mouse => (MouseWire.DeviceName, "Осталось 10%", "Предупреждение о заряде", .10),
            Module.Bluetooth => ("HUAWEI FreeBuds 7i", "Подключено", "", null),
            _ => throw new ArgumentOutOfRangeException()
        };
        return new(Module, "demo", title, subtitle, details, progress, IsDemo: true,
            Earbuds: Module == Module.Bluetooth ? new(new(), new(76, 92, 64), EarbudEvent.Connected) : null);
    }

    public void Start() { Active = true; Notify(true); }

    public void Stop()
    {
        Active = false;
        AnimateProgress = false;
        Sample = Sample with { Running = false };
        Removed?.Invoke(Module, Sample.Id);
        Changed?.Invoke();
    }

    public void Reset()
    {
        Stop();
        elapsed = 0;
        track = 0;
        Sample = Default();
        Changed?.Invoke();
    }

    public void Edit(string title, string subtitle, string details, double? progress)
    {
        if (Module == Module.Timer && !Sample.Stopwatch && progress.HasValue) elapsed = progress.Value * 300;
        Sample = Sample with { Title = title, Subtitle = subtitle, Details = details, Progress = progress };
        Notify();
    }

    public void SetProgressSimulation(bool enabled)
    {
        var starting = enabled && !Active;
        AnimateProgress = enabled && Sample.Progress.HasValue && Module != Module.Timer;
        if (AnimateProgress) Active = true;
        Notify(starting);
    }

    public void Execute(ActivityCommand command, string activityId, double value = 0)
    {
        if (activityId != Sample.Id || !Active) return;
        switch (command)
        {
            case ActivityCommand.Toggle when Module is Module.Music or Module.Timer:
                if (Module == Module.Timer && !Sample.Stopwatch && elapsed >= 300) elapsed = 0;
                Sample = Sample with { Running = !Sample.Running };
                if (Module == Module.Timer) UpdateTimer();
                break;
            case ActivityCommand.Previous or ActivityCommand.Next when Module == Module.Music:
                track = (track + Tracks.Length + (command == ActivityCommand.Next ? 1 : -1)) % Tracks.Length;
                Sample = Sample with { Title = Tracks[track].Title, Subtitle = Tracks[track].Artist, Progress = 0 };
                break;
            case ActivityCommand.Mute when Module == Module.Volume:
                Sample = Sample with { Muted = !Sample.Muted };
                break;
            case ActivityCommand.SetLevel when Module is Module.Volume or Module.Music:
                Sample = Sample with { Progress = Math.Clamp(value, 0, 1), Muted = false };
                break;
            case ActivityCommand.ToggleStopwatch when Module == Module.Timer:
                elapsed = 0;
                Sample = Sample with { Stopwatch = !Sample.Stopwatch, Running = false };
                UpdateTimer();
                break;
            case ActivityCommand.Reset when Module == Module.Timer:
                elapsed = 0;
                Sample = Sample with { Running = false };
                UpdateTimer();
                break;
            default: return;
        }
        Notify();
    }

    public void Tick(double seconds)
    {
        if (!NeedsTicks) return;
        if (Module == Module.Timer)
        {
            elapsed += seconds;
            UpdateTimer();
        }
        else if (Sample.Progress is double progress)
        {
            var updated = Math.Min(1, progress + seconds * (AnimateProgress ? .06 : 1.0 / 178));
            Sample = Sample with { Progress = updated };
            if (updated == 1)
            {
                AnimateProgress = false;
                if (Module == Module.Music && Sample.Running) { Execute(ActivityCommand.Next, Sample.Id); return; }
            }
        }
        Notify();
    }

    private void UpdateTimer()
    {
        var seconds = Sample.Stopwatch ? Math.Floor(elapsed) : Math.Ceiling(Math.Max(0, 300 - elapsed));
        var span = TimeSpan.FromSeconds(seconds);
        Sample = Sample with
        {
            Title = Sample.Stopwatch ? "Секундомер" : "Таймер",
            Subtitle = Sample.Stopwatch ? "Прошло" : "Осталось",
            Details = $"{(int)span.TotalMinutes:00}:{span.Seconds:00}",
            Progress = Sample.Stopwatch ? null : Math.Clamp(elapsed / 300, 0, 1),
            Running = Sample.Running && (Sample.Stopwatch || elapsed < 300)
        };
    }

    private void Notify(bool start = false)
    {
        if (Active) Published?.Invoke(Sample, start);
        Changed?.Invoke();
    }

    public void Dispose() { Published = null; Removed = null; Changed = null; }
}
