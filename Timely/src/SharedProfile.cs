using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows.Threading;
using System.Xml;

namespace Timely
{
    [DataContract]
    internal sealed class GlassSettings
    {
        [DataMember] public bool Clear;
        [DataMember] public string Tint = "#D58B50";
        [DataMember] public double Opacity = 1;
        [DataMember] public double Blur = 0.5;
        [DataMember] public double Highlights = 0.5;
        [DataMember] public bool Animate = true;
    }

    [DataContract]
    internal sealed class PreviewSnapshot
    {
        [DataMember] public long Sample;
        [DataMember] public long Timestamp;
        [DataMember] public int Rate;
        [DataMember] public int Owner;
        [DataMember] public long OwnerStart;
        [DataMember] public string Session;
        [DataMember] public bool AllowTestNotices;

        private static readonly int CurrentId;
        private static readonly long CurrentStart;

        static PreviewSnapshot()
        {
            using (var process = Process.GetCurrentProcess())
            {
                CurrentId = process.Id;
                CurrentStart = process.StartTime.ToUniversalTime().Ticks;
            }
        }

        public static PreviewSnapshot Capture(PreviewClock clock)
        {
            return new PreviewSnapshot
            {
                Sample = clock.Time.Ticks, Timestamp = Stopwatch.GetTimestamp(),
                Rate = clock.Running ? clock.Speed : 0, Owner = CurrentId, OwnerStart = CurrentStart,
                Session = clock.Session, AllowTestNotices = clock.AllowTestNotices
            };
        }

        public bool IsActive()
        {
            if (Sample < DateTime.MinValue.Ticks || Sample > DateTime.MaxValue.Ticks || Timestamp <= 0 ||
                (Rate != 0 && Rate != 1 && Rate != 10 && Rate != 60))
                return false;
            if (Owner == CurrentId)
                return OwnerStart == CurrentStart;
            if (Owner <= 0)
                return false;
            try
            {
                using (var process = Process.GetProcessById(Owner))
                    return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == OwnerStart;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        public DateTime At(long timestamp)
        {
            double elapsed = Math.Max(0, timestamp - Timestamp) / (double)Stopwatch.Frequency;
            long delta = (long)Math.Min(DateTime.MaxValue.Ticks - Sample, elapsed * TimeSpan.TicksPerSecond * Rate);
            return new DateTime(Sample + delta, DateTimeKind.Local);
        }

        public DateTime Now { get { return At(Stopwatch.GetTimestamp()); } }
    }

    [DataContract]
    internal sealed class TimelyProfile : IExtensibleDataObject
    {
        [DataMember(EmitDefaultValue = false)] public int SchemaVersion = 1;
        [DataMember] public Schedule Schedule = Schedule.LoadDefault();
        [DataMember] public Dictionary<string, int> Groups = new Dictionary<string, int>();
        [DataMember] public GlassSettings Glass = new GlassSettings();
        [DataMember] public bool Notifications;
        [DataMember] public int LeadMinutes = 5;
        [DataMember] public string Revision;
        [DataMember] public PreviewSnapshot Preview;
        [DataMember] public string NoticeDay;
        [DataMember] public List<int> NoticeSlots = new List<int>();
        [DataMember(EmitDefaultValue = false)] public Dictionary<string, List<int>> NoticeHistory;
        [DataMember(EmitDefaultValue = false)] public List<string> TestNoticeKeys;
        public ExtensionDataObject ExtensionData { get; set; }

        public ScheduleEngine Engine() { return new ScheduleEngine(Schedule, Groups); }

        public bool WasNotified(Lesson lesson, bool test)
        {
            if (test)
                return TestNoticeKeys != null && TestNoticeKeys.Contains(TestNoticeKey(lesson));
            string day = NoticeDate(lesson.Start);
            List<int> slots;
            return (NoticeHistory != null && NoticeHistory.TryGetValue(day, out slots) && slots != null &&
                slots.Contains(lesson.Slot)) || (NoticeDay == day && NoticeSlots.Contains(lesson.Slot));
        }

        public void RecordNotice(Lesson lesson)
        {
            if (NoticeHistory == null)
            {
                NoticeHistory = new Dictionary<string, List<int>>();
                if (!string.IsNullOrEmpty(NoticeDay))
                    NoticeHistory[NoticeDay] = new List<int>(NoticeSlots);
            }
            string day = NoticeDate(lesson.Start);
            List<int> slots;
            if (!NoticeHistory.TryGetValue(day, out slots) || slots == null)
                NoticeHistory[day] = slots = new List<int>();
            slots.Add(lesson.Slot);
            foreach (string expired in NoticeHistory.Keys.Where(date => date != day)
                .OrderByDescending(date => date, StringComparer.Ordinal).Skip(29).ToArray())
                NoticeHistory.Remove(expired);
            NoticeDay = day;
            NoticeSlots = new List<int>(slots);
        }

        public static string NoticeDate(DateTime date) { return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        public static string TestNoticeKey(Lesson lesson) { return NoticeDate(lesson.Start) + "." + lesson.Slot; }
    }

    internal static class ScheduleValidation
    {
        private const string TimeFormat = @"hh\:mm";

        public static bool Time(string text, out TimeSpan time)
        {
            return TimeSpan.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, out time);
        }

        public static bool Valid(Schedule schedule, out string error)
        {
            error = "Введите время звонков в формате ЧЧ:ММ. Интервалы должны идти по порядку и не пересекаться.";
            if (schedule == null || schedule.Bells == null || schedule.Days == null)
                return false;
            TimeSpan previousEnd = TimeSpan.Zero;
            foreach (var bell in schedule.Bells)
            {
                TimeSpan start, end;
                if (bell == null || !Time(bell.Start, out start) || !Time(bell.End, out end) ||
                    end <= start || start < previousEnd)
                    return false;
                previousEnd = end;
            }
            error = "На один звонок можно назначить один урок. У каждого урока должно быть название.";
            var days = new HashSet<int>();
            foreach (var day in schedule.Days)
            {
                if (day == null || day.Weekday < 1 || day.Weekday > 5 || !days.Add(day.Weekday) || day.Lessons == null)
                    return false;
                var slots = new HashSet<int>();
                foreach (var lesson in day.Lessons)
                    if (lesson == null || lesson.Slot < 1 || lesson.Slot > schedule.Bells.Length ||
                        !slots.Add(lesson.Slot) || string.IsNullOrWhiteSpace(lesson.Subject))
                        return false;
            }
            error = null;
            return true;
        }
    }

    internal sealed class SharedProfile : IDisposable
    {
        private readonly string path;
        private readonly Mutex gate;
        private readonly FileSystemWatcher watcher;
        private readonly Dispatcher dispatcher;
        private int queued;
        private bool disposed;
        public TimelyProfile Current { get; private set; }
        public event Action Changed;

        public SharedProfile(Dispatcher dispatcher, string directory = null)
        {
            this.dispatcher = dispatcher;
            string root = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Timely");
            path = Path.Combine(root, "profile.json");
            gate = new Mutex(false, @"Local\Timely.Profile");
            try
            {
                Directory.CreateDirectory(root);
                watcher = new FileSystemWatcher(root, "profile.json");
                watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite;
                watcher.Changed += OnFile;
                watcher.Created += OnFile;
                watcher.Deleted += OnFile;
                watcher.Renamed += OnFile;
                watcher.Error += delegate { QueueReload(); };
                watcher.EnableRaisingEvents = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Current = Read();
        }

        public bool Update(Action<TimelyProfile> change)
        {
            return Write(profile =>
            {
                change(profile);
                profile.Revision = Guid.NewGuid().ToString("N");
                return true;
            });
        }

        public bool SetPreview(PreviewSnapshot preview)
        {
            return Write(profile =>
            {
                if (preview == null || profile.Preview == null || profile.Preview.Session != preview.Session)
                    profile.TestNoticeKeys = null;
                profile.Preview = preview;
                return true;
            });
        }

        public bool ClaimNotice(DateTime now, Lesson lesson, string previewSession = null)
        {
            return Write(profile =>
            {
                bool test = previewSession != null;
                var preview = profile.Preview;
                bool active = preview != null && preview.IsActive();
                if (test)
                {
                    if (!active || preview.Session != previewSession || !preview.AllowTestNotices)
                        return false;
                    now = preview.Now;
                }
                else if (active || !profile.Notifications)
                    return false;

                if (now >= lesson.Start || now < lesson.Start.AddMinutes(-profile.LeadMinutes) ||
                    !profile.Engine().ForDate(now.Date).Any(item => item.Slot == lesson.Slot &&
                        item.Start == lesson.Start && item.Subject == lesson.Subject && item.Room == lesson.Room) ||
                    profile.WasNotified(lesson, test))
                    return false;

                if (test)
                {
                    if (profile.TestNoticeKeys == null)
                        profile.TestNoticeKeys = new List<string>();
                    profile.TestNoticeKeys.Add(TimelyProfile.TestNoticeKey(lesson));
                    return true;
                }
                profile.RecordNotice(lesson);
                return true;
            });
        }

        private bool Write(Func<TimelyProfile, bool> change)
        {
            if (!Enter())
                return false;
            TimelyProfile updated;
            string temporary = path + ".tmp";
            try
            {
                bool existed;
                updated = Read(out existed);
                if (updated == null || !change(updated))
                    return false;
                using (var stream = File.Create(temporary))
                {
                    JsonData.Write(stream, updated);
                    stream.Flush(true);
                }
                if (existed)
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally { gate.ReleaseMutex(); }
            Publish(updated);
            return true;
        }

        private bool Enter()
        {
            try { return gate.WaitOne(1200); }
            catch (AbandonedMutexException) { return true; }
        }

        private TimelyProfile Read()
        {
            bool existed;
            return Read(out existed) ?? Defaults();
        }

        private TimelyProfile Read(out bool existed)
        {
            existed = true;
            try
            {
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    var profile = JsonData.Read<TimelyProfile>(stream);
                    string error;
                    if (profile != null && profile.SchemaVersion >= 0 && profile.SchemaVersion <= 1 &&
                        ScheduleValidation.Valid(profile.Schedule, out error) &&
                        profile.Glass != null && profile.Glass.Tint != null && profile.Groups != null &&
                        profile.LeadMinutes >= 1 && profile.LeadMinutes <= 120)
                    {
                        profile.NoticeSlots = profile.NoticeSlots ?? new List<int>();
                        return profile;
                    }
                }
            }
            catch (FileNotFoundException) { existed = false; }
            catch (DirectoryNotFoundException) { existed = false; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            catch (XmlException) { }
            return existed ? null : Defaults();
        }

        private static TimelyProfile Defaults()
        {
            var defaults = new TimelyProfile();
            defaults.Glass.Clear = WidgetPreferences.Load().ClearGlass;
            return defaults;
        }

        private void OnFile(object sender, FileSystemEventArgs args) { QueueReload(); }

        private void QueueReload()
        {
            if (Interlocked.Exchange(ref queued, 1) != 0)
                return;
            dispatcher.BeginInvoke(new Action(delegate
            {
                Interlocked.Exchange(ref queued, 0);
                if (!disposed)
                    Publish(Read());
            }));
        }

        private void Publish(TimelyProfile profile)
        {
            Current = profile;
            if (Changed != null)
                Changed();
        }

        public void Dispose()
        {
            disposed = true;
            if (watcher != null)
                watcher.Dispose();
            gate.Dispose();
        }
    }
}
