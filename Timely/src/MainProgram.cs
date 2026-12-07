using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Timely
{
    internal static class MainProgram
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool settings = args.Contains("--settings");
            bool first;
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Timely.Main.Activate"))
            using (var configure = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Timely.Main.Settings"))
            using (var mutex = new Mutex(true, @"Local\Timely.Main", out first))
            {
                if (!first)
                {
                    if (settings) configure.Set();
                    else activate.Set();
                    return;
                }
                try
                {
                    var app = new Application();
                    using (var shared = new SharedProfile(app.Dispatcher))
                    {
                        var main = new MainWindow(shared, settings);
                        var bring = Register(app.Dispatcher, activate, () => main.BringForward(false));
                        var open = Register(app.Dispatcher, configure, () => main.BringForward(true));
                        try
                        {
                            app.Run(main);
                        }
                        finally
                        {
                            bring.Unregister(null);
                            open.Unregister(null);
                        }
                    }
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static RegisteredWaitHandle Register(Dispatcher ui, WaitHandle signal, Action callback)
        {
            return ThreadPool.RegisterWaitForSingleObject(signal, delegate
            {
                ui.BeginInvoke(callback);
            }, null, Timeout.Infinite, false);
        }
    }
}
