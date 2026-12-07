using System;
using System.Diagnostics;

namespace Timely
{
    internal sealed class PreviewClock
    {
        private readonly Func<TimeSpan> elapsed;
        private TimeSpan anchor;
        private DateTime time;

        public PreviewClock(DateTime time, Func<TimeSpan> elapsed = null)
        {
            if (elapsed == null)
            {
                var stopwatch = Stopwatch.StartNew();
                elapsed = () => stopwatch.Elapsed;
            }
            this.elapsed = elapsed;
            Time = time;
            Speed = 1;
        }

        public bool Running { get; private set; }
        public int Speed { get; private set; }
        public readonly string Session = Guid.NewGuid().ToString("N");
        public bool AllowTestNotices { get; set; }

        public DateTime Time
        {
            get { return Running ? time.AddTicks((elapsed() - anchor).Ticks * Speed) : time; }
            set { time = value; anchor = elapsed(); }
        }

        public void SetSpeed(int speed)
        {
            Time = Time;
            Speed = speed;
        }

        public void Toggle()
        {
            Time = Time;
            Running = !Running;
        }
    }

    internal enum PreviewPreset { Before, Lesson, Break, LongBreak, After, Weekend }

    internal static class PreviewScenarios
    {
        public static int DayIndex(DateTime time)
        {
            return ((int)time.DayOfWeek + 6) % 7;
        }

        public static DateTime AtDay(DateTime time, int day)
        {
            return time.AddDays(day - DayIndex(time));
        }

        public static DateTime AtPreset(ScheduleEngine schedule, DateTime time, PreviewPreset preset)
        {
            if (preset == PreviewPreset.Weekend)
                return (DayIndex(time) >= 5 ? time.Date : AtDay(time.Date, 5)).AddHours(10);

            var lessons = schedule.ForDate(time.Date);
            if (lessons.Length == 0)
                lessons = schedule.At(time).Day;
            if (lessons.Length == 0)
                return time;

            switch (preset)
            {
                case PreviewPreset.Before:
                    return lessons[0].Start.AddMinutes(-30);
                case PreviewPreset.Lesson:
                    return Midpoint(lessons[0].Start, lessons[0].End);
                case PreviewPreset.After:
                    return lessons[lessons.Length - 1].End.AddMinutes(10);
            }

            var chosen = time;
            TimeSpan chosenDuration = TimeSpan.Zero;
            for (int i = 1; i < lessons.Length; i++)
            {
                DateTime start = lessons[i - 1].End;
                DateTime end = lessons[i].Start;
                TimeSpan duration = end - start;
                if (duration <= TimeSpan.Zero || (chosenDuration > TimeSpan.Zero &&
                    (preset == PreviewPreset.LongBreak ? duration <= chosenDuration : duration >= chosenDuration)))
                    continue;
                chosen = Midpoint(start, end);
                chosenDuration = duration;
            }
            return chosen;
        }

        private static DateTime Midpoint(DateTime start, DateTime end)
        {
            return start.AddTicks((end - start).Ticks / 2);
        }
    }
}
