using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Island.Core;
using Island.Platform;

namespace Island;

public partial class App
{
    private async Task ProbePc(string path, List<string> log)
    {
        var destination = Path.Combine(Path.GetDirectoryName(path)!, "pc-visuals");
        Directory.CreateDirectory(destination);
        realSuspended = true;
        ReconcileProviders();
        manager.Clear();
        settings.Energy = EnergyMode.Normal;
        settings.Theme = IslandTheme.ClearGlass;
        settings.DisplayMode = IslandDisplayMode.Capsule;
        settings.Expansion = ExpansionMode.Click;
        ApplySettings();
        var monitor = pcMonitor!;
        var display = IslandDisplay();
        var adapters = await DiscoverPcAdapters();
        log.Add($"INFO Windows {Environment.OSVersion.Version}; CPUs {Environment.ProcessorCount}; WPF tier {RenderCapability.Tier >> 16}; display {display?.Bounds.Width}×{display?.Bounds.Height}, DPI scale {display?.Scale}; Clear Glass, normal energy, 1 s; unrelated activity providers suspended");
        foreach (var adapter in adapters)
            log.Add($"INFO DXGI {adapter.Name}; LUID 0x{adapter.Luid:X16}; dedicated {MiB((long)adapter.DedicatedBytes):F0} MiB");

        using var process = Process.GetCurrentProcess();
        using var gpu = new PcPerformanceCounters();
        var engines = await Task.Run(() => gpu.Add(PcWindowsReader.GpuEnginePath));
        Check(log, await WaitFor(() => !monitor.Running && island.IsResting && !island.IsAnimating && !visualTick.IsEnabled),
            "default compact idle, PC collector is stopped");
        await MeasurePc("idle", 20);

        OpenHub(HubSection.Pc);
        Check(log, await WaitFor(() => pcCurrent is { Cpu: not null, Ram: not null }), "live CPU and RAM");
        if (adapters.Length > 0)
            log.Add(await WaitFor(() => pcCurrent?.Gpu is not null) ? "PASS live GPU usage matched by LUID" : "UNAVAILABLE live GPU counters did not return a valid sample");
        var system = pcCurrent!;
        log.Add(FormattableString.Invariant($"INFO {system.Time:O}; {system.Hardware.Cpu}; {system.Hardware.Cores} cores / {system.Hardware.Threads} threads; CPU {system.Cpu:F1}%; Windows clock {system.Mhz} MHz; RAM {system.Ram:F1}% {system.UsedRam}/{system.UsableRam}/{system.Hardware.InstalledBytes} bytes used/usable/installed; GPU {system.Gpu:F1}%, {system.UsedVram} bytes dedicated used, {system.GpuTemperature:F1} °C"));
        await Task.Delay(3000);
        await MeasurePc("expanded", 20);

        settings.Pc.Pinned = true;
        ApplySettings();
        CloseHub();
        Check(log, await WaitFor(() => manager.View.Primary?.Pc is not null && !island.IsAnimating), "compact cap restores after closing the panel");
        await MeasurePc("pinned", 20);
        settings.Pc.Pinned = false;
        settings.DisplayMode = IslandDisplayMode.Activities;
        ApplySettings();
        Check(log, await WaitFor(() => !island.IsVisible && !monitor.Running), "unpinning hides the window and stops PC collection");
        var hiddenCount = pcSamples;
        await MeasurePc("hidden", 20);
        Check(log, pcSamples == hiddenCount, "hidden unpinned PC without warnings delivered zero samples");

        OpenHub(HubSection.Pc);
        Check(log, await WaitFor(() => pcSamples > hiddenCount && monitor.History.Latest?.BreakBefore == true),
            "reopening preserves history and begins a new segment");
        var resumed = pcSamples;
        PowerChanged(7);
        Check(log, await WaitFor(() => pcSamples > resumed && monitor.History.Latest?.BreakBefore == true), "resume message primes fresh counters");
        settings.Pc.HistorySeconds = 30;
        ApplySettings();
        await Task.Delay(400);
        Check(log, store.Load().Pc.HistorySeconds == 30, "automatic save restores the selected history period");
        await WaitFor(() => pcCurrent?.Cpu is not null);
        foreach (var theme in Enum.GetValues<IslandTheme>())
        {
            settings.Theme = theme;
            island.SetSettings(settings);
            await Shot("expanded-" + theme);
        }
        settings.Scale = 1.25;
        island.SetSettings(settings);
        RefreshHubSize();
        await Shot("expanded-TintedGlass-125");
        settings.Scale = 1;
        settings.Pc.Pinned = true;
        ApplySettings();
        CloseHub();
        Check(log, await WaitFor(() => pcCurrent?.Cpu is not null), "compact readouts remain available when the view closes");
        foreach (var theme in Enum.GetValues<IslandTheme>())
        {
            settings.Theme = theme;
            island.SetSettings(settings);
            await Shot("compact-" + theme);
        }
        settings.Pc.Pinned = false;
        settings.Theme = IslandTheme.ClearGlass;
        ApplySettings();
        OpenHub();
        await Shot("main-menu");
        OpenHub(HubSection.Pc);

        var ramWarning = settings.Pc.RamWarning;
        ramWarning.Enabled = true;
        ramWarning.Threshold = 1;
        ramWarning.SustainedSeconds = 1;
        ApplySettings();
        CloseHub();
        var background = pcSamples;
        await Task.Delay(5900);
        Check(log, monitor.Running && pcSamples - background is 1 or 2, "hidden warnings sample at 5 seconds");
        Check(log, manager.View is { Transient: true, Primary.Id: "pc-notice-Ram", Primary.IsDemo: false },
            "real RAM readings trigger a warning with a deliberately low diagnostic threshold");
        ramWarning.Enabled = false;
        settings.Pc.Pinned = true;
        ApplySettings();
        StartPcDemo(PcDemo.Warning);
        Check(log, manager.View is { Transient: true, Primary.IsDemo: true, Primary.Module: Module.Pc },
            "PC demo warning takes the transient slot");
        await Shot("warning");
        Check(log, await WaitForPointer(() => manager.View.Primary?.Pc is not null), "transient warning restores the pinned PC");
        SetSimulatedFullscreen(true);
        Check(log, !island.IsVisible && !monitor.Running, "fullscreen hides the pinned PC and pauses sampling");
        SetSimulatedFullscreen(false);
        settings.Pc.Pinned = false;
        ApplySettings();
        StartPcDemo(PcDemo.Unavailable);
        await Shot("unavailable-demo");
        CloseHub();

        var before = GC.GetTotalMemory(true);
        for (var i = 0; i < 18; i++)
        {
            StartPcDemo(PcDemo.Wave);
            await Task.Delay(75);
            CloseHub();
            await Task.Delay(75);
        }
        await Task.Delay(600);
        var after = GC.GetTotalMemory(true);
        log.Add(FormattableString.Invariant($"INFO 18 interrupted opens, peak history capacity 601; managed heap {MiB(before):F2} → {MiB(after):F2} MiB after full GC"));
        Check(log, !monitor.Running && pcDemoTimer?.IsEnabled != true && pcPanel is null, "closing releases the demo animation and collector");
        OpenSettings();
        settingsWindow!.ShowPcSettings();
        await Task.Delay(350);
        Save(settingsWindow, Path.Combine(destination, "settings.png"), 96);
        settingsWindow.Close();

        async Task Shot(string name)
        {
            Check(log, await WaitFor(() => island.IsVisible && !island.IsAnimating), name + " reached a settled layout");
            island.UpdateLayout();
            island.SaveVisual(Path.Combine(destination, name + ".png"));
        }

        async Task MeasurePc(string phase, int seconds)
        {
            File.WriteAllText(path + ".phase", phase);
            await Task.Delay(900);
            await Task.Run(gpu.Collect);
            process.Refresh();
            var startCpu = process.TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            var gpuSamples = new List<double>();
            for (var interval = 0; interval < seconds / 2; interval++)
            {
                await Task.Delay(2000);
                var load = await Task.Run(() => gpu.Collect() ? gpu.ReadGpuLoad(engines, null, process.Id) : null);
                if (load is double value) gpuSamples.Add(value);
                if (phase == "idle" && (!island.IsResting || island.IsAnimating || visualTick.IsEnabled || monitor.Running) ||
                    phase == "hidden" && island.IsVisible)
                    throw new InvalidOperationException($"{phase} was interrupted by an external activity");
            }
            process.Refresh();
            var elapsed = watch.Elapsed.TotalSeconds;
            var cpu = (process.TotalProcessorTime - startCpu).TotalSeconds * 100 / elapsed / Environment.ProcessorCount;
            var gpuSummary = gpuSamples.Count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{gpuSamples.Average():F3}% avg / {gpuSamples.Max():F3}% peak, {gpuSamples.Count}/{seconds / 2} samples")
                : "unavailable (no valid per-process engine instances)";
            log.Add(string.Create(CultureInfo.InvariantCulture, $"{phase}: {elapsed:F2} s; CPU {cpu:F3}%; GPU {gpuSummary}; working set {MiB(process.WorkingSet64):F1} MiB; private commit {MiB(process.PrivateMemorySize64):F1} MiB"));
            File.WriteAllLines(path, log);
        }
    }
}
