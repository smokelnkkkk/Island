using System;
using System.Threading;
using System.Windows;

namespace Timely
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool first;
            using (var instance = new Mutex(true, @"Local\Timely.Widget", out first))
            {
                if (!first)
                    return;
                try
                {
                    var app = new Application();
                    using (var profile = new SharedProfile(app.Dispatcher))
                        app.Run(new WidgetWindow(profile, WidgetPreferences.Load()));
                }
                finally
                {
                    instance.ReleaseMutex();
                }
            }
        }
    }
}
