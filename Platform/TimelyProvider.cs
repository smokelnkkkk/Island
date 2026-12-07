using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Island.Core;

namespace Island.Platform;

internal sealed class TimelyProvider : IActivityProvider
{
    public const string ActivityId = "first-lesson";
    private static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Timely");
    private static string DefaultSchedule => Path.Combine(DataDirectory, "schedule.json");
    public static string DefaultProfile => Path.Combine(DataDirectory, "profile.json");

    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer reload = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer boundary = new(DispatcherPriority.Background);
    private readonly Dictionary<string, (string Directory, FileSystemWatcher Watcher)> watchers = new(StringComparer.OrdinalIgnoreCase);
    private TimelySettings options = new();
    private Activity? current;
    private string[] sources = [];
    private int attempts, changeQueued;
    private int version;
    private bool loading, requested, disposed;

    public Module Module => Module.Timely;
    public TimelySchedule? Schedule { get; private set; }
    public string? Source { get; private set; }
    public DayOfWeek? PinnedDay => current?.LessonDay;
    public string Status { get; private set; } = "Чтение расписания…";
    public event Action? Changed;
    public event Action<Activity, bool>? Published;
    public event Action<Module, string>? Removed;

    public TimelyProvider(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        reload.Tick += ReloadTick;
        boundary.Tick += BoundaryTick;
    }

    public void Configure(TimelySettings settings)
    {
        options = settings;
        string[] paths;
        try
        {
            paths = string.IsNullOrWhiteSpace(settings.Path) ? [DefaultProfile, DefaultSchedule] :
                [Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.Path.Trim()))];
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            paths = [];
        }
        if (!paths.SequenceEqual(sources, StringComparer.OrdinalIgnoreCase) || paths.Length == 0 && version == 0)
        {
            sources = paths;
            version++;
            Schedule = null;
            Source = null;
            Status = paths.Length == 0 ? "Проверьте путь к расписанию в настройках" : "Чтение расписания…";
            BindWatchers();
            QueueRead();
            Changed?.Invoke();
        }
        RefreshPin();
    }

    private void BindWatchers()
    {
        foreach (var key in watchers.Keys.Except(sources, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            watchers[key].Watcher.Dispose();
            watchers.Remove(key);
        }
        foreach (var path in sources)
        {
            var directory = Path.GetDirectoryName(path);
            var child = Path.GetFileName(path);
            while (directory is not null && !Directory.Exists(directory))
            {
                child = Path.GetFileName(directory);
                directory = Path.GetDirectoryName(directory);
            }
            if (watchers.TryGetValue(path, out var previous))
            {
                if (previous.Directory == directory) continue;
                previous.Watcher.Dispose();
                watchers.Remove(path);
            }
            if (directory is null || string.IsNullOrEmpty(child)) continue;
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new(directory, child)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Changed += FileChanged;
                watcher.Created += FileChanged;
                watcher.Deleted += FileChanged;
                watcher.Renamed += FileChanged;
                watcher.Error += (sender, _) => dispatcher.BeginInvoke(() =>
                {
                    if (disposed || !watchers.TryGetValue(path, out var failed) || !ReferenceEquals(failed.Watcher, sender)) return;
                    failed.Watcher.Dispose();
                    watchers.Remove(path);
                    QueueRead();
                }, DispatcherPriority.Background);
                watcher.EnableRaisingEvents = true;
                watchers.Add(path, (directory, watcher));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { watcher?.Dispose(); }
        }
    }

    private void FileChanged(object? sender, FileSystemEventArgs? args)
    {
        if (Interlocked.Exchange(ref changeQueued, 1) != 0) return;
        dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref changeQueued, 0);
            if (!disposed) QueueRead();
        }, DispatcherPriority.Background);
    }

    private void QueueRead()
    {
        attempts = 0;
        reload.Stop();
        reload.Start();
    }

    private async void ReloadTick(object? sender, EventArgs args)
    {
        reload.Stop();
        if (loading) { requested = true; return; }
        loading = true;
        var expected = version;
        var paths = sources;
        var automatic = string.IsNullOrWhiteSpace(options.Path);
        try
        {
            var (schedule, source, status) = await Task.Run(() => Read(paths, automatic));
            if (disposed || expected != version) return;
            BindWatchers();
            if (schedule is null && paths.Length > 0 && ++attempts < 3)
            {
                reload.Start();
                return;
            }
            Schedule = schedule;
            Source = source;
            Status = status;
            RefreshPin();
            Changed?.Invoke();
        }
        finally
        {
            loading = false;
            if (requested && !disposed)
            {
                requested = false;
                QueueRead();
            }
        }
    }

    private static (TimelySchedule? Schedule, string? Source, string Status) Read(string[] paths, bool automatic)
    {
        foreach (var path in paths)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return (TimelySchedule.Read(file), path, "");
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidDataException or JsonException or ArgumentException or NotSupportedException)
            { return (null, path, "Расписание Timely недоступно или содержит ошибку"); }
        }
        if (automatic && paths.Length > 0) return (TimelySchedule.Empty, null, "");
        return (null, null, paths.Length == 0 ? "Проверьте путь к расписанию в настройках" : "Файл расписания Timely не найден");
    }

    private void BoundaryTick(object? sender, EventArgs args) => RefreshPin();

    public void RefreshPin()
    {
        boundary.Stop();
        var now = DateTime.Now;
        var (day, next) = Schedule?.Pin(options, now) ?? (null, null);
        if (next is { } when)
        {
            boundary.Interval = TimeSpan.FromMilliseconds(Math.Max(50, (when - now).TotalMilliseconds));
            boundary.Start();
        }
        Activity? item = null;
        if (day is { } active && Schedule?.First(active) is { } first)
        {
            var subtitle = string.Join(" · ", new[] { options.Time ? first.Hours : "", options.Room ? first.Room : "" }
                .Where(x => x.Length > 0));
            item = new(Module, ActivityId, options.Subject ? first.Subject : "", subtitle, "",
                Policy: EventPolicy.Persistent, Lesson: first, LessonDay: active, LessonIcon: options.Icon);
        }
        if (item == current) return;
        var previous = current;
        current = item;
        if (item is not null) Published?.Invoke(item, previous is null);
        else if (previous is not null) Removed?.Invoke(Module, ActivityId);
    }

    public void Execute(ActivityCommand command, string activityId, double value = 0) { }

    public void Dispose()
    {
        disposed = true;
        reload.Stop();
        boundary.Stop();
        reload.Tick -= ReloadTick;
        boundary.Tick -= BoundaryTick;
        foreach (var watcher in watchers.Values) watcher.Watcher.Dispose();
        watchers.Clear();
    }
}
