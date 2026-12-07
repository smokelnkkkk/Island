namespace Island.Core;

internal abstract class ActivityProvider(Module module) : IActivityProvider
{
    public Module Module { get; } = module;
    public bool Available { get; protected set; }
    public event Action<Activity, bool>? Published;
    public event Action<Module, string>? Removed;
    protected void Publish(Activity item, bool start = true) => Published?.Invoke(item, start);
    protected void Remove(string id) => Removed?.Invoke(Module, id);
    public virtual void Execute(ActivityCommand command, string activityId, double value = 0) { }
    public virtual void Dispose() { Published = null; Removed = null; }
}

internal sealed class ClockProvider(TimeProvider time) : ActivityProvider(Module.Timer)
{
    public const string Id = "clock";
    private long started;
    private TimeSpan accumulated, duration;
    private Activity? last;
    private readonly List<TimeSpan> laps = [];
    public IReadOnlyList<TimeSpan> Laps => laps;
    public void Lap() { if (Active && Running && Stopwatch) { if (laps.Count == 100) laps.RemoveAt(0); laps.Add(Elapsed); StateChanged?.Invoke(); } }

    public bool Active { get; private set; }
    public bool Running { get; private set; }
    public bool Stopwatch { get; private set; }
    public TimeSpan Elapsed => accumulated + (Running ? time.GetElapsedTime(started) : TimeSpan.Zero);
    public TimeSpan? UntilCompletion => Active && Running && !Stopwatch ? duration - Elapsed : null;
    public TimeSpan Duration => duration;
    public event Action? StateChanged;

    public void Start(TimeSpan length, bool stopwatch)
    {
        if (!stopwatch && (length < TimeSpan.FromSeconds(1) || length > TimeSpan.FromHours(24))) return;
        Active = Running = true;
        laps.Clear();
        Stopwatch = stopwatch;
        duration = stopwatch ? TimeSpan.Zero : length;
        accumulated = TimeSpan.Zero;
        started = time.GetTimestamp();
        Tick(true);
        StateChanged?.Invoke();
    }

    public void Close()
    {
        if (!Active) return;
        Active = Running = false;
        laps.Clear();
        accumulated = TimeSpan.Zero;
        Remove(Id);
        last = null;
        StateChanged?.Invoke();
    }

    public override void Execute(ActivityCommand command, string activityId, double value = 0)
    {
        if (activityId != Id || !Active) return;
        Tick();
        if (!Active) return;
        switch (command)
        {
            case ActivityCommand.Cancel: Close(); return;
            case ActivityCommand.Lap: Lap(); return;
            case ActivityCommand.Toggle:
                if (Running) accumulated = Elapsed;
                else started = time.GetTimestamp();
                Running = !Running;
                break;
            case ActivityCommand.Reset:
                laps.Clear();
                accumulated = TimeSpan.Zero;
                Running = false;
                break;
            default: return;
        }
        Tick();
        StateChanged?.Invoke();
    }

    public void Tick(bool start = false)
    {
        if (!Active) return;
        var elapsed = Elapsed;
        if (!Stopwatch && elapsed >= duration)
        {
            Close();
            Publish(new(Module, "clock-done", "Время вышло", "Таймер", $"Таймер на {Format(duration.TotalSeconds)} завершён",
                Policy: EventPolicy.Temporary, CompletionSound: true));
            return;
        }
        var seconds = Stopwatch ? Math.Floor(elapsed.TotalSeconds) : Math.Ceiling((duration - elapsed).TotalSeconds);
        double? progress = Stopwatch ? null : Math.Clamp(1 - seconds / duration.TotalSeconds, 0, 1);
        var item = new Activity(Module, Id, Stopwatch ? "Секундомер" : "Таймер",
            Stopwatch ? "Прошло" : "Осталось", Format(seconds), progress, Running, Stopwatch: Stopwatch,
            Policy: EventPolicy.Persistent);
        if (start || last != item)
        {
            last = item;
            Publish(item, start);
        }
    }

    public static string Format(double value)
    {
        var seconds = (long)Math.Max(0, value);
        return seconds >= 3600 ? $"{seconds / 3600:00}:{seconds % 3600 / 60:00}:{seconds % 60:00}" : $"{seconds / 60:00}:{seconds % 60:00}";
    }

    public override void Dispose() { StateChanged = null; base.Dispose(); }
}

internal readonly record struct BatteryReading(bool Present, int Percent, bool OnAc, bool Charging);

internal sealed class BatteryState
{
    private BatteryReading? previous;
    private bool lowShown;

    public string? Observe(BatteryReading reading)
    {
        var before = previous;
        previous = reading.Present ? reading : null;
        if (!reading.Present) { lowShown = false; return null; }
        if (reading.OnAc || reading.Percent >= 20) lowShown = false;
        if (!reading.OnAc && reading.Percent <= 15 && !lowShown)
        {
            lowShown = true;
            return "Низкий заряд";
        }
        if (before is { } old && old.OnAc != reading.OnAc) return reading.OnAc ? "Питание подключено" : "Питание отключено";
        if (before is { } prior && prior.Charging != reading.Charging && reading.OnAc)
            return reading.Charging ? "Зарядка началась" : "Зарядка завершена";
        return null;
    }
}
