using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Timely
{
    [DataContract]
    internal sealed class LessonEntry
    {
        [DataMember(Name = "slot")] public int Slot { get; set; }
        [DataMember(Name = "subject")] public string Subject { get; set; }
        [DataMember(Name = "room", EmitDefaultValue = false)] public string Room { get; set; }
        [DataMember(Name = "cancelled", EmitDefaultValue = false)] public bool Cancelled { get; set; }
    }

    [DataContract]
    internal sealed class SchoolDay
    {
        [DataMember(Name = "weekday")] public int Weekday { get; set; }
        [DataMember(Name = "lessons")] public LessonEntry[] Lessons { get; set; }
    }

    [DataContract]
    internal sealed class Bell
    {
        [DataMember(Name = "start")] public string Start { get; set; }
        [DataMember(Name = "end")] public string End { get; set; }
    }

    [DataContract]
    internal sealed class Schedule
    {
        [DataMember(Name = "bells")] public Bell[] Bells { get; set; }
        [DataMember(Name = "days")] public SchoolDay[] Days { get; set; }

        public static Schedule LoadDefault()
        {
            using (var stream = typeof(Schedule).Assembly.GetManifestResourceStream("Timely.schedule.json"))
                return JsonData.Read<Schedule>(stream);
        }
    }

    internal static class JsonData
    {
        public static T Read<T>(Stream stream)
        {
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }

        public static void Write<T>(Stream stream, T value)
        {
            new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
        }
    }

    internal sealed class Lesson
    {
        public readonly int Slot;
        public readonly string Subject;
        public readonly string Room;
        public readonly DateTime Start;
        public readonly DateTime End;

        public Lesson(LessonEntry entry, DateTime start, DateTime end, IDictionary<string, int> groups)
        {
            Slot = entry.Slot;
            Subject = entry.Subject;
            Start = start;
            End = end;
            Room = (entry.Room ?? "").Trim();
            var rooms = Room.Split('/');
            int group;
            if (rooms.Length == 2 && groups != null && groups.TryGetValue(Subject, out group) &&
                group >= 1 && group <= rooms.Length)
                Room = rooms[group - 1].Trim();
        }
    }

    internal enum Phase { Empty, Upcoming, Lesson, Break }

    internal sealed class ScheduleView
    {
        public readonly Phase Phase;
        public readonly Lesson[] Day;
        public readonly int Index;
        private readonly DateTime periodStart;
        private readonly DateTime periodEnd;

        public ScheduleView(Phase phase, Lesson[] day, int index, DateTime start, DateTime end)
        {
            Phase = phase;
            Day = day;
            Index = index;
            periodStart = start;
            periodEnd = end;
        }

        public Lesson Main { get { return Index < 0 ? null : Day[Index]; } }
        public IEnumerable<Lesson> Next { get { return Day.Skip(Index + 1).Take(3); } }
        public double ProgressAt(DateTime now)
        {
            if (Phase != Phase.Lesson && Phase != Phase.Break)
                return 0;
            return Math.Max(0, Math.Min(1, (now - periodStart).TotalSeconds / (periodEnd - periodStart).TotalSeconds));
        }
    }

    internal sealed class ScheduleEngine
    {
        private readonly Schedule schedule;
        private readonly TimeSpan[] starts;
        private readonly TimeSpan[] ends;
        private readonly IDictionary<string, int> groups;

        public ScheduleEngine(Schedule schedule, IDictionary<string, int> groups = null)
        {
            this.schedule = schedule;
            this.groups = groups;
            starts = schedule.Bells.Select(bell => TimeSpan.ParseExact(bell.Start, @"hh\:mm", null)).ToArray();
            ends = schedule.Bells.Select(bell => TimeSpan.ParseExact(bell.End, @"hh\:mm", null)).ToArray();
        }

        public ScheduleView At(DateTime now)
        {
            // A weekly schedule can next match the same weekday after seven days.
            for (int offset = 0; offset <= 7; offset++)
            {
                var date = now.Date.AddDays(offset);
                var day = ForDate(date);
                int index = Array.FindIndex(day, lesson => now < lesson.End);
                if (index < 0)
                    continue;

                var current = day[index];
                if (now >= current.Start)
                    return new ScheduleView(Phase.Lesson, day, index, current.Start, current.End);
                if (index > 0)
                    return new ScheduleView(Phase.Break, day, index, day[index - 1].End, current.Start);
                return new ScheduleView(Phase.Upcoming, day, index, default(DateTime), default(DateTime));
            }
            return new ScheduleView(Phase.Empty, new Lesson[0], -1, default(DateTime), default(DateTime));
        }

        internal Lesson[] ForDate(DateTime date)
        {
            int weekday = ((int)date.DayOfWeek + 6) % 7 + 1;
            var day = schedule.Days.FirstOrDefault(entry => entry.Weekday == weekday);
            if (day == null)
                return new Lesson[0];
            return day.Lessons
                .Where(entry => !entry.Cancelled && entry.Slot >= 1 && entry.Slot <= starts.Length)
                .OrderBy(entry => starts[entry.Slot - 1])
                .Select(entry => new Lesson(entry, date.Add(starts[entry.Slot - 1]), date.Add(ends[entry.Slot - 1]), groups))
                .ToArray();
        }
    }
}
