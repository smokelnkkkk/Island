using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;
using Island.Core;

namespace Island.Platform;

internal sealed class WeatherProvider : ActivityProvider
{
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string cache;
    private readonly DispatcherTimer timer;
    private IslandSettings settings = new();
    private WeatherPlace? place;
    private CancellationTokenSource? active;
    private bool opened, disposed, published;
    private DateTimeOffset lastAttempt;
    public WeatherData? Data { get; private set; }
    public string? Status { get; private set; }
    public event Action? Changed;

    public WeatherProvider(string folder) : base(Module.Weather)
    {
        cache = Path.Combine(folder, "weather.json");
        timer = new(DispatcherPriority.Background);
        timer.Tick += (_, _) => { timer.Stop(); _ = Refresh(); };
    }

    public void Configure(IslandSettings value, bool visible)
    {
        settings = value;
        opened = visible;
        if (place != value.WeatherPlace)
        {
            active?.Cancel(); active = null;
            place = value.WeatherPlace; lastAttempt = default; Data = ReadCache();
            Status = Data is null ? null : "Из кэша";
        }
        if (!Needed) { timer.Stop(); active?.Cancel(); active = null; }
        SyncActivity();
        Schedule();
    }

    private bool Needed => !disposed && settings.For(Module.Weather).Enabled && place is not null && (opened || settings.WeatherPinned);
    public static async Task<WeatherPlace[]> Search(string query, CancellationToken token)
    {
        using var root = await Get("https://geocoding-api.open-meteo.com/v1/search?count=12&language=ru&name=" + Uri.EscapeDataString(query), token);
        return WeatherData.Places(root.RootElement);
    }

    public async Task Refresh(bool force = false)
    {
        if (disposed || !settings.For(Module.Weather).Enabled || place is not { } target || active is not null || (!force && !Needed)) return;
        using var request = new CancellationTokenSource();
        active = request;
        lastAttempt = DateTimeOffset.UtcNow;
        Status = "Обновление…";
        Changed?.Invoke();
        try
        {
            var fresh = await Forecast(target, request.Token);
            if (active != request) return;
            Data = fresh;
            Status = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                File.WriteAllText(cache + ".tmp", JsonSerializer.Serialize(fresh));
                File.Move(cache + ".tmp", cache, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            if (active == request) Status = Data is null ? "Данные недоступны" : "Сеть недоступна · из кэша";
        }
        finally
        {
            if (active == request) { active = null; SyncActivity(); Schedule(); Changed?.Invoke(); }
        }
    }

    internal static async Task<WeatherData> Forecast(WeatherPlace place, CancellationToken token)
    {
        var coordinates = FormattableString.Invariant($"latitude={place.Latitude}&longitude={place.Longitude}");
        using var root = await Get("https://api.open-meteo.com/v1/forecast?" + coordinates +
            "&timezone=auto&forecast_days=2&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code" +
            "&hourly=temperature_2m,precipitation_probability,weather_code&daily=temperature_2m_min,temperature_2m_max", token);
        return WeatherData.Parse(place, root.RootElement, DateTimeOffset.UtcNow);
    }

    private void Schedule()
    {
        timer.Stop();
        if (!Needed || active is not null) return;
        var reference = Data?.Fetched > lastAttempt ? Data.Fetched : lastAttempt;
        var delay = reference.AddMinutes(settings.WeatherMinutes) - DateTimeOffset.UtcNow;
        timer.Interval = delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(20);
        timer.Start();
    }

    private void SyncActivity()
    {
        if (settings.WeatherPinned && settings.For(Module.Weather).Enabled && Data is { } data)
        {
            var item = new Activity(Module, "weather", WeatherData.Degrees(data.Temperature, settings.WeatherFahrenheit), data.Place.Name,
                $"{WeatherData.Condition(data.Code)} · {data.Fetched.ToLocalTime():HH:mm}" + (Status is not null ? " · из кэша" : ""),
                Policy: EventPolicy.Persistent, WeatherCode: data.Code);
            var start = !published; published = true; Publish(item, start);
        }
        else if (published) { published = false; Remove("weather"); }
    }

    private WeatherData? ReadCache()
    {
        try
        {
            if (place is null || !File.Exists(cache)) return null;
            var data = JsonSerializer.Deserialize<WeatherData>(File.ReadAllText(cache));
            return data?.Place == place ? data : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static async Task<JsonDocument> Get(string url, CancellationToken token)
    {
        using var stream = await http.GetStreamAsync(url, token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
    }

    public override void Dispose() { disposed = true; timer.Stop(); active?.Cancel(); active = null; base.Dispose(); }
}
