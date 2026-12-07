using System;
using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Timely
{
    internal static class WindowsTestToast
    {
        private const string AppId = "Timely.Desktop";
        // A notification identity without a COM launch action. Timely does not activate on toast clicks.
        private const string Activator = "{79BA7035-BB0D-4600-BC56-F058DC06AAE5}";

        public static string RegistryPath(string appId) { return @"Software\Classes\AppUserModelId\" + appId; }

        public static bool Show(Lesson lesson, string tag = null, string appId = AppId)
        {
            try
            {
                using (var identity = Registry.CurrentUser.CreateSubKey(RegistryPath(appId)))
                {
                    if (identity == null)
                        return false;
                    identity.SetValue("DisplayName", "Timely");
                    identity.SetValue("CustomActivator", Activator);
                }

                var xml = new XmlDocument();
                xml.LoadXml(Content(lesson));
                var notification = new ToastNotification(xml)
                {
                    Group = "timely-test", Tag = tag ?? Guid.NewGuid().ToString("N"),
                    ExpirationTime = DateTimeOffset.Now.AddMinutes(30)
                };
                ToastNotificationManager.CreateToastNotifier(appId).Show(notification);
                return true;
            }
            catch (Exception error)
            {
                Trace.WriteLine("Timely could not submit a Windows notification: " + error.Message);
                return false;
            }
        }

        internal static string Content(Lesson lesson)
        {
            string room = string.IsNullOrWhiteSpace(lesson.Room) ? "Кабинет не указан" : "Каб. " + lesson.Room;
            return new XElement("toast", new XElement("visual",
                new XElement("binding", new XAttribute("template", "ToastGeneric"),
                    new XElement("text", "Timely · ТЕСТ"),
                    new XElement("text", lesson.Subject),
                    new XElement("text", room + " · Начало " + lesson.Start.ToString("HH:mm", CultureInfo.InvariantCulture)))))
                .ToString(SaveOptions.DisableFormatting);
        }
    }
}
