using System.Diagnostics;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Island.Core;
using Island.Platform;
using Windows.Media;
using Windows.Media.Core;
using MediaPlayer = Windows.Media.Playback.MediaPlayer;
using MediaPlaybackState = Windows.Media.Playback.MediaPlaybackState;
using Activity = Island.Core.Activity;
using Windows.Storage.Streams;

namespace Island;

public partial class App
{
    private async Task RunDiagnostic(string path, string kind)
    {
        var output = new List<string>();
        var result = 0;
        try
        {
            if (kind == "--perf") await Measure(path, output);
            else if (kind == "--pc-smoke") await ProbePc(path, output);
            else if (kind == "--bluetooth-smoke") await ProbeBluetooth(path, output);
            else if (kind == "--design") await ProbeDesign(path, output);
            else if (kind == "--idle-clock-smoke") await ProbeIdleClock(path, output);
            else if (kind == "--music-color-smoke") await ProbeMusicColors(path, output);
            else if (kind == "--track-change-smoke") await ProbeTrackChange(output);
            else if (kind == "--spotify-track-smoke") await ProbeMinimizedSpotify(output);
            else if (kind == "--pointer-check") await ProbePointer(output);
            else if (kind == "--mouse-smoke") await ProbeMouseBattery(output);
            else if (kind == "--timely-smoke") await ProbeTimely(path, output);
            else if (kind == "--components-smoke") await ProbeComponents(path, output);
            else if (kind == "--timely-editor") await ProbeTimelyEditor(path, output);
            else if (kind == "--music-smoke")
            {
                if (musicInitialization is not null) await musicInitialization.WaitAsync(TimeSpan.FromSeconds(8));
                await ProbeWindowsProviders(output);
                Check(output, output.Any(line => line.StartsWith("PASS real pause expiry")), "the real GSMTC fixture completed the expiry scenario");
                await ProbeMusicWindows(output);
            }
            else if (kind == "--hub-smoke") { realSuspended = true; ReconcileProviders(); await ProbeHub(output); }
            else if (kind == "--hub-editor-smoke") await ProbeHubEditor(path, output);
            else await Smoke(output);
        }
        catch (Exception ex) { output.Add("FAIL " + ex); result = 1; }
        File.WriteAllLines(path, output);
        Quit(result);
    }

    private static void Check(List<string> output, bool success, string name)
    {
        if (!success) throw new InvalidOperationException(name);
        output.Add("PASS " + name);
    }

    private async Task ProbeMouseBattery(List<string> log)
    {
        realSuspended = true;
        ReconcileProviders();
        manager.Clear();
        var reply = await MouseWire.Call(MouseWire.AppPipe, new("status"));
        var snapshot = reply?.Charge;
        Check(log, reply?.Accepted == true && snapshot?.ReceiverPresent == true, "MouseBattery status is returned through the real user-only pipe");
        log.Add(snapshot?.IsFresh(DateTimeOffset.Now) == true ? $"PASS real Attack Shark R1 2.4 GHz report · {snapshot.Percent}%" :
            "INFO No fresh physical report during the integration test; the real percent remains unavailable.");
        OpenHub(HubSection.Mouse);
        Check(log, await WaitFor(() => hubPage == HubSection.Mouse && hubBody?.Children.Count >= 5), "MouseBattery status rendered in the Island hub");
        CloseHub();
        var existing = new Activity(Module.Timer, "test-mouse-timer", "Таймер", "", "");
        manager.Publish(existing);
        settings.For(Module.Mouse).Seconds = 1;
        var alert = new MouseRequest("alert", new(Guid.NewGuid(), 10, 10, Demo: true));
        Check(log, (await MouseWire.Call(MouseWire.IslandPipe, alert))?.Accepted == true &&
            manager.View is { Transient: true, Primary: { Module: Module.Mouse, IsDemo: true } }, "explicit demo alert is displayed and acknowledged");
        Check(log, (await MouseWire.Call(MouseWire.IslandPipe, alert))?.Accepted == true && manager.PendingCount == 0,
            "duplicate delivery acknowledged without requeue");
        Check(log, (await MouseWire.Call(MouseWire.AppPipe, new("open")))?.Accepted == true, "notification action opens MouseBattery");
        var restored = await WaitFor(() => manager.View.Primary?.Key == existing.Key);
        Check(log, restored, $"the timer is restored after the alert (primary={manager.View.Primary?.Module}, pending={manager.PendingCount})");
        var disabled = new MouseRequest("alert", new(Guid.NewGuid(), 20, 20, Demo: true));
        settings.For(Module.Mouse).Enabled = false;
        Check(log, (await MouseWire.Call(MouseWire.IslandPipe, disabled))?.Accepted == false, "disabled integration rejects delivery so Windows fallback can run");
    }

    private async Task Smoke(List<string> log)
    {
        Check(log, tray.Registered && displays.Count > 0, "tray registration and display enumeration");
        Exception? mediaFailure = null;
        try { await ProbeMusicWindows(log); }
        catch (InvalidOperationException failure)
        {
            mediaFailure = failure;
            log.Add("FAIL source window: " + failure.Message);
        }
        realSuspended = false;
        ReconcileProviders();
        if (musicInitialization is not null) await musicInitialization.WaitAsync(TimeSpan.FromSeconds(8));
        try { await ProbeWindowsProviders(log); }
        catch (InvalidOperationException failure)
        {
            mediaFailure ??= failure;
            log.Add("FAIL media: " + failure.Message);
        }
        realSuspended = true;
        ReconcileProviders();
        await Task.Delay(750);
        Check(log, !island.IsVisible && !island.IsAnimating, "overlay absent without activities");
        await ProbeHub(log);
        var startInfo = new ProcessStartInfo(Environment.ProcessPath!, "--probe-instance --smoke") { UseShellExecute = false, CreateNoWindow = true };
        using (var process = Process.Start(startInfo)!)
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Check(log, process.ExitCode == 11, "single instance");
        }
        OpenSettings();
        OpenDeveloper();
        OpenClock();
        await Task.Delay(100);
        Check(log, settingsWindow!.IsVisible && developerWindow!.IsVisible && clockWindow!.IsVisible, "settings, developer and clock windows load");
        var clockHandle = new WindowInteropHelper(clockWindow!).Handle;
        Native.SetForegroundWindow(clockHandle);
        await WaitFor(() => Native.GetForegroundWindow() == clockHandle);
        var foreground = Native.GetForegroundWindow();
        settings.Expansion = ExpansionMode.Click;
        island.SetSettings(settings);
        StartBatch([Module.Music, Module.Timer]);
        var window = new WindowInteropHelper(island).Handle;
        var immediateForeground = Native.GetForegroundWindow();
        Check(log, await WaitFor(() => island.IsVisible && manager.View.Secondary is not null && !island.IsAnimating),
            $"pair appears and spring settles (visible={island.IsVisible}, second={manager.View.Secondary?.Module}, moving={island.IsAnimating})");
        var settledForeground = Native.GetForegroundWindow();
        Check(log, immediateForeground == foreground && settledForeground != window,
            $"overlay does not take foreground (before={foreground:X}, after Show={immediateForeground:X}, settled={settledForeground:X}, overlay={window:X})");
        Check(log, (Native.GetWindowLong(window, Native.GwlExStyle) & (Native.ExNoActivate | Native.ExToolWindow)) ==
            (Native.ExNoActivate | Native.ExToolWindow), "overlay has no-activate and tool-window styles");
        await ProbeGlass(window, log);
        SetSimulatedFullscreen(true);
        Check(log, !island.IsVisible && !island.IsAnimating && !visualTick.IsEnabled && !demoTick.IsEnabled, "fullscreen stops overlay and visual clocks");
        SetSimulatedFullscreen(false);
        settings.For(Module.Volume).Seconds = 1;
        StartBatch([Module.Volume]);
        Check(log, manager.View is { Transient: true, Primary.Module: Module.Volume }, "temporary event preempts pair");
        await Task.Delay(1250);
        Check(log, manager.View.Secondary is not null && !manager.View.Transient, "pair restored after timed event");

        settings.For(Module.Timer).Seconds = 1;
        clock.Start(TimeSpan.FromSeconds(1), false);
        developerWindow!.Close();
        Check(log, manager.View.Primary is { Module: Module.Timer, IsDemo: false, Running: true } && manager.View.Secondary is null,
            "closing developer panel removes only demo activities");
        SetSimulatedFullscreen(true);
        await Task.Delay(1130);
        Check(log, manager.View.Primary is { CompletionSound: true, IsDemo: false } && !clock.Active && !island.IsVisible,
            "real timer completes while visual updates are stopped");
        SetSimulatedFullscreen(false);
        await Task.Delay(1700);
        Check(log, !island.IsVisible && !island.IsAnimating && !expiration.IsEnabled && !demoTick.IsEnabled &&
            !visualTick.IsEnabled && !clockDeadline.IsEnabled, "no visible overlay or visual timers at idle");
        if (mediaFailure is not null) throw new InvalidOperationException("Media validation did not complete", mediaFailure);
    }

    private async Task ProbeHub(List<string> log)
    {
        var target = displays[0];
        activationZone!.Place(target, true, settings.TopOffset);
        await Task.Delay(120);
        var centre = new Native.Point { X = target.Bounds.Left + target.Bounds.Width / 2, Y = target.Bounds.Top + (int)((settings.TopOffset + 9) * target.Scale) };
        Check(log, WindowFromPoint(centre) == new WindowInteropHelper(activationZone).Handle &&
            WindowFromPoint(new Native.Point { X = centre.X + (int)(95 * target.Scale), Y = centre.Y }) != new WindowInteropHelper(activationZone).Handle,
            "activation zone is hit-testable only across its small top-centre area");
        activationZone.SignalEntry();
        Check(log, await WaitFor(() => hubShown && hubPreview && island.IsVisible), "hover reveals the previously hidden island after the configured delay");
        CloseHub();
        activationZone.Place(null, false);
        TrayCommand(7);
        Check(log, hubShown && !hubPreview && island.IsVisible, "tray opens main menu inside the existing island window");
        Check(log, tray.SetHubHotkey("Ctrl+Shift+F11") && tray.SetHubHotkey(""), "Windows accepts and releases a configurable global shortcut");

        OpenHub(HubSection.Timer);
        InvokeHub("1 мин");
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        InvokeHub("Запустить");
        Check(log, await WaitFor(() => clock.Active && clock.Running && !clock.Stopwatch && !hubShown) && clock.Duration == TimeSpan.FromMinutes(1),
            "island timer preset starts the existing clock and returns to a compact activity");
        clock.Close();
        OpenHub(HubSection.Stopwatch);
        InvokeHub("Запустить");
        Check(log, await WaitFor(() => clock.Stopwatch && clock.Running), "stopwatch starts inside Island");
        OpenHub(HubSection.Stopwatch);
        InvokeHub("Круг");
        Check(log, await WaitFor(() => clock.Laps.Count == 1), "inline stopwatch records a lap");
        OpenHub();
        var elapsed = clock.Elapsed;
        await Task.Delay(130);
        Check(log, clock.Elapsed > elapsed && clock.Running && hubShown, "navigation leaves the Stopwatch running");
        clock.Close();
        settings.For(Module.Timer).Seconds = 1;
        clock.Start(TimeSpan.FromSeconds(1), false);
        Check(log, await WaitFor(() => hubNotice is { Visibility: Visibility.Visible } && manager.View.Primary?.CompletionSound == true),
            "timer completion remains visible while the main menu stays open");
        await WaitFor(() => !manager.View.Transient);
        settings.For(Module.Timer).Seconds = 4;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var places = await WeatherProvider.Search("Helsinki", timeout.Token);
            var selected = places.FirstOrDefault(x => x.Country.Length > 0 && x.Region.Length > 0);
            Check(log, selected is not null, "Open-Meteo geocoding returns a real city, region and country");
            settings.WeatherPlace = selected;
            OpenHub(HubSection.Weather);
            await weather!.Refresh(force: true);
            if (weather.Data is null) await WaitFor(() => weather.Data is not null || weather.Status == "Данные недоступны");
            Check(log, weather.Data is { Hours.Length: > 0 } fetched && fetched.Place == selected && fetched.Fetched > DateTimeOffset.UtcNow.AddMinutes(-2),
                "real Open-Meteo forecast appears in Island");
            var cached = weather.Data;
            CloseHub(); OpenHub(HubSection.Weather);
            Check(log, ReferenceEquals(cached, weather.Data) && weather.Status != "Обновление…", "reopening a fresh forecast reuses cache");
        }
        catch (System.Net.Http.HttpRequestException ex) { log.Add("INFO weather endpoint unavailable: " + ex.Message); }
        finally { CloseHub(); settings.WeatherPlace = null; weather!.Configure(settings, false); }
        await WaitFor(() => !island.IsVisible && !island.IsAnimating);
    }

    private void InvokeHub(string label)
    {
        var stack = new Stack<DependencyObject>(); stack.Push(hubBody!);
        while (stack.TryPop(out var element))
        {
            if (element is Button button && (Equals(button.Content, label) || System.Windows.Automation.AutomationProperties.GetName(button) == label))
            {
                ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
                return;
            }
            if (element is Panel panel) foreach (UIElement child in panel.Children) stack.Push(child);
        }
        throw new InvalidOperationException("Hub button missing: " + label);
    }

    private async Task ProbeWindowsProviders(List<string> log)
    {
        var battery = SystemPower.Battery();
        var batteryProvider = real.GetValueOrDefault(Module.Battery);
        Check(log, batteryProvider?.Available == battery.Present, battery.Present
            ? $"battery detects real hardware ({battery.Percent}%)" : "battery module remains silent on desktop without battery");
        if (real.GetValueOrDefault(Module.Usb)?.Available == true) log.Add("PASS Windows USB device notification registration");
        else log.Add("INFO Windows USB notifications unavailable on this host");
        if (real.GetValueOrDefault(Module.Volume) is VolumeProvider volume)
            log.Add(volume.Listening && volume.DeviceName is { } device && volume.Level is double level
                ? $"PASS Core Audio endpoint ({level:P0}) and notification registration: {device}"
                : "INFO No readable Core Audio default endpoint on this host");
        if (real.GetValueOrDefault(Module.Music) is not MusicProvider { Available: true } music)
        {
            log.Add("INFO Windows GSMTC service is unavailable on this host");
            return;
        }
        log.Add("PASS GSMTC manager connection");
        // Avoid unrelated hardware events preempting the music card while its render frames are measured.
        foreach (var module in new[] { Module.Volume, Module.Battery, Module.Usb })
        {
            if (!real.Remove(module, out var provider)) continue;
            provider.Dispose();
            manager.RemoveWhere(item => !item.IsDemo && item.Module == module);
        }
        var oldWindowMode = settings.MusicWindow;
        var oldExpansion = settings.Expansion;
        var oldFullscreen = settings.HideFullscreen;
        var oldPause = settings.MusicPause;
        var oldPauseSeconds = settings.MusicPauseSeconds;
        try
        {
            const string title = "Island media validation";
            settings.MusicWindow = MusicWindowMode.Off;
            settings.Expansion = ExpansionMode.Click;
            settings.HideFullscreen = false;
            island.SetSettings(settings);
            UpdateDesktop();
            using var stream = await TestTrack(90);
            using var second = await TestTrack(64);
            using var cover = await TestCover();
            using var media = new MediaPlayer { IsMuted = true };
            media.CommandManager.IsEnabled = false;
            var controls = media.SystemMediaTransportControls;
            controls.IsEnabled = controls.IsPauseEnabled = controls.IsPlayEnabled = controls.IsNextEnabled = controls.IsPreviousEnabled = true;
            var updater = controls.DisplayUpdater;
            updater.Type = MediaPlaybackType.Music;
            updater.MusicProperties.Title = title;
            updater.MusicProperties.Artist = "Island";
            updater.Thumbnail = RandomAccessStreamReference.CreateFromStream(cover);
            updater.Update();
            media.Source = MediaSource.CreateFromStream(stream, "audio/wav");
            var buttons = new ConcurrentQueue<SystemMediaTransportControlsButton>();
            var player = media.PlaybackSession;
            var fixtureClosed = false;
            void PublishTimeline()
            {
                var duration = player.NaturalDuration;
                if (duration <= TimeSpan.Zero) return;
                controls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
                {
                    StartTime = TimeSpan.Zero, EndTime = duration, MaxSeekTime = duration, Position = player.Position
                });
            }
            player.PlaybackStateChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (fixtureClosed) return;
                PublishTimeline();
                if (player.PlaybackState == MediaPlaybackState.Playing) controls.PlaybackStatus = MediaPlaybackStatus.Playing;
                else if (player.PlaybackState == MediaPlaybackState.Paused) controls.PlaybackStatus = MediaPlaybackStatus.Paused;
            });
            controls.ButtonPressed += (_, args) => Dispatcher.BeginInvoke(() =>
            {
                if (fixtureClosed) return;
                buttons.Enqueue(args.Button);
                if (args.Button == SystemMediaTransportControlsButton.Play) media.Play();
                else if (args.Button == SystemMediaTransportControlsButton.Pause) media.Pause();
            });
            controls.PlaybackPositionChangeRequested += (_, args) => Dispatcher.BeginInvoke(() =>
            {
                if (fixtureClosed) return;
                player.Position = args.RequestedPlaybackPosition;
            });
            player.SeekCompleted += (_, _) => Dispatcher.BeginInvoke(() => { if (!fixtureClosed) PublishTimeline(); });
            media.Play();
            if (!await WaitFor(() => Active(title) is { Running: true, Artwork: not null, Progress: not null }))
            {
                fixtureClosed = true;
                log.Add("INFO The actual Windows MediaPlayer test WAV did not become the visible GSMTC session; no foreign transport was invoked");
                return;
            }
            try
            {
                var track = Active(title)!;
                Check(log, player.PlaybackState == MediaPlaybackState.Playing && !track.IsDemo && track.Subtitle == "Island", "real Windows MediaPlayer plays the muted test WAV through live GSMTC");
                Check(log, await WaitFor(() => Active(title)?.Progress > track.Progress), "playing timeline advances");

                Check(log, island.MusicPlaybackButton is null, "compact music capsule has no playback button");
                island.SetExpanded(true);
                Check(log, await WaitFor(() => island.MusicPlaybackButton is { IsVisible: true }), "expanded music transport is a visible button");
                for (var index = 0; index < 12; index++)
                {
                    InvokePlayback();
                    var playing = index % 2 != 0;
                var changed = await WaitFor(() => Active(title)?.Running == playing && player.PlaybackState ==
                    (playing ? MediaPlaybackState.Playing : MediaPlaybackState.Paused));
                Check(log, changed, $"real playback toggle {index + 1} (expanded; player={player.PlaybackState}; fixture={music.ActiveTitle == title}; requests={string.Join(",", buttons)})");
                }

                var previousButtonCount = buttons.Count;
                InvokePlayback();
                InvokePlayback();
                Check(log, await WaitFor(() => buttons.Count >= previousButtonCount + 2 && Active(title)?.Running == true) &&
                    buttons.Skip(previousButtonCount).Take(2).SequenceEqual(new[] { SystemMediaTransportControlsButton.Pause, SystemMediaTransportControlsButton.Play }),
                    "two queued clicks send Pause then Play after system confirmation");

                var commandId = Active(title)!.Id;
                music.Execute(ActivityCommand.Next, commandId);
                music.Execute(ActivityCommand.Previous, commandId);
                Check(log, await WaitFor(() => buttons.Contains(SystemMediaTransportControlsButton.Next) && buttons.Contains(SystemMediaTransportControlsButton.Previous)),
                    "GSMTC routes next and previous through the same command lane");
                settings.MusicPause = MusicPauseMode.Seconds30;
                InvokePlayback();
                Check(log, await WaitFor(() => Active(title) is { Running: false, Artwork: not null } && player.PlaybackState == MediaPlaybackState.Paused), "paused session retains track and artwork");
                Check(log, await WaitFor(() => island.Indicator is { IsFlat: true, IsRendering: false }), "pause draws the terminal flat line and unsubscribes from rendering");
                await Task.Delay(180);
                var pausedProgress = Active(title)!.Progress;
                var pausedId = Active(title)!.Id;
                var pausedDetails = Active(title)!.Details;
                var pausedFrames = island.Indicator!.Frames;
                var pausedAt = Stopwatch.StartNew();
                island.SetExpanded(false);
                await WaitFor(() => island.MusicPlaybackButton is null);
                settings.Expansion = ExpansionMode.Hover;
                island.SetSettings(settings);
                RaisePointer(Mouse.MouseEnterEvent);
                Check(log, await WaitFor(() => island.MusicPlaybackButton is not null), "hover reveals the paused transport");
                RaisePointer(Mouse.MouseLeaveEvent);
                Check(log, await WaitFor(() => island.MusicPlaybackButton is null), "leaving the paused capsule hides playback controls");
                var stationary = true;
                string? pauseFault = null;
                while (pausedAt.Elapsed < TimeSpan.FromSeconds(28))
                {
                    await Task.Delay(500);
                    PublishTimeline();
                    var held = Active(title);
                    var indicator = island.Indicator;
                    if (held is null && music.ActiveTitle != title && music.Snapshot is { Running: true })
                    {
                        log.Add("UNAVAILABLE pause deadline: another playing Windows media session replaced the paused test source");
                        return;
                    }
                    var unchanged = held is { Running: false } && Math.Abs((held.Progress ?? 0) - (pausedProgress ?? 0)) <= .0005 && held.Details == pausedDetails &&
                        indicator is { IsFlat: true, IsRendering: false } && indicator.Frames == pausedFrames && !visualTick.IsEnabled;
                    stationary &= unchanged;
                    if (!unchanged) pauseFault ??= $"fixture={held is not null}; source held={music.ActiveTitle == title}; primary={manager.View.Primary?.Module}; playback={held?.Running}; time={held?.Details}; expected={pausedDetails}; flat={indicator?.IsFlat}; frames={indicator?.Frames}/{pausedFrames}; timer={visualTick.IsEnabled}";
                }
                Check(log, stationary && player.PlaybackState == MediaPlaybackState.Paused,
                    "real pause stays static with hover and repeated system timeline events until the deadline" + (pauseFault is null ? "" : " (" + pauseFault + ")"));
                Check(log, await WaitFor(() => Active(title) is null) &&
                    music.Snapshot is { Running: false, Artwork: not null } retainedTrack && retainedTrack.Id == pausedId,
                    "real pause expiry hides the automatic card while retaining the live session and artwork");
                await OpenMusicFromMenu();
                Check(log, hubMedia?.Indicator is { IsRendering: false } && !visualTick.IsEnabled && music.Snapshot!.Details == pausedDetails,
                    "manual panel stays stationary after the pause deadline");
                Check(log, music.Snapshot!.Controls.HasFlag(ActivityControls.Seek), "Windows MediaPlayer exposes paused seeking");
                music.Execute(ActivityCommand.SetLevel, music.Snapshot!.Id, .25);
                Check(log, await WaitFor(() => music.Snapshot is { Running: false, Progress: > .24 and < .26 } &&
                    Math.Abs(player.Position.TotalSeconds - 22.5) < 1), "seek updates native and displayed position while paused");
                InvokeHubPlayback();
                Check(log, await WaitFor(() => Active(title)?.Running == true && player.PlaybackState == MediaPlaybackState.Playing &&
                    hubMedia?.Indicator is { IsRendering: true } && visualTick.IsEnabled), "menu Play after 30 seconds restores real playback, animation and progress");
                CloseHub();
                settings.MusicPause = MusicPauseMode.Custom;
                settings.MusicPauseSeconds = 1;
                for (var attempt = 1; attempt <= 2; attempt++)
                {
                    media.Pause();
                    Check(log, await WaitFor(() => music.Snapshot is { Running: false }) &&
                        await WaitFor(() => Active(title) is null), $"new pause expires on cycle {attempt}");
                    await OpenMusicFromMenu();
                    InvokeHubPlayback();
                    Check(log, await WaitFor(() => Active(title)?.Running == true && player.PlaybackState == MediaPlaybackState.Playing),
                        $"menu resumes the same session on cycle {attempt}");
                    CloseHub();
                }
                manager.SetMusicHidden(true);
                Check(log, Active(title) is null, "source-window filter suppresses the automatic card");
                await OpenMusicFromMenu();
                Check(log, hubMedia?.PlaybackButton is { IsEnabled: true }, "the window filter does not suppress manual controls");
                CloseHub();
                Check(log, Active(title) is null, "closing manual music leaves normal source hiding in effect");
                manager.SetMusicHidden(false);
                settings.MusicPause = oldPause;
                media.Pause();
                await WaitFor(() => Active(title)?.Running == false);
                media.Play();
                Check(log, await WaitFor(() => Active(title)?.Running == true && player.PlaybackState == MediaPlaybackState.Playing),
                    $"play from the source updates Island (player={player.PlaybackState}, selected fixture={music.ActiveTitle == title})");
                media.Pause();
                Check(log, await WaitFor(() => Active(title)?.Running == false), "pause from the source updates Island");
                const string secondTitle = "Island media validation second track";
                updater.MusicProperties.Title = secondTitle;
                media.Source = MediaSource.CreateFromStream(second, "audio/wav");
                updater.Update();
                media.Play();
                Check(log, await WaitFor(() => Active(secondTitle) is { Running: true } next && next.Details.EndsWith("01:04") && next.Progress < .1),
                    "second real track resets duration and progress");
                media.Pause();
                Check(log, await WaitFor(() => music.Snapshot is { Running: false, Title: secondTitle }), "source pause keeps the updated track");
                var completion = @"Local\Island.TestMedia." + Guid.NewGuid().ToString("N");
                var alternateSelected = false;
                using (var done = new EventWaitHandle(false, EventResetMode.ManualReset, completion))
                using (var alternate = Process.Start(new ProcessStartInfo(
                    Environment.GetEnvironmentVariable("ISLAND_GSMTC_TEST_FIXTURE") ?? Environment.ProcessPath!)
                    { ArgumentList = { "--music-fixture", completion }, UseShellExecute = false })!)
                {
                    try
                    {
                        alternateSelected = await WaitFor(() => music.Snapshot is { Running: true, Title: AlternateTrackTitle });
                        if (alternateSelected)
                            log.Add("PASS new playing GSMTC session in a separate Windows process replaces the paused source");
                        else
                        {
                            var roster = await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                            var alternateListed = false;
                            foreach (var session in roster.GetSessions())
                            {
                                var properties = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1));
                                if (properties?.Title == AlternateTrackTitle) { alternateListed = true; break; }
                            }
                            Check(log, !alternateListed, "the alternate session is not independently published by Windows");
                            log.Add("INFO Alternate source switch unavailable on this Windows fixture");
                        }
                    }
                    finally
                    {
                        done.Set();
                        await alternate.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));
                    }
                }
                if (alternateSelected)
                    Check(log, await WaitFor(() => music.ActiveTitle != AlternateTrackTitle),
                        "closing the alternate session clears its metadata");
                media.Play();
                Check(log, await WaitFor(() => Active(secondTitle)?.Running == true), "the original session becomes current again");
                media.Pause();
                Check(log, await WaitFor(() => music.Snapshot is { Title: secondTitle, Running: false }), "the paused source is still available manually");
                fixtureClosed = true;
                controls.PlaybackStatus = MediaPlaybackStatus.Closed;
                controls.IsEnabled = false;
                await OpenMusicFromMenu();
                Check(log, await WaitFor(() => music.ActiveTitle != secondTitle), "closed player is removed from the manual panel");
                if (music.Snapshot is null)
                    Check(log, hubMedia is null && hubBody?.Children.OfType<TextBlock>().Any(t => t.Text == "Нет активных медиасессий") == true,
                        "manual music shows an empty state without controls");
                CloseHub();
            }
            finally { fixtureClosed = true; }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or NotSupportedException)
        {
            log.Add($"INFO Windows MediaPlayer fixture unavailable (0x{ex.HResult:X8})");
        }
        finally
        {
            settings.MusicWindow = oldWindowMode;
            settings.Expansion = oldExpansion;
            settings.HideFullscreen = oldFullscreen;
            settings.MusicPause = oldPause;
            settings.MusicPauseSeconds = oldPauseSeconds;
            island.SetSettings(settings);
            UpdateDesktop();
        }

        Activity? Active(string title) => new[] { manager.View.Primary, manager.View.Secondary }.FirstOrDefault(a => a?.Title == title);
        async Task OpenMusicFromMenu()
        {
            OpenHub();
            InvokeHub("Музыка");
            if (!await WaitFor(() => hubShown && hubPage == HubSection.Music))
                throw new InvalidOperationException("Music section did not open");
        }
        void InvokeHubPlayback()
        {
            if (hubMedia?.PlaybackButton is not { IsEnabled: true } button)
                throw new InvalidOperationException("No enabled playback button in the music menu");
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        }
        void InvokePlayback()
        {
            if (island.MusicPlaybackButton is not { IsVisible: true, IsEnabled: true } button)
                throw new InvalidOperationException("No enabled playback button in the music capsule");
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        }
        void RaisePointer(RoutedEvent what)
        {
            DependencyObject? target = island.Indicator;
            while (target is Visual && target is not Border) target = VisualTreeHelper.GetParent(target);
            ((Border)target!).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = what });
        }
    }

    private const string AlternateTrackTitle = "Island media validation alternate session";

    private async Task RunMusicFixture(string completion)
    {
        try
        {
            using var done = EventWaitHandle.OpenExisting(completion);
            using var stream = await TestTrack(42);
            using var alternate = new MediaPlayer { IsMuted = true };
            alternate.CommandManager.IsEnabled = false;
            var controls = alternate.SystemMediaTransportControls;
            controls.IsEnabled = controls.IsPlayEnabled = true;
            controls.DisplayUpdater.Type = MediaPlaybackType.Music;
            controls.DisplayUpdater.MusicProperties.Title = AlternateTrackTitle;
            controls.DisplayUpdater.Update();
            alternate.Source = MediaSource.CreateFromStream(stream, "audio/wav");
            alternate.Play();
            if (!await WaitFor(() => alternate.PlaybackSession.PlaybackState == MediaPlaybackState.Playing))
            { Shutdown(1); return; }
            controls.PlaybackStatus = MediaPlaybackStatus.Playing;
            await Task.Run(() => done.WaitOne(TimeSpan.FromSeconds(12)));
            controls.IsEnabled = false;
            Shutdown();
        }
        catch (Exception ex) when (ex is COMException or WaitHandleCannotBeOpenedException) { Shutdown(1); }
    }

    private async Task ProbeMusicWindows(List<string> log)
    {
        var target = displays[0];
        var area = target.Bounds;
        var source = Environment.ProcessPath!;
        var outside = target with { Bounds = new Native.Rect { Left = area.Right + 100, Top = area.Top, Right = area.Right + 650, Bottom = area.Bottom } };
        var fixture = new Window { Width = 260, Height = 190, Topmost = true, Title = "Music source validation" };
        using var probe = new MusicWindows(Dispatcher);
        var hiddenByProbe = false;
        probe.Changed += value => hiddenByProbe = value;
        fixture.Show();
        var handle = new WindowInteropHelper(fixture).Handle;
        Native.SetWindowPos(handle, Native.Topmost, area.Left + 120, area.Top + 85, 270, 200, Native.NoActivate);
        try
        {
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            probe.SetTarget(source, target, MusicWindowMode.Visible);
            Check(log, await WaitFor(() => hiddenByProbe), "native source window matches on the Island monitor");
            fixture.WindowState = WindowState.Minimized;
            Check(log, await WaitFor(() => !hiddenByProbe), "minimization makes music eligible again");
            fixture.WindowState = WindowState.Normal;
            Check(log, await WaitFor(() => hiddenByProbe), "restoring source window hides its activity");
            probe.SetTarget(source, outside, MusicWindowMode.Visible);
            Check(log, await WaitFor(() => !hiddenByProbe), "source on a different monitor rectangle stays eligible");
            probe.SetTarget(source, target, MusicWindowMode.Visible);
            Check(log, await WaitFor(() => hiddenByProbe), "switching back restores window matching");
            if (displays.Count > 1)
            {
                var other = displays[1].Bounds;
                Native.SetWindowPos(handle, Native.Topmost, other.Left + 120, other.Top + 85, 270, 200, Native.NoActivate);
                Check(log, await WaitFor(() => !hiddenByProbe), "moving the source to a second physical display releases the filter");
                Native.SetWindowPos(handle, Native.Topmost, area.Left + 120, area.Top + 85, 270, 200, Native.NoActivate);
                Check(log, await WaitFor(() => hiddenByProbe), "moving the source back reapplies the filter");
            }
            else log.Add("INFO One physical display; alternate monitor rectangle tested");
            Check(log, !MusicWindows.IsVisible("island-validation-unrelated.exe", target, MusicWindowMode.Visible) &&
                !MusicWindows.IsVisible(source, target, MusicWindowMode.Off), "unrelated windows or disabled filtering leave music eligible");
            fixture.Hide();
            Check(log, await WaitFor(() => !hiddenByProbe), "hidden source releases the filter");
            Check(log, MusicWindows.Browser("Chrome.exe") && MusicWindows.Browser("Microsoft.MicrosoftEdge_8wekyb3d8bbwe!App") &&
                !MusicWindows.HasVisibleArea(area, [area]) && MusicWindows.HasVisibleArea(area, []), "browser fallback and covered-window geometry");
        }
        finally { fixture.Close(); }
    }

    private static async Task<bool> WaitFor(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 30 && !condition(); attempt++) await Task.Delay(100);
        return condition();
    }

    private static async Task<InMemoryRandomAccessStream> TestTrack(int seconds)
    {
        var samples = 8000 * seconds;
        using var buffer = new MemoryStream();
        using (var wave = new BinaryWriter(buffer, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            wave.Write("RIFF"u8); wave.Write(36 + samples * 2); wave.Write("WAVEfmt "u8); wave.Write(16);
            wave.Write((short)1); wave.Write((short)1); wave.Write(8000); wave.Write(16000);
            wave.Write((short)2); wave.Write((short)16); wave.Write("data"u8); wave.Write(samples * 2);
            wave.Write(new byte[samples * 2]);
        }
        return await ToRandomAccess(buffer.ToArray());
    }

    private static async Task<InMemoryRandomAccessStream> TestCover()
    {
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 70, 130, 195, 255 }, 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return await ToRandomAccess(buffer.ToArray());
    }

    private static async Task<InMemoryRandomAccessStream> ToRandomAccess(byte[] data)
    {
        var stream = new InMemoryRandomAccessStream();
        try
        {
            using var writer = new DataWriter(stream);
            writer.WriteBytes(data);
            await writer.StoreAsync();
            writer.DetachStream();
            stream.Seek(0);
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private async Task ProbeGlass(IntPtr overlay, List<string> log)
    {
        const uint reference = 0x009A2C60;
        Native.GetWindowRect(overlay, out var area);
        var priorOffset = settings.TopOffset;
        if (Native.GetCursorPos(out var pointer) && pointer.X >= area.Left - 30 && pointer.X < area.Right + 30 &&
            pointer.Y >= area.Top - 45 && pointer.Y < area.Top + 64)
        {
            // Sample away from the pointer and any desktop cursor highlight after the physical input check.
            settings.TopOffset = priorOffset + 92;
            island.SetSettings(settings);
            await Task.Delay(120);
            Native.GetWindowRect(overlay, out area);
        }
        var backdrop = new Window
        {
            Title = "Island validation background", WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            ShowActivated = false, ResizeMode = ResizeMode.NoResize, Topmost = true,
            Background = new SolidColorBrush(Color.FromRgb(96, 44, 154))
        };
        backdrop.Show();
        settings.Expansion = ExpansionMode.Click;
        var underneath = new WindowInteropHelper(backdrop).Handle;
        Native.SetWindowPos(underneath, Native.Topmost, area.Left - 160, area.Top, area.Width + 320, area.Height + 120, Native.NoActivate);
        Native.SetWindowPos(overlay, Native.Topmost, 0, 0, 0, 0, Native.NoActivate | 3);
        try
        {
            await Task.Delay(120);
            Check(log, Pixel(island.CoveragePoints().Bottom) == reference, "desktop compositing probe sees the reference window");
            foreach (var theme in Enum.GetValues<IslandTheme>())
            {
                settings.Theme = theme;
                island.SetSettings(settings);
                await Task.Delay(120);
                VerifyCoverage($"{theme} split material, rounded corner and gap", true);
            }

            demos[Module.Music].Stop();
            await Task.Delay(700);
            foreach (var theme in Enum.GetValues<IslandTheme>())
            {
                settings.Theme = theme;
                island.SetSettings(settings);
                await Task.Delay(85);
                VerifyCoverage($"{theme} compact material and click-through", false);
                island.SetExpanded(true);
                await Task.Delay(700);
                VerifyCoverage($"{theme} expanded material and click-through", false);
                island.SetExpanded(false);
                await Task.Delay(700);
            }
            island.SetExpanded(true);
            await Task.Delay(65);
            settings.Scale = 1.22;
            settings.Theme = IslandTheme.ClearGlass;
            island.SetSettings(settings);
            await Task.Delay(55);
            VerifyCoverage("animated resize and material change stay clipped", false);
            settings.Scale = 1;
            island.SetExpanded(false);
            island.SetSettings(settings);
            StartBatch([Module.Music]);
            demos[Module.Timer].Stop();
            await Task.Delay(700);
            demos[Module.Music].Execute(ActivityCommand.Toggle, "demo");
            var indicator = island.Indicator!;
            foreach (var theme in Enum.GetValues<IslandTheme>())
            {
                settings.Theme = theme;
                island.SetSettings(settings);
                foreach (var expanded in new[] { false, true })
                {
                    island.SetExpanded(expanded);
                    await Task.Delay(700);
                    var frame = indicator.Frames;
                    var before = island.CoveragePoints();
                    var measure = Stopwatch.StartNew();
                    await Task.Delay(400);
                    var rate = (indicator.Frames - frame) / measure.Elapsed.TotalSeconds;
                    Check(log, rate > 10 && island.CoveragePoints().Equals(before) && ReferenceEquals(indicator, island.Indicator),
                        $"{theme} {(expanded ? "expanded" : "compact")} equalizer has stable geometry ({rate:F0} draw updates/s)");
                    if (expanded)
                        Check(log, island.MusicPlaybackButton is { Content: Island.UI.PlaybackGlyph, Background: SolidColorBrush surface } &&
                            surface.Color == Color.FromRgb(52, 59, 75), $"{theme} expanded playback glyph retains its dark contrast surface");
                    else Check(log, island.MusicPlaybackButton is null, $"{theme} compact capsule has no playback button");
                }
            }
            demos[Module.Music].Execute(ActivityCommand.Toggle, "demo");
            Check(log, indicator.IsRendering && indicator.Strength > 0, "equalizer eases down after pause");
            await Task.Delay(500);
            Check(log, !indicator.IsRendering && indicator.Strength == 0, "equalizer stops at rest");
            demos[Module.Music].Execute(ActivityCommand.Toggle, "demo");
            Check(log, indicator.IsRendering && indicator.Strength == 0, "equalizer resumes from rest without replacing the indicator");
            island.SetExpanded(false);
            StartBatch([Module.Timer]);
        }
        finally
        {
            backdrop.Close();
            if (settings.TopOffset != priorOffset) { settings.TopOffset = priorOffset; island.SetSettings(settings); }
        }

        void VerifyCoverage(string name, bool split)
        {
            DwmFlush();
            var (inside, corner, bottom, gap) = island.CoveragePoints();
            var diagnostic = $" [inside={Pixel(inside):X8} corner={Pixel(corner):X8} bottom={Pixel(bottom):X8} hit={WindowFromPoint(bottom):X}" +
                $" expected={underneath:X}{(gap is { } p ? $" gap={Pixel(p):X8} gap-hit={WindowFromPoint(p):X}" : "")} ]";
            Check(log, Pixel(inside) != reference && WindowFromPoint(inside) == overlay &&
                Pixel(corner) == reference && WindowFromPoint(corner) == underneath &&
                Pixel(bottom) == reference && WindowFromPoint(bottom) == underneath &&
                (!split || gap is { } point && Pixel(point) == reference && WindowFromPoint(point) == underneath), name + diagnostic);
        }
    }

    private async Task Measure(string path, List<string> log)
    {
        using var process = Process.GetCurrentProcess();
        if (musicInitialization is not null) await musicInitialization.WaitAsync(TimeSpan.FromSeconds(8));
        log.Add("INFO Native media and hardware providers suspended to keep the visual scenarios repeatable");
        realSuspended = true;
        ReconcileProviders();
        settings.Energy = EnergyMode.Normal;
        settings.Theme = IslandTheme.ClearGlass;
        island.SetSettings(settings);
        UpdateDesktop();
        log.Add($"INFO pid={process.Id}; logical_cpus={Environment.ProcessorCount}; render_tier={RenderCapability.Tier >> 16}; WPF; Windows {Environment.OSVersion.Version}");
        Check(log, await WaitFor(() => island.IsResting && !island.IsAnimating), "idle capsule has finished its transition");
        await Task.Delay(1500);
        await Sample("idle");
        Check(log, island.IsResting && !island.IsAnimating && !visualTick.IsEnabled, "idle capsule remains static throughout the measurement");
        StartBatch([Module.Music, Module.Timer]);
        demos[Module.Music].Execute(ActivityCommand.Toggle, "demo");
        await Task.Delay(750);
        if (!island.IsVisible) throw new InvalidOperationException("Active overlay not visible during performance test");
        await Sample("glass-active");
        SetSimulatedFullscreen(true);
        await Task.Delay(400);
        await Sample("fullscreen-hidden");
        SetSimulatedFullscreen(false);
        settings.Energy = EnergyMode.Economical;
        UpdateDesktop();
        await Task.Delay(750);
        await Sample("glass-economical");
        OpenHub();
        await Task.Delay(750);
        await Sample("hub-static");
        CloseHub();
        File.WriteAllText(path + ".phase", "switching");

        var managedBefore = GC.GetTotalMemory(forceFullCollection: true);
        process.Refresh();
        var before = process.WorkingSet64;
        var switchTimer = Stopwatch.StartNew();
        for (var index = 0; index < 48; index++)
        {
            if (index % 2 == 0) StartBatch([Module.Music, Module.Timer]);
            else demos[Module.Music].Stop();
            settings.Theme = (IslandTheme)(index % 3);
            island.SetSettings(settings);
            island.SetExpanded(index % 2 == 0);
            await Task.Delay(30);
        }
        ClearDemos();
        await Task.Delay(750);
        var managedAfter = GC.GetTotalMemory(forceFullCollection: true);
        process.Refresh();
        log.Add(FormattableString.Invariant($"48 interrupted transitions over {switchTimer.Elapsed.TotalSeconds:F2}s incl. settling: working set {MiB(before):F1} -> {MiB(process.WorkingSet64):F1} MiB; managed heap {MiB(managedBefore):F2} -> {MiB(managedAfter):F2} MiB"));
        Check(log, island.IsResting && !island.IsAnimating && !visualTick.IsEnabled && !demoTick.IsEnabled, "performance scenario returns to static idle capsule");
        File.WriteAllText(path + ".phase", "done");

        async Task Sample(string label)
        {
            File.WriteAllText(path + ".phase", label);
            process.Refresh();
            var startCpu = process.TotalProcessorTime;
            var time = Stopwatch.StartNew();
            await Task.Delay(TimeSpan.FromSeconds(6));
            process.Refresh();
            var cpu = (process.TotalProcessorTime - startCpu).TotalMilliseconds * 100 / time.Elapsed.TotalMilliseconds;
            log.Add(string.Create(CultureInfo.InvariantCulture, $"{label}: {time.Elapsed.TotalSeconds:F2}s; CPU {cpu / Environment.ProcessorCount:F3}% total / {cpu:F3}% one core; working set {MiB(process.WorkingSet64):F1} MiB; private commit {MiB(process.PrivateMemorySize64):F1} MiB"));
        }
    }

    private static double MiB(long bytes) => bytes / 1048576d;

    private static uint Pixel(Native.Point point)
    {
        var dc = GetDC(IntPtr.Zero);
        try { return GetPixel(dc, point.X, point.Y); }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Native.Point point);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
