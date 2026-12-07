using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Timely
{
    internal static class DesktopLaunch
    {
        public static void Open(string exe, string arguments = null)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, exe);
            try
            {
                using (Process.Start(new ProcessStartInfo(path, arguments ?? "")
                {
                    UseShellExecute = false, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
                })) { }
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                System.Windows.MessageBox.Show("Не удалось открыть " + exe + ".\n" + error.Message, "Timely");
            }
        }
    }

    internal sealed class LessonNotices : IDisposable
    {
        private readonly SharedProfile shared;
        private readonly DispatcherTimer hide;
        private Forms.NotifyIcon icon;
        private DateTime retry;

        public LessonNotices(SharedProfile shared)
        {
            this.shared = shared;
            hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            hide.Tick += delegate { Hide(); };
        }

        public void Tick(DateTime now, ScheduleEngine engine, bool preview)
        {
            var profile = shared.Current;
            string previewSession = null;
            if (preview)
            {
                var snapshot = profile.Preview;
                if (snapshot == null || !snapshot.AllowTestNotices || string.IsNullOrEmpty(snapshot.Session))
                    return;
                previewSession = snapshot.Session;
            }
            else
            {
                if (!profile.Notifications || (now >= retry && now < retry.AddSeconds(5)))
                    return;
                retry = now;
            }
            var lesson = engine.ForDate(now.Date).FirstOrDefault(item =>
                now < item.Start && now >= item.Start.AddMinutes(-profile.LeadMinutes) &&
                !profile.WasNotified(item, preview));
            if (lesson == null || !shared.ClaimNotice(now, lesson, previewSession))
                return;
            if (preview)
            {
                WindowsTestToast.Show(lesson, previewSession.Substring(0, Math.Min(8, previewSession.Length)) +
                    "." + TimelyProfile.TestNoticeKey(lesson));
                return;
            }
            Hide();
            icon = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Information, Visible = true, Text = "Timely" };
            string message = lesson.Subject + " · " + lesson.Start.ToString("HH:mm");
            if (!string.IsNullOrEmpty(lesson.Room))
                message += " · Каб. " + lesson.Room;
            icon.ShowBalloonTip(7000, "Скоро урок", message, Forms.ToolTipIcon.None);
            hide.Start();
        }

        private void Hide()
        {
            hide.Stop();
            if (icon == null)
                return;
            icon.Dispose();
            icon = null;
        }

        public void Dispose() { Hide(); }
    }
}
