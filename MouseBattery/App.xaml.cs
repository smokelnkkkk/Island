using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Island.Core;
using Forms = System.Windows.Forms;

namespace MouseBattery;

public partial class App : Application
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly BatteryThresholds thresholds = new();
    private readonly DispatcherTimer retry = new(DispatcherPriority.Background);
    private readonly DispatcherTimer freshness = new(DispatcherPriority.Background);
    private readonly DispatcherTimer visibleRefresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    private MouseCharge charge = new(false, null, null);
    private CancellationTokenSource? receiver;
    private string? receiverPath;
    private Forms.NotifyIcon? tray;
    private MainWindow? window;
    private HwndSource? source;
    private Mutex? mutex;
    private bool owns, sleeping;
    private bool diagnostic;
    private int refreshMinutes = 5;
    internal Preferences Settings { get; private set; } = null!;
    private MouseCharge Charge => Volatile.Read(ref charge);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        diagnostic = e.Args.Length == 2 && e.Args[0] == "--probe";
        mutex = new Mutex(true, @"Local\Island.MouseBattery.57452E43", out owns);
        if (!owns)
        {
            if (!diagnostic && !e.Args.Contains("--startup"))
                await MouseWire.Call(MouseWire.AppPipe, new("open"));
            Shutdown(diagnostic ? 2 : 0);
            return;
        }

        Settings = diagnostic ? new Preferences() : Preferences.Load();
        refreshMinutes = Settings.RefreshMinutes;
        window = new MainWindow(this);
        MainWindow = window;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        source = HwndSource.FromHwnd(handle);
        source?.AddHook(WindowMessage);
        window.IsVisibleChanged += (_, _) =>
        {
            if (window.IsVisible) { Present(); visibleRefresh.Start(); }
            else visibleRefresh.Stop();
        };
        if (!diagnostic) InitTray();
        retry.Tick += (_, _) => { retry.Stop(); Attach(); Present(); };
        freshness.Tick += (_, _) => { freshness.Stop(); Present(); ScheduleFreshness(); };
        visibleRefresh.Tick += (_, _) => Present();
        _ = MouseWire.Listen(MouseWire.AppPipe, HandleRequest, lifetime.Token);
        Attach();
        if (!e.Args.Contains("--startup")) ShowWindow();
        if (diagnostic) await Probe(e.Args[1]);
    }

    private void InitTray()
    {
        var options = new Forms.ContextMenuStrip();
        options.Items.Add("Открыть MouseBattery", null, (_, _) => ShowWindow());
        options.Items.Add("Обновить", null, (_, _) => Refresh());
        options.Items.Add("Выйти", null, (_, _) => Shutdown());
        tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Visible = true, ContextMenuStrip = options };
        tray.MouseDoubleClick += (_, _) => ShowWindow();
        tray.BalloonTipClicked += (_, _) => ShowWindow();
        Present();
    }

    private void ShowWindow()
    {
        if (window is null) return;
        window.Show();
        window.Activate();
    }

    private Task<MouseReply> HandleRequest(MouseRequest request, CancellationToken token) => request.Operation switch
    {
        "status" => Task.FromResult(new MouseReply(true, Charge)),
        "open" => Dispatcher.InvokeAsync(() => { ShowWindow(); return new MouseReply(true); }, DispatcherPriority.Normal, token).Task,
        _ => Task.FromResult(new MouseReply(false))
    };

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0219 && (int)wParam is 7 or 0x8000 or 0x8004)
            Dispatcher.BeginInvoke(() => { if (!sleeping) Attach(); }, DispatcherPriority.Background);
        if (message == 0x0218 && (int)wParam is 4 or 7 or 18)
            Dispatcher.BeginInvoke(() =>
            {
                var suspended = (int)wParam == 4;
                if (sleeping == suspended) return;
                sleeping = suspended;
                StopReader();
                if (suspended) UpdatePresence(Charge.ReceiverPresent, unavailable: false);
                else Attach();
            }, DispatcherPriority.Background);
        return 0;
    }

    internal void Refresh()
    {
        Attach();
        Present();
    }

    private void Attach()
    {
        if (sleeping || lifetime.IsCancellationRequested) return;
        var path = Receiver.Find();
        if (receiver is not null && path == receiverPath) return;
        StopReader();
        receiverPath = path;
        thresholds.Rebase();
        UpdatePresence(path is not null, unavailable: false, awaitingSample: path is not null);
        if (path is null)
        {
            ScheduleRetry();
            return;
        }
        receiver = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _ = Monitor(path, receiver.Token);
    }

    private async Task Monitor(string path, CancellationToken token)
    {
        try
        {
            await Task.Run(() => Receiver.Read(path, value => OnReport(value, token), token), token);
            if (!token.IsCancellationRequested) ReaderStopped();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            if (!token.IsCancellationRequested) ReaderStopped();
        }
    }

    private void ReaderStopped()
    {
        StopReader();
        UpdatePresence(Receiver.Find() is not null, unavailable: true);
        ScheduleRetry();
    }

    private void OnReport(int percent, CancellationToken token)
    {
        if (token.IsCancellationRequested) return;
        var now = DateTimeOffset.Now;
        var previous = Charge;
        var reading = new MouseCharge(true, percent, now, Volatile.Read(ref refreshMinutes));
        if (!ReferenceEquals(Interlocked.CompareExchange(ref charge, reading, previous), previous) || token.IsCancellationRequested) return;
        if (previous.Percent == percent && previous.IsFresh(now)) return;
        Dispatcher.BeginInvoke(async () =>
        {
            if (token.IsCancellationRequested) return;
            Present();
            ScheduleFreshness();
            if (!diagnostic && thresholds.Observe(percent, Settings.Thresholds.Where(t => t.Value).Select(t => t.Key)) is { } threshold)
                await Notify(new(Guid.NewGuid(), percent, threshold));
        }, DispatcherPriority.Background);
    }

    private void UpdatePresence(bool present, bool unavailable, bool awaitingSample = false)
    {
        var last = Charge;
        Interlocked.Exchange(ref charge, last with { ReceiverPresent = present, ListenerUnavailable = unavailable, AwaitingSample = awaitingSample });
        Present();
        ScheduleFreshness();
    }

    private void ScheduleFreshness()
    {
        freshness.Stop();
        var snapshot = Charge;
        if (!snapshot.IsFresh(DateTimeOffset.Now) || snapshot.SampledAt is not { } sampled) return;
        var remaining = sampled.AddMinutes(snapshot.RefreshMinutes * 2) - DateTimeOffset.Now;
        if (remaining <= TimeSpan.Zero) return;
        freshness.Interval = remaining;
        freshness.Start();
    }

    private void ScheduleRetry()
    {
        retry.Interval = TimeSpan.FromMinutes(Settings.RefreshMinutes);
        retry.Start();
    }

    private void StopReader()
    {
        retry.Stop();
        receiver?.Cancel();
        receiver?.Dispose();
        receiver = null;
        receiverPath = null;
    }

    internal void ChangePreferences(bool startupChanged = false)
    {
        try
        {
            if (startupChanged) Preferences.SetStartup(Settings.Autostart);
            Settings.Save();
            Volatile.Write(ref refreshMinutes, Settings.RefreshMinutes);
            MouseCharge previous;
            MouseCharge next;
            do
            {
                previous = Charge;
                next = previous with { RefreshMinutes = Settings.RefreshMinutes };
            } while (!ReferenceEquals(Interlocked.CompareExchange(ref charge, next, previous), previous));
            if (retry.IsEnabled) { retry.Stop(); ScheduleRetry(); }
            Present();
            ScheduleFreshness();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            window?.Report("Сохранение настроек недоступно");
        }
    }

    internal async Task<bool> Notify(MouseAlert alert)
    {
        var request = new MouseRequest("alert", alert);
        var reply = await MouseWire.Call(MouseWire.IslandPipe, request, lifetime.Token);
        if (reply is null && !lifetime.IsCancellationRequested)
            reply = await MouseWire.Call(MouseWire.IslandPipe, request, lifetime.Token);
        if (reply?.Accepted == true) return true;
        if (lifetime.IsCancellationRequested) return false;
        if (tray is not null)
        {
            tray.BalloonTipTitle = (alert.Demo ? "Демо · " : "") + MouseWire.DeviceName;
            tray.BalloonTipText = $"{alert.Caption}. Осталось {alert.Percent}%.";
            tray.BalloonTipIcon = Forms.ToolTipIcon.Warning;
            tray.ShowBalloonTip(5000);
        }
        return false;
    }

    private void Present()
    {
        var snapshot = Charge;
        if (window?.IsVisible == true) window.RenderCharge(snapshot);
        if (tray is null) return;
        var now = DateTimeOffset.Now;
        var label = snapshot.IsFresh(now) ? $"{MouseWire.DeviceName} · {snapshot.Percent}%" : $"{MouseWire.DeviceName} · {snapshot.ConnectionLabel(now)}";
        if (tray.Text != label) tray.Text = label;
    }

    private async Task Probe(string output)
    {
        window!.Hide();
        var log = new List<string> { $"Windows {Environment.OSVersion.Version}; logical_cpus={Environment.ProcessorCount}" };
        log.Add(await Sample("idle, hidden"));
        File.WriteAllLines(output, log);
        var limit = DateTimeOffset.Now.AddSeconds(35);
        while (Charge.Percent is null && DateTimeOffset.Now < limit) await Task.Delay(200);
        var reply = await MouseWire.Call(MouseWire.AppPipe, new("status"), lifetime.Token);
        var observed = reply?.Charge;
        var ok = reply?.Accepted == true && observed?.IsFresh(DateTimeOffset.Now) == true;
        log.Add($"ReceiverPresent={observed?.ReceiverPresent}; Percent={observed?.Percent}; SampledAt={observed?.SampledAt:O}; ListenerUnavailable={observed?.ListenerUnavailable}; IsFresh={ok}");
        ShowWindow();
        await Task.Delay(500);
        File.WriteAllLines(output, log);
        log.Add(await Sample(ok ? "window open with fresh HID reading" : "window open awaiting HID reading"));
        File.WriteAllLines(output, log);
        Shutdown(ok ? 0 : 1);
    }

    private static async Task<string> Sample(string label)
    {
        using var process = Process.GetCurrentProcess();
        var start = process.TotalProcessorTime;
        var elapsed = Stopwatch.StartNew();
        await Task.Delay(TimeSpan.FromSeconds(6));
        process.Refresh();
        var cpu = (process.TotalProcessorTime - start).TotalSeconds * 100 / elapsed.Elapsed.TotalSeconds;
        return FormattableString.Invariant($"{label}: {elapsed.Elapsed.TotalSeconds:F2}s; CPU {cpu / Environment.ProcessorCount:F3}% total; working set {process.WorkingSet64 / 1048576d:F1} MiB");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        lifetime.Cancel();
        StopReader();
        freshness.Stop();
        visibleRefresh.Stop();
        source?.RemoveHook(WindowMessage);
        if (tray is not null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
        }
        if (window is not null) window.AllowClose = true;
        if (owns) mutex?.ReleaseMutex();
        mutex?.Dispose();
        lifetime.Dispose();
        base.OnExit(e);
    }
}
