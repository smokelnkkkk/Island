using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Island.Core;

public sealed class TimelySettings
{
    public string Path { get; set; } = "";
    public bool Automatic { get; set; }
    public DayOfWeek? PinnedDay { get; set; }
    public DateTime? SuppressUntil { get; set; }
    public Dictionary<DayOfWeek, TimelyInterval> Intervals { get; set; } = [];
    public bool Icon { get; set; } = true;
    public bool Subject { get; set; } = true;
    public bool Time { get; set; } = true;
    public bool Room { get; set; } = true;

    public void Normalize()
    {
        Path ??= "";
        Intervals = (Intervals ?? []).Where(x => Enum.IsDefined(x.Key) && x.Value is not null).ToDictionary();
        if (PinnedDay is { } day && !Enum.IsDefined(day)) PinnedDay = null;
        if (!Icon && !Subject && !Time && !Room) Subject = true;
    }
}

public sealed record TimelyInterval(bool Enabled = false, TimeOnly Start = default, TimeOnly End = default);
public sealed record TimelyLesson(int Slot, string Subject, string Room, TimeOnly Start, TimeOnly End)
{
    public string Hours => $"{Start:HH:mm}–{End:HH:mm}";
}

internal sealed class TimelySchedule(Dictionary<DayOfWeek, TimelyLesson[]> days)
{
    public static TimelySchedule Empty { get; } = new([]);
    public IReadOnlyList<TimelyLesson> Day(DayOfWeek day) => days.GetValueOrDefault(day) ?? [];
    public TimelyLesson? First(DayOfWeek day) => Day(day).FirstOrDefault();

    public (DayOfWeek? Day, DateTime? Next) Pin(TimelySettings options, DateTime now)
    {
        if (options.PinnedDay is { } pinned && First(pinned) is not null) return (pinned, null);
        if (!options.Automatic) return (null, null);
        if (options.SuppressUntil is { } until && until > now) return (null, until);
        DayOfWeek? active = null;
        DateTime? next = null;
        for (int offset = -1; offset <= 7; offset++)
        {
            var date = now.Date.AddDays(offset);
            var day = date.DayOfWeek;
            if (!options.Intervals.TryGetValue(day, out var rule) || !rule.Enabled || rule.Start == rule.End || First(day) is null) continue;
            var start = date + rule.Start.ToTimeSpan();
            var end = date.AddDays(rule.End < rule.Start ? 1 : 0) + rule.End.ToTimeSpan();
            if (start <= now && now < end) active = day;
            Consider(start);
            Consider(end);
        }
        return (active, next);

        void Consider(DateTime value)
        {
            if (value > now && (next is null || value < next)) next = value;
        }
    }

    public static TimelySchedule Read(Stream stream)
    {
        using var json = JsonDocument.Parse(stream);
        try
        {
            var root = json.RootElement;
            if (root.TryGetProperty("SchemaVersion", out var schema) && schema.GetInt32() is not (0 or 1))
                throw new InvalidDataException("Версия расписания Timely несовместима с Island.");
            var schedule = root.TryGetProperty("Schedule", out var profile) ? profile : root;
            var groups = new Dictionary<string, int>();
            if (root.TryGetProperty("Groups", out var choices) && choices.ValueKind == JsonValueKind.Array)
                foreach (var group in choices.EnumerateArray())
                    if (group.GetProperty("Key").GetString() is { } name)
                        groups[name] = group.GetProperty("Value").GetInt32();

            var bells = schedule.GetProperty("bells").EnumerateArray().Select(b =>
                (ReadTime(b.GetProperty("start")), ReadTime(b.GetProperty("end")))).ToArray();
            var days = new Dictionary<DayOfWeek, TimelyLesson[]>();
            foreach (var entry in schedule.GetProperty("days").EnumerateArray())
            {
                var weekday = entry.GetProperty("weekday").GetInt32();
                if (weekday is < 1 or > 7) continue;
                var lessons = new List<TimelyLesson>();
                foreach (var item in entry.GetProperty("lessons").EnumerateArray())
                {
                    if (item.TryGetProperty("cancelled", out var cancelled) && cancelled.GetBoolean()) continue;
                    var slot = item.GetProperty("slot").GetInt32();
                    if (slot < 1 || slot > bells.Length) continue;
                    var subject = item.GetProperty("subject").GetString()?.Trim();
                    if (string.IsNullOrEmpty(subject)) continue;
                    var room = item.TryGetProperty("room", out var roomValue) ? roomValue.GetString()?.Trim() ?? "" : "";
                    var rooms = room.Split('/');
                    if (rooms.Length == 2 && groups.GetValueOrDefault(subject) is 1 or 2)
                        room = rooms[groups[subject] - 1].Trim();
                    var (start, end) = bells[slot - 1];
                    lessons.Add(new(slot, subject, room, start, end));
                }
                days.TryAdd((DayOfWeek)(weekday % 7), lessons.OrderBy(x => x.Start).ToArray());
            }
            return new(days);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Некорректная структура расписания Timely.", ex);
        }
    }

    private static TimeOnly ReadTime(JsonElement value) =>
        TimeOnly.ParseExact(value.GetString() ?? "", "HH:mm", CultureInfo.InvariantCulture);
}
