namespace Island.Core;

public enum Module { Music, Volume, Downloads, Timer, Battery, Notifications, Timely, Pc, Weather, Usb, Mouse, Bluetooth }
public enum EventPolicy { Persistent, Temporary }
public enum ActivityCommand { Toggle, Previous, Next, Mute, SetLevel, Reset, ToggleStopwatch, Cancel, Lap, OpenSection }
[Flags]
public enum ActivityControls { None = 0, Toggle = 1, Previous = 2, Next = 4, Seek = 8, All = 15 }

public sealed record ModuleInfo(string Name, string Symbol, string Color, int Priority, EventPolicy Policy, bool CanPair = true);

public static class Modules
{
    public static readonly IReadOnlyDictionary<Module, ModuleInfo> All = new Dictionary<Module, ModuleInfo>
    {
        [Module.Music] = new("Музыка", "\uE8D6", "#F89BB1", 55, EventPolicy.Persistent),
        [Module.Volume] = new("Громкость", "\uE767", "#A9B7FF", 85, EventPolicy.Temporary),
        [Module.Downloads] = new("Загрузки", "\uE896", "#91BBFF", 45, EventPolicy.Persistent),
        [Module.Timer] = new("Таймер", "\uE916", "#F6CB83", 65, EventPolicy.Persistent),
        [Module.Battery] = new("Батарея", "\uE850", "#9CE5BA", 70, EventPolicy.Temporary),
        [Module.Notifications] = new("Уведомления", "\uEA8F", "#C2AEFF", 95, EventPolicy.Temporary),
        [Module.Timely] = new("Timely", "\uE787", "#C0DE9B", 60, EventPolicy.Persistent),
        [Module.Pc] = new("Мониторинг ПК", "\uE9D9", "#91DAD1", 10, EventPolicy.Persistent),
        [Module.Weather] = new("Погода", "\uE706", "#9EDBFF", 25, EventPolicy.Persistent),
        [Module.Usb] = new("USB", "\uE88E", "#B6D7FF", 80, EventPolicy.Temporary),
        [Module.Mouse] = new("MouseBattery", "", "#ADE6CC", 82, EventPolicy.Temporary),
        [Module.Bluetooth] = new("Bluetooth", "", "#9BC7FF", 50, EventPolicy.Temporary)
    };

    public static bool Compatible(Activity first, Activity second) => first.Module != second.Module &&
        first.CanPair && second.CanPair && Modules.All[first.Module].CanPair && Modules.All[second.Module].CanPair;
}

public sealed record Activity(Module Module, string Id, string Title, string Subtitle, string Details,
    double? Progress = null, bool Running = false, bool Muted = false, bool Stopwatch = false,
    bool IsDemo = false, bool CanPair = true, EventPolicy? Policy = null, byte[]? Artwork = null,
    ActivityControls Controls = ActivityControls.All, string? Symbol = null, bool CompletionSound = false, int? WeatherCode = null,
    TimelyLesson? Lesson = null, DayOfWeek? LessonDay = null, bool LessonIcon = true, PcCompact? Pc = null, int? PriorityOverride = null, int? SecondsOverride = null,
    bool? SoundOverride = null, EarbudCard? Earbuds = null)
{
    public (Module Module, string Id) Key => (Module, Id);
}

public interface IActivityProvider : IDisposable
{
    Module Module { get; }
    event Action<Activity, bool>? Published;
    event Action<Module, string>? Removed;
    void Execute(ActivityCommand command, string activityId, double value = 0);
}

public sealed record ActivityView(Activity? Primary, Activity? Secondary, bool Transient);

public sealed class ActivityManager(IslandSettings settings, TimeProvider time)
{
    private sealed record Entry(Activity Activity, long Sequence);
    private const int QueueLimit = 32;
    private readonly Dictionary<(Module, string), Entry> persistent = [];
    private readonly Dictionary<(Module, string), Entry> pending = [];
    private Entry? temporary;
    private long nextSequence;
    private long started;

    public ActivityView View { get; private set; } = new(null, null, false);
    public event Action<ActivityView>? Changed;
    public int PendingCount => pending.Count;
    public bool Contains(Activity item) => temporary?.Activity.Key == item.Key ||
        pending.ContainsKey(item.Key) || persistent.ContainsKey(item.Key);
    public TimeSpan? Remaining => temporary is null ? null :
        TimeSpan.FromSeconds(temporary.Activity.SecondsOverride ?? settings.For(temporary.Activity.Module).Seconds) - time.GetElapsedTime(started);

    public void Publish(Activity item) => PublishBatch([item]);

    public void Update(Activity item)
    {
        Expire();
        if (persistent.TryGetValue(item.Key, out var current)) persistent[item.Key] = current with { Activity = item };
        if (pending.TryGetValue(item.Key, out var queued)) pending[item.Key] = queued with { Activity = item };
        if (temporary is { } currentTemporary && currentTemporary.Activity.Key == item.Key)
            temporary = currentTemporary with { Activity = item };
        Advance();
    }

    public void PublishBatch(IEnumerable<Activity> items)
    {
        Expire();
        foreach (var item in items)
        {
            if (!settings.For(item.Module).Enabled) continue;
            if (PolicyOf(item) == EventPolicy.Persistent)
            {
                persistent[item.Key] = persistent.TryGetValue(item.Key, out var previous)
                    ? previous with { Activity = item } : new(item, nextSequence++);
            }
            else if (temporary is { } currentTemporary && currentTemporary.Activity.Key == item.Key)
            {
                temporary = currentTemporary with { Activity = item };
            }
            else if (pending.TryGetValue(item.Key, out var queued))
            {
                pending[item.Key] = queued with { Activity = item };
            }
            else
            {
                pending.Add(item.Key, new(item, nextSequence++));
                if (pending.Count > QueueLimit) pending.Remove(Ordered(pending.Values).Last().Activity.Key);
            }
        }
        Advance();
    }

    public void Remove(Module module, string id)
    {
        var key = (module, id);
        persistent.Remove(key);
        pending.Remove(key);
        if (temporary?.Activity.Key == key) temporary = null;
        Advance();
    }

    public void RemoveWhere(Predicate<Activity> match)
    {
        foreach (var entry in persistent.Values.Where(x => match(x.Activity)).ToArray()) persistent.Remove(entry.Activity.Key);
        foreach (var entry in pending.Values.Where(x => match(x.Activity)).ToArray()) pending.Remove(entry.Activity.Key);
        if (temporary is { } current && match(current.Activity)) temporary = null;
        Advance();
    }

    public void RefreshSettings(IslandSettings? replacement = null)
    {
        if (replacement is not null) settings = replacement;
        var entries = persistent.Values.Concat(pending.Values).Append(temporary).OfType<Entry>()
            .OrderBy(x => x.Sequence).ToArray();
        foreach (var entry in entries)
        {
            var item = entry.Activity;
            var configuration = settings.For(item.Module);
            if (!configuration.Enabled)
            {
                persistent.Remove(item.Key);
                pending.Remove(item.Key);
                if (temporary?.Activity.Key == item.Key) temporary = null;
            }
            else if (PolicyOf(item) == EventPolicy.Persistent)
            {
                if (pending.Remove(item.Key)) persistent[item.Key] = entry;
                if (temporary?.Activity.Key == item.Key)
                {
                    persistent[item.Key] = entry;
                    temporary = null;
                }
            }
            else if (persistent.Remove(item.Key)) pending[item.Key] = entry;
        }
        foreach (var overflow in Ordered(pending.Values).Skip(QueueLimit).ToArray()) pending.Remove(overflow.Activity.Key);
        Advance();
    }

    private bool hideRealMusic;

    public void SetMusicHidden(bool hidden)
    {
        if (hideRealMusic == hidden) return;
        hideRealMusic = hidden;
        Advance();
    }

    public void Advance()
    {
        Expire();
        if (temporary is null && pending.Count > 0)
        {
            temporary = Ordered(pending.Values).First();
            pending.Remove(temporary.Activity.Key);
            started = time.GetTimestamp();
        }

        var continuing = Ordered(persistent.Values).Select(e => e.Activity)
            .Where(item => !hideRealMusic || item.Module != Module.Music || item.IsDemo).ToArray();
        var primary = temporary?.Activity ?? continuing.FirstOrDefault();
        var secondary = temporary is not null || !settings.PairActivities || primary is null ? null :
            continuing.FirstOrDefault(a => Modules.Compatible(primary, a));
        SetView(new(primary, secondary, temporary is not null));
    }

    public void Clear()
    {
        persistent.Clear();
        pending.Clear();
        temporary = null;
        Advance();
    }

    private IOrderedEnumerable<Entry> Ordered(IEnumerable<Entry> entries) => entries
        .OrderByDescending(entry => entry.Activity.PriorityOverride ?? settings.For(entry.Activity.Module).Priority).ThenBy(entry => entry.Sequence);

    private EventPolicy PolicyOf(Activity item) => item.Policy ?? settings.For(item.Module).Policy;

    private void Expire()
    {
        if (Remaining is { Ticks: <= 0 }) temporary = null;
    }

    private void SetView(ActivityView view)
    {
        if (View == view) return;
        View = view;
        Changed?.Invoke(view);
    }
}
