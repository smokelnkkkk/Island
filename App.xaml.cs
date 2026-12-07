using Stopwatch = System.Diagnostics.Stopwatch;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Threading;
using Island.Core;
using Island.Platform;
using Island.UI;

namespace Island;

public partial class App : Application
{
    private const string Instance = @"Local\Island.Desktop.2CD5BA9D";
    private Mutex? mutex;
    private bool ownsMutex;
    private EventWaitHandle? activateEvent;
    private RegisteredWaitHandle? activation;
    private readonly Dictionary<Module, DemoProvider> demos = [];
    private readonly Dictionary<Module, ActivityProvider> real = [];
    private readonly ClockProvider clock = new(new BootTime());
    private IslandSettings settings = null!;
    private SettingsStore store = null!;
    private ActivityManager manager = null!;
    private IslandWindow island = null!;
    private Tray tray = null!;
    private DesktopSignals desktop = null!;
    private MusicWindows? musicWindows;
    private SettingsWindow? settingsWindow;
    private DeveloperWindow? developerWindow;
    private ClockWindow? clockWindow;
    private IReadOnlyList<Display> displays = [];
    private DispatcherTimer expiration = null!, save = null!, demoTick = null!, clockDeadline = null!, visualTick = null!;
    private readonly EventSound sound = new();
    private List<Activity>? simultaneous;
    private ActivityView lastView = new(null, null, false);
    private long tickTime;
    private Task? musicInitialization;
    private bool diagnosticMode;
    private string? diagnosticKind;
    private readonly InstalledComponents components = InstalledComponents.Detect(AppContext.BaseDirectory);
    private bool TimelyAvailable => components.Timely || diagnosticKind is "--timely-smoke" or "--hub-editor-smoke";
    private bool MouseBatteryAvailable => components.MouseBattery is not null || diagnosticKind is "--mouse-smoke" or "--hub-editor-smoke";
    private bool pointerCheck;
    private bool demoFullscreen, paused, hidden, savePending, economical, onBattery, quitting, realSuspended;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] == "--music-fixture")
        {
            _ = RunMusicFixture(e.Args[1]);
            return;
        }
        var diagnostic = e.Args.Length == 2 && e.Args[0] is "--smoke" or "--hub-smoke" or "--perf" or "--design" or "--pointer-check" or "--mouse-smoke" or "--timely-smoke" or "--timely-editor" or "--music-smoke" or "--pc-smoke" or "--bluetooth-smoke" or "--idle-clock-smoke" or "--music-color-smoke" or "--track-change-smoke" or "--spotify-track-smoke" or "--hub-editor-smoke" or "--components-smoke" ? Path.GetFullPath(e.Args[1]) : null;
        diagnosticMode = diagnostic is not null;
        diagnosticKind = diagnosticMode ? e.Args[0] : null;
        realSuspended = diagnosticKind == "--smoke";
        pointerCheck = diagnosticMode && e.Args[0] == "--pointer-check";
        var probe = e.Args.Contains("--probe-instance");
        var instance = diagnosticKind is "--pc-smoke" or "--bluetooth-smoke" or "--components-smoke" or "--smoke" or "--perf"
            or "--timely-smoke" or "--timely-editor" or "--idle-clock-smoke" or "--hub-editor-smoke" || e.Args is ["--probe-instance", "--smoke"]
            ? Instance + "." + (diagnosticKind ?? "--smoke") : Instance;
        mutex = new Mutex(true, instance, out ownsMutex);
        if (!ownsMutex)
        {
            if (!probe && diagnostic is null && !e.Args.Contains("--startup"))
            {
                try { using var other = EventWaitHandle.OpenExisting(Instance + ".Activate"); other.Set(); }
                catch (WaitHandleCannotBeOpenedException) { }
            }
            if (diagnostic is not null) File.WriteAllText(diagnostic, "FAIL: Another Island instance is running.");
            Shutdown(probe ? 11 : diagnostic is not null ? 1 : 0);
            return;
        }
        if (probe) { Shutdown(12); return; }
        activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".Activate");
        activation = ThreadPool.RegisterWaitForSingleObject(activateEvent, (_, _) => Dispatcher.BeginInvoke(OpenSettings), null, Timeout.Infinite, false);

        var folder = diagnostic is null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Island") :
            Path.Combine(Path.GetDirectoryName(diagnostic)!, "smoke-settings");
        store = new(folder);
        settings = store.Load();
        if (diagnostic is null)
        {
            try { settings.Autostart = StartupRegistration.IsEnabled(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException) { }
        }
        else settings = new IslandSettings { TimerSound = false,
            DisplayMode = e.Args[0] is "--perf" or "--design" or "--pointer-check" or "--mouse-smoke" or "--pc-smoke" ? IslandDisplayMode.Capsule : IslandDisplayMode.Hover };

        manager = new(settings, TimeProvider.System);
        manager.Changed += ViewChanged;
        expiration = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        expiration.Tick += (_, _) => { expiration.Stop(); manager.Advance(); ScheduleExpiry(); };
        save = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        save.Tick += (_, _) => { save.Stop(); Save(); };
        demoTick = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        demoTick.Tick += (_, _) => TickDemos();
        clockDeadline = new(DispatcherPriority.Background);
        clockDeadline.Tick += (_, _) => { clockDeadline.Stop(); clock.Tick(); ScheduleClock(); };
        visualTick = new(DispatcherPriority.Background);
        visualTick.Tick += (_, _) => RefreshProgress();
        clock.StateChanged += ScheduleClock;
        Register(clock);
        foreach (var module in Modules.All.Keys)
        {
            var demo = new DemoProvider(module);
            demo.Changed += ScheduleDemos;
            demos.Add(module, demo);
            Register(demo);
        }

        island = new(settings, Execute, pointerCheck);
        island.IsVisibleChanged += (_, _) => ScheduleProgress();
        desktop = new(Dispatcher);
        musicWindows = new(Dispatcher);
        musicWindows.Changed += OnMusicWindowChanged;
        desktop.Changed += UpdateDesktop;
        tray = new();
        tray.Command += TrayCommand;
        tray.DesktopChanged += RefreshDisplays;
        tray.PowerChanged += PowerChanged;
        InitPc();
        InitHub(folder);
        if (!diagnosticMode) ConfigureTimely();
        if (!diagnosticMode || e.Args[0] is "--mouse-smoke" or "--perf") ConfigureMouseBattery();
        onBattery = SystemPower.OnBattery;
        RefreshDisplays();
        ReconcileProviders();
        if (!diagnosticMode || e.Args[0] == "--music-smoke") ConfigureBluetooth();

        if (diagnostic is not null) Dispatcher.BeginInvoke(async () => await RunDiagnostic(diagnostic, e.Args[0]));
        else if (!e.Args.Contains("--startup")) OpenSettings();
    }

    private void Register(IActivityProvider provider)
    {
        provider.Published += Published;
        provider.Removed += Removed;
    }

    private void ReconcileProviders()
    {
        foreach (var module in new[] { Module.Music, Module.Volume, Module.Battery, Module.Usb })
        {
            if (realSuspended || !settings.For(module).Enabled)
            {
                if (!real.Remove(module, out var old)) continue;
                old.Dispose();
                manager.RemoveWhere(a => !a.IsDemo && a.Module == module);
                if (module == Module.Music && hubShown && hubPage == HubSection.Music) MusicSnapshotChanged();
                continue;
            }
            if (real.ContainsKey(module)) continue;
            ActivityProvider provider = module switch
            {
                Module.Music => new MusicProvider(Dispatcher, () => settings.MusicPauseDelay()),
                Module.Volume => new VolumeProvider(Dispatcher),
                Module.Battery => new BatteryProvider(tray),
                Module.Usb => new UsbProvider(tray, Dispatcher),
                _ => throw new InvalidOperationException()
            };
            real.Add(module, provider);
            Register(provider);
            if (provider is MusicProvider music)
            {
                music.SourceChanged += UpdateMusicWindow;
                music.SnapshotChanged += MusicSnapshotChanged;
                musicInitialization = music.Start();
            }
            if (provider is BatteryProvider battery) battery.Start();
        }
        UpdateMusicWindow();
    }

    private Display? IslandDisplay() => displays.FirstOrDefault(d => d.Id == settings.Monitor) ?? displays.FirstOrDefault();

    private void UpdateMusicWindow() => musicWindows?.SetTarget(
        (real.GetValueOrDefault(Module.Music) as MusicProvider)?.Source, IslandDisplay(), settings.MusicWindow);

    private void OnMusicWindowChanged(bool suppressed)
    {
        if (!suppressed && real.GetValueOrDefault(Module.Music) is MusicProvider music) music.RefreshVisibleProgress();
        manager.SetMusicHidden(suppressed);
        ScheduleExpiry();
    }

    private void Execute(Activity item, ActivityCommand command, double value)
    {
        if (!settings.For(item.Module).Enabled) return;
        if (item is { Module: Module.Bluetooth, IsDemo: false } && command == ActivityCommand.OpenSection)
        {
            OpenHub(HubSection.Bluetooth);
            return;
        }
        if (item.Module == Module.Pc && command == ActivityCommand.OpenSection)
        {
            if (item.IsDemo) StartPcDemo(PcDemo.High);
            else OpenHub(HubSection.Pc, directPc: true);
            return;
        }
        if (item.Module == Module.Timely && command == ActivityCommand.OpenSection)
        {
            OpenTimely(item.LessonDay ?? DateTime.Today.DayOfWeek, item.IsDemo);
            return;
        }
        if (item.Module == Module.Mouse && command == ActivityCommand.OpenSection)
        {
            _ = OpenMouseBattery();
            return;
        }
        if (!item.IsDemo && command == ActivityCommand.OpenSection)
        {
            if (item.Module == Module.Weather) OpenHub(HubSection.Weather);
            else if (item.Module == Module.Timer) OpenHub(item.Stopwatch ? HubSection.Stopwatch : HubSection.Timer);
            return;
        }
        if (item.IsDemo) demos[item.Module].Execute(command, item.Id, value);
        else if (item.Module == Module.Timer) clock.Execute(command, item.Id, value);
        else if (real.TryGetValue(item.Module, out var provider)) provider.Execute(command, item.Id, value);
    }

    private void Published(Activity item, bool start)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Published(item, start)); return; }
        if (quitting || !settings.For(item.Module).Enabled) return;
        if (simultaneous is not null && start) { simultaneous.Add(item); return; }
        if (start && item.CompletionSound && !item.IsDemo && settings.TimerSound) sound.Play(settings.SoundVolume);
        if (start) manager.Publish(item);
        else manager.Update(item);
        if (hubShown && item.Module == Module.Volume && hubPage == HubSection.Volume) DrawMedia();
        ScheduleExpiry();
    }

    private void Removed(Module module, string id)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Removed(module, id)); return; }
        manager.Remove(module, id);
        if (hubShown && module == Module.Volume && hubPage == HubSection.Volume) DrawMedia();
        ScheduleExpiry();
    }

    private void MusicSnapshotChanged()
    {
        if (quitting || !hubShown || hubPage != HubSection.Music) return;
        DrawMedia();
        ScheduleProgress();
    }

    private void StartBatch(Module[] modules)
    {
        simultaneous = [];
        try
        {
            foreach (var module in modules) if (settings.For(module).Enabled) demos[module].Start();
            manager.PublishBatch(simultaneous);
        }
        finally { simultaneous = null; }
        ScheduleExpiry();
    }

    private void ViewChanged(ActivityView view)
    {
        if (quitting) return;
        if (view.Transient && (!lastView.Transient || view.Primary?.Key != lastView.Primary?.Key)) hubTiles?.Cancel();
        island.SetView(view);
        RefreshActivation(IslandDisplay());
        ReportHubEvent(view);
        if (hubShown && !hubPreview && (lastView.Transient != view.Transient)) RefreshHubSize();
        if (view is { Transient: true, Primary: { IsDemo: false, CompletionSound: false } } && lastView.Primary?.Key != view.Primary.Key &&
            (view.Primary.SoundOverride is bool requested ? requested && !hidden :
                view.Primary.Module == Module.Mouse ? settings.MouseSound : settings.Sounds))
            sound.Play(settings.SoundVolume);
        lastView = view;
        ScheduleProgress();
    }

    private void ScheduleExpiry()
    {
        expiration.Stop();
        if (manager.Remaining is { } time)
        {
            expiration.Interval = time > TimeSpan.FromMilliseconds(10) ? time : TimeSpan.FromMilliseconds(10);
            expiration.Start();
        }
        ReportDeveloper();
    }

    private void ScheduleDemos()
    {
        var period = TimeSpan.FromMilliseconds(economical ? 1000 : 500);
        if (demoTick.Interval != period) demoTick.Interval = period;
        if (hidden || !demos.Values.Any(d => d.NeedsTicks)) demoTick.Stop();
        else if (!demoTick.IsEnabled)
        {
            tickTime = Stopwatch.GetTimestamp();
            demoTick.Start();
        }
    }

    private void TickDemos()
    {
        var now = Stopwatch.GetTimestamp();
        var seconds = Stopwatch.GetElapsedTime(tickTime, now).TotalSeconds;
        tickTime = now;
        foreach (var demo in demos.Values) demo.Tick(seconds);
    }

    private void ClearDemos()
    {
        if (hubShown && (hubPage == HubSection.Timely && timelyDemoPage || pcDemo is not null)) CloseHub();
        manager.RemoveWhere(a => a.IsDemo);
        foreach (var provider in demos.Values) provider.Reset();
        SetSimulatedFullscreen(false);
        developerWindow?.ResetInputs();
        ScheduleExpiry();
    }

    private void RefreshDisplays()
    {
        var previous = displays;
        displays = DesktopSignals.Displays();
        UpdateDesktop();
        if (!previous.SequenceEqual(displays)) settingsWindow?.Refresh(settings);
    }

    private void SetSimulatedFullscreen(bool active)
    {
        demoFullscreen = active;
        UpdateDesktop();
    }

    private void UpdateDesktop()
    {
        if (quitting) return;
        var target = IslandDisplay();
        UpdateMusicWindow();
        var fullscreen = demoFullscreen || !diagnosticMode && target is not null && DesktopSignals.IsFullscreen(target);
        hidden = paused || settings.HideFullscreen && fullscreen;
        economical = settings.Energy == EnergyMode.Economical || settings.Energy == EnergyMode.Automatic && onBattery;
        if (earbudMonitor is not null) earbudMonitor.Economical = economical;
        UpdateHubDesktop(target, fullscreen);
        island.SetDesktop(target, hidden, paused, economical);
        if (hubShown && hubPage == HubSection.Music) DrawMedia();
        ConfigurePc();
        if (!hidden && hasHidden) RefreshProgress();
        hasHidden = hidden;
        ScheduleProgress();
        ScheduleDemos();
        ReportDeveloper();
    }

    private bool hasHidden;

    private void PowerChanged(int message)
    {
        BluetoothPowerChanged(message);
        if (message is not (7 or 0x12 or 0xA or 0x8013)) return;
        if (hubShown && hubPage == HubSection.Battery) DrawBattery();
        if (message is 7 or 0x12)
        {
            island.RefreshVisibleIdleClock();
            timely?.RefreshPin();
            ConfigurePc(reset: true);
            (real.GetValueOrDefault(Module.Music) as MusicProvider)?.RefreshPolicy();
            clock.Tick();
            ScheduleClock();
        }
        var current = SystemPower.OnBattery;
        if (current == onBattery) return;
        onBattery = current;
        UpdateDesktop();
    }

    private void ScheduleClock()
    {
        clockDeadline.Stop();
        if (clock.UntilCompletion is { } time)
        {
            clockDeadline.Interval = time > TimeSpan.FromMilliseconds(10) ? time : TimeSpan.FromMilliseconds(10);
            clockDeadline.Start();
        }
        RefreshClockWindow();
        if (hubShown && hubPage is HubSection.Timer or HubSection.Stopwatch) DrawClock(hubPage == HubSection.Stopwatch);
        ScheduleProgress();
    }

    private bool VisibleModule(Module module) => !hubShown && !hidden && island.IsVisible &&
        (manager.View.Primary is { IsDemo: false } a && a.Module == module || manager.View.Secondary is { IsDemo: false } b && b.Module == module);

    private bool ShowClockProgress => !hidden && clockWindow is { IsVisible: true, WindowState: not WindowState.Minimized };

    private bool MusicProgressNeeded => VisibleModule(Module.Music) &&
        (manager.View.Primary is { Module: Module.Music, IsDemo: false, Running: true, Progress: not null } ||
         manager.View.Secondary is { Module: Module.Music, IsDemo: false, Running: true, Progress: not null }) ||
        hubShown && hubPage == HubSection.Music && HubMedia() is { Running: true, Progress: not null };

    private bool HubClockVisible => hubShown && hubPage is HubSection.Timer or HubSection.Stopwatch;

    private void ScheduleProgress()
    {
        if (quitting) return;
        var clockVisible = clock.Running && (ShowClockProgress || HubClockVisible || VisibleModule(Module.Timer));
        var period = TimeSpan.FromMilliseconds(economical ? 1000 : 500);
        if (visualTick.Interval != period) visualTick.Interval = period;
        if (clockVisible || MusicProgressNeeded) visualTick.Start();
        else visualTick.Stop();
    }

    private void RefreshProgress()
    {
        if (MusicProgressNeeded && real.GetValueOrDefault(Module.Music) is MusicProvider music) music.RefreshVisibleProgress();
        if (clock.Running && (ShowClockProgress || HubClockVisible || VisibleModule(Module.Timer))) clock.Tick();
        RefreshClockWindow();
        RefreshHubClock();
    }

    private void RefreshClockWindow() { if (ShowClockProgress) clockWindow!.Refresh(); }

    private void TrayCommand(int action)
    {
        switch (action)
        {
            case 1: OpenSettings(); break;
            case 2: OpenDeveloper(); break;
            case 3: case 4: paused = action == 3; tray.Paused = paused; UpdateDesktop(); break;
            case 5: Quit(); break;
            case 6: OpenHub(clock.Active && clock.Stopwatch ? HubSection.Stopwatch : HubSection.Timer); break;
            case 7: if (hubShown && !hubPreview) CloseHub(); else OpenHub(); break;
        }
    }

    private void OpenSettings()
    {
        if (settingsWindow is null)
        {
            settingsWindow = new(settings, ApplySettings, ResetSettings, OpenDeveloper, () => sound.Play(settings.SoundVolume),
                value => tray.SetHubHotkey(value), () => weather?.Refresh(true) ?? Task.CompletedTask, () => weather?.Status, DiscoverPcAdapters, () => OpenHub(HubSection.Pc, directPc: true),
                () => EarbudDevices, TimelyAvailable, MouseBatteryAvailable)
            {
                MusicPreviewSource = () => (real.GetValueOrDefault(Module.Music) as MusicProvider)?.Snapshot
            };
            settingsWindow.Closed += (_, _) => settingsWindow = null;
            settingsWindow.Report(savePending ? "Сохранение…" : "Настройки сохраняются автоматически");
        }
        ShowWindow(settingsWindow);
        UpdateDesktop();
    }

    private void OpenDeveloper()
    {
        if (developerWindow is null)
        {
            developerWindow = new(demos, StartBatch, ClearDemos, demoFullscreen, SetSimulatedFullscreen, StartPcDemo, StartEarbudDemo);
            developerWindow.Closed += (_, _) => { developerWindow = null; if (!quitting) ClearDemos(); };
        }
        ShowWindow(developerWindow);
        UpdateDesktop();
    }

    private void OpenClock()
    {
        if (clockWindow is null)
        {
            clockWindow = new(clock, () => settings.For(Module.Timer).Enabled, OpenSettings);
            clockWindow.IsVisibleChanged += (_, _) => ScheduleProgress();
            clockWindow.StateChanged += (_, _) => { ScheduleProgress(); RefreshClockWindow(); };
            clockWindow.Closed += (_, _) => { clockWindow = null; ScheduleProgress(); };
        }
        ShowWindow(clockWindow);
        UpdateDesktop();
        RefreshProgress();
    }

    private static void ShowWindow(Window window)
    {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void ReportDeveloper() => developerWindow?.Report(manager.View, manager.PendingCount, hidden);

    private void ResetSettings()
    {
        settings = new();
        settingsWindow?.Refresh(settings);
        ApplySettings();
    }

    private void ApplySettings()
    {
        manager.RefreshSettings(settings);
        if (!diagnosticMode) ConfigureTimely();
        foreach (var (module, demo) in demos) if (!settings.For(module).Enabled && demo.Active) demo.Stop();
        if (!settings.For(Module.Timer).Enabled) clock.Close();
        ReconcileProviders();
        (real.GetValueOrDefault(Module.Music) as MusicProvider)?.RefreshPolicy();
        if (!diagnosticMode) ConfigureMouseBattery();
        weather?.Configure(settings, hubShown && hubPage == HubSection.Weather);
        if (!diagnosticMode) tray.SetHubHotkey(settings.HubHotkey);
        island.SetSettings(settings);
        if (!diagnosticMode) ConfigureBluetooth();
        UpdateDesktop();
        if (pcPanel is not null) RefreshPcConfiguration();
        RefreshClockWindow();
        ScheduleExpiry();
        QueueSettingsSave();
    }

    private void QueueSettingsSave()
    {
        savePending = true;
        settingsWindow?.Report("Сохранение…");
        save.Stop();
        save.Start();
    }

    private void Save()
    {
        if (!savePending) return;
        try
        {
            if (!diagnosticMode) StartupRegistration.Set(settings.Autostart);
            store.Save(settings);
            savePending = false;
            settingsWindow?.Report("Настройки сохранены");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            settingsWindow?.Report("Не удалось сохранить настройки · " + ex.Message);
        }
    }

    private void Quit(int result = 0) { quitting = true; Shutdown(result); }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e) { quitting = true; base.OnSessionEnding(e); }

    protected override void OnExit(ExitEventArgs e)
    {
        save?.Stop();
        Save();
        expiration?.Stop();
        demoTick?.Stop();
        clockDeadline?.Stop();
        visualTick?.Stop();
        hubOpen?.Stop(); hubClose?.Stop();
        weather?.Dispose();
        earbudMonitor?.Dispose();
        pcDemoTimer?.Stop();
        pcMonitor?.Dispose();
        StopMouseBattery();
        StopTimely();
        activation?.Unregister(null);
        activateEvent?.Dispose();
        foreach (var provider in real.Values) provider.Dispose();
        foreach (var provider in demos.Values) provider.Dispose();
        musicWindows?.Dispose();
        clock.Dispose();
        tray?.Dispose();
        desktop?.Dispose();
        sound.Dispose();
        if (ownsMutex) mutex?.ReleaseMutex();
        mutex?.Dispose();
        base.OnExit(e);
    }
}
