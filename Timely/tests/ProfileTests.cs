using System;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace Timely
{
    internal static class ProfileTests
    {
        [STAThread]
        private static int Main()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "profile-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "profile.json");
            try
            {
                using (var fresh = new SharedProfile(Dispatcher.CurrentDispatcher, folder))
                {
                    Require(fresh.Current.Schedule.Days.All(day => day.Lessons.Length == 0), "new schedules have no lessons");
                    Require(!File.Exists(path), "opening Timely leaves a missing profile untouched");
                    Require(fresh.Update(p => p.SchemaVersion = 0), "legacy fixture was saved");
                }

                var legacy = File.ReadAllText(path).Insert(1, "\"FutureSetting\":\"keep\",");
                File.WriteAllText(path, legacy);
                using (var existing = new SharedProfile(Dispatcher.CurrentDispatcher, folder))
                {
                    Require(File.ReadAllText(path) == legacy, "startup did not modify the legacy profile");
                    Require(existing.Update(p => p.LeadMinutes = 10), "legacy profile remains editable");
                    Require(File.ReadAllText(path).Contains("FutureSetting"), "unknown profile fields were preserved");
                }

                var future = File.ReadAllText(path).Insert(1, "\"SchemaVersion\":42,");
                File.WriteAllText(path, future);
                using (var incompatible = new SharedProfile(Dispatcher.CurrentDispatcher, folder))
                {
                    Require(!incompatible.Update(p => p.LeadMinutes = 15), "newer profile cannot be overwritten");
                    Require(File.ReadAllText(path) == future, "newer profile remains intact");
                }

                Console.WriteLine("PASS empty defaults, legacy profile, extension data, and incompatible version protection.");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".tmp");
                Directory.Delete(folder);
            }
        }

        private static void Require(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
        }
    }
}
