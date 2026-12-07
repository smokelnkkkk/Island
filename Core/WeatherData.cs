using System.Globalization;
using System.Text.Json;

namespace Island.Core;

public sealed record WeatherPlace(string Name, string Region, string Country, double Latitude, double Longitude)
{
    public string Label => string.Join(", ", new[] { Name, Region, Country }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
}

internal sealed record WeatherHour(string Time, double Temperature, int? Rain, int? Code);
internal sealed record WeatherData(WeatherPlace Place, DateTimeOffset Fetched, double Temperature, double Feels,
    int Humidity, double Wind, int Code, double? Minimum, double? Maximum, WeatherHour[] Hours)
{
    public static WeatherPlace[] Places(JsonElement root) => root.TryGetProperty("results", out var results)
        ? results.EnumerateArray().Select(p => new WeatherPlace(Text(p, "name"), Text(p, "admin1"), Text(p, "country"),
            p.GetProperty("latitude").GetDouble(), p.GetProperty("longitude").GetDouble())).ToArray() : [];

    public static WeatherData Parse(WeatherPlace place, JsonElement root, DateTimeOffset fetched)
    {
        var current = root.GetProperty("current");
        var now = Text(current, "time");
        var hourly = root.GetProperty("hourly");
        var times = hourly.GetProperty("time");
        var hours = new List<WeatherHour>();
        for (var index = 0; index < times.GetArrayLength() && hours.Count < 6; index++)
        {
            var time = times[index].GetString() ?? "";
            if (string.CompareOrdinal(time, now) <= 0 || Number(hourly, "temperature_2m", index) is not double temperature) continue;
            hours.Add(new(time, temperature, (int?)Number(hourly, "precipitation_probability", index), (int?)Number(hourly, "weather_code", index)));
        }
        var daily = root.GetProperty("daily");
        return new(place, fetched, current.GetProperty("temperature_2m").GetDouble(), current.GetProperty("apparent_temperature").GetDouble(),
            current.GetProperty("relative_humidity_2m").GetInt32(), current.GetProperty("wind_speed_10m").GetDouble(),
            current.GetProperty("weather_code").GetInt32(), Number(daily, "temperature_2m_min", 0), Number(daily, "temperature_2m_max", 0), hours.ToArray());
    }

    public static string Degrees(double? value, bool fahrenheit) => value is double d ? $"{(fahrenheit ? d * 1.8 + 32 : d):0}°{(fahrenheit ? "F" : "C")}" : "—";
    public static string Condition(int code) => code switch
    {
        0 => "Ясно", 1 or 2 => "Переменная облачность", 3 => "Пасмурно", 45 or 48 => "Туман", 51 or 53 or 55 or 56 or 57 => "Морось",
        >= 61 and <= 67 or 80 or 81 or 82 => "Дождь", >= 71 and <= 77 or 85 or 86 => "Снег", >= 95 => "Гроза", _ => "Условия неизвестны"
    };
    public static string Icon(int code) => code switch { 0 => "\uE706", >= 51 and <= 67 or >= 80 and <= 82 => "\uE753", _ => "\uE9C4" };
    private static double? Number(JsonElement node, string key, int index) => node.TryGetProperty(key, out var array) && index < array.GetArrayLength() &&
        array[index].ValueKind == JsonValueKind.Number ? array[index].GetDouble() : null;
    private static string Text(JsonElement node, string key) => node.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
}
