using System.Windows.Threading;
using Island.Core;
using Island.Platform;
using Island.UI;

namespace Island;

public partial class App
{
    private const string PcPinnedId = "pc-pinned";
    private PcMonitor? pcMonitor;
    private PcPanel? pcPanel;
    private readonly TimeProvider pcTime = TimeProvider.System;
    private readonly Dictionary<PcResource, PcWarningGate> pcWarnings =
        Enum.GetValues<PcResource>().ToDictionary(resource => resource, _ => new PcWarningGate());
    private string? monitoredGpu;
    private ulong? lastGpuLuid;
    private PcSample? pcCurrent;
    private bool pcPinPublished;
    private PcDemo? pcDemo;
    private PcHistory? pcDemoHistory;
    private DispatcherTimer? pcDemoTimer;
    private Task<PcAdapter[]>? pcAdapterDiscovery;
    private int pcSamples;

    private void InitPc()
    {
        pcMonitor = new(Dispatcher);
        pcMonitor.Sampled += PcSampled;
    }

    private void ConfigurePc(bool reset = false)
    {
        if (pcMonitor is null || quitting) return;
        var configuration = settings.Pc;
        var enabled = settings.For(Module.Pc).Enabled;
        if (!enabled && hubPage == HubSection.Pc) OpenHub();

        if (monitoredGpu != configuration.GpuId || reset)
        {
            if (monitoredGpu != configuration.GpuId)
            {
                pcWarnings[PcResource.Gpu] = new();
                lastGpuLuid = null;
                manager.Remove(Module.Pc, PcNoticeId(PcResource.Gpu));
            }
            monitoredGpu = configuration.GpuId;
            pcCurrent = null;
        }
        foreach (var resource in configuration.Order)
            if (!enabled || !configuration.Warning(resource).Enabled)
            {
                if (!enabled) pcWarnings[resource] = new();
                else pcWarnings[resource].Observe(null, pcTime.GetTimestamp(), pcTime, configuration.Warning(resource));
                var id = PcNoticeId(resource);
                if (manager.Contains(new(Module.Pc, id, "", "", ""))) manager.Remove(Module.Pc, id);
            }

        var pinned = enabled && configuration.Pinned;
        var panel = hubShown && hubPage == HubSection.Pc && pcDemo is null;
        var visible = enabled && !hidden && (pinned || panel);
        var watches = enabled && configuration.Order.Any(resource => configuration.Warning(resource).Enabled);
        if (visible || watches)
        {
            var gpuVisible = visible && !configuration.Disabled.Contains(PcResource.Gpu);
            var gpu = gpuVisible || configuration.GpuWarning.Enabled;
            var ms = visible ? Math.Max(configuration.IntervalMs, economical ? 2000 : 500) : Math.Max(5000, configuration.IntervalMs);
            pcMonitor.Configure(new(ms, configuration.GpuId, gpu, panel && configuration.Details,
                panel && gpuVisible && configuration.Details, panel && gpuVisible && configuration.Temperatures), reset);
        }
        else
        {
            pcMonitor.Configure(null);
            pcCurrent = null;
            foreach (var gate in pcWarnings.Values) gate.Interrupt();
        }

        if (pinned) PublishPcPin();
        else if (pcPinPublished)
        {
            pcPinPublished = false;
            manager.Remove(Module.Pc, PcPinnedId);
        }
        if (reset) RefreshPcConfiguration();
        UpdatePcDemoTimer();
    }

    private void RefreshPcConfiguration()
    {
        if (pcPanel is null) return;
        pcPanel.Configure(settings.Pc);
        RefreshPcPanel(false, false);
        RefreshHubSize();
    }

    private void PcSampled(PcSample sample)
    {
        pcSamples++;
        pcCurrent = ForPcDisplay(sample);
        if (sample.Adapter is { } adapter)
        {
            if (lastGpuLuid.HasValue && lastGpuLuid != adapter.Luid) pcWarnings[PcResource.Gpu] = new();
            lastGpuLuid = adapter.Luid;
        }
        if (settings.Pc.Pinned) PublishPcPin();
        if (pcPanel is not null && pcDemo is null) RefreshPcPanel(settings.Animations && !economical, true);
        foreach (var resource in settings.Pc.Order)
        {
            var gate = pcWarnings[resource];
            if (sample.BreakBefore) gate.Interrupt();
            var options = settings.Pc.Warning(resource);
            if (gate.Observe(sample.Load(resource), sample.Tick, pcTime, options))
                PublishPcWarning(resource, sample.Load(resource)!.Value, false);
        }
    }

    private PcSample ForPcDisplay(PcSample sample)
    {
        if (!sample.BreakBefore || pcCurrent is null || pcMonitor is null) return sample;
        // A view change can re-prime rate counters. The readout can hold a recent real value
        // until then. The history and warning gate always receive the unmodified measurements.
        var recent = pcMonitor.History.Since(sample.Tick, pcTime, 3).ToArray();
        var cpu = recent.LastOrDefault(point => point.Cpu.HasValue)?.Cpu;
        var gpu = sample.Adapter is null ? null :
            recent.LastOrDefault(point => point.Gpu.HasValue && point.Adapter?.Luid == sample.Adapter.Luid)?.Gpu;
        return sample with { Cpu = sample.Cpu ?? cpu, Gpu = sample.Gpu ?? gpu };
    }

    private void PublishPcPin()
    {
        var item = new Activity(Module.Pc, PcPinnedId, "Мониторинг ПК", "", "", Policy: EventPolicy.Persistent,
            Pc: PcCompact.From(settings.Pc, pcCurrent));
        if (!pcPinPublished || !manager.Contains(item))
        {
            pcPinPublished = true;
            Published(item, true);
        }
        else Published(item, false);
    }

    private static string PcNoticeId(PcResource resource) => "pc-notice-" + resource;

    private void PublishPcWarning(PcResource resource, double load, bool demo)
    {
        var options = settings.Pc.Warning(resource);
        var name = PcStyle.For(resource).Name;
        Published(new(Module.Pc, demo ? "pc-demo-warning" : PcNoticeId(resource), $"Высокая нагрузка {name}",
            $"{load:0}% · {(demo ? "пример уведомления" : $"дольше {options.SustainedSeconds} с")}",
            "Открыть мониторинг", IsDemo: demo, Policy: EventPolicy.Temporary, CanPair: false,
            PriorityOverride: options.Priority, SecondsOverride: options.DurationSeconds, SoundOverride: options.Sound), true);
    }

    private void DrawPc()
    {
        var pin = ToolButton(Glyph.Pin, "Закрепить мониторинг", () =>
        {
            settings.Pc.Pinned = !settings.Pc.Pinned;
            ApplySettings();
        });
        pcPanel = new(pcDemo is not null, value =>
        {
            settings.Pc.HistorySeconds = value;
            ApplySettings();
        }, pin);
        hubBody!.Children.Add(pcPanel);
        pcPanel.Configure(settings.Pc);
        RefreshPcPanel(false, false);
    }

    private void RefreshPcPanel(bool animate, bool live)
    {
        if (pcPanel is null || hidden || pcMonitor is null) return;
        var history = pcDemoHistory ?? pcMonitor.History;
        pcPanel.Update(pcDemoHistory?.Latest ?? pcCurrent, history, settings.Pc.HistorySeconds, animate, live);
    }

    private void ClosePcPanel()
    {
        pcPanel?.Stop();
        pcPanel = null;
        pcDemoTimer?.Stop();
        pcDemo = null;
        pcDemoHistory = null;
    }

    private Task<PcAdapter[]> DiscoverPcAdapters()
    {
        if (pcAdapterDiscovery is { IsCompleted: false }) return pcAdapterDiscovery;
        return pcAdapterDiscovery = Task.Run(PcWindowsReader.Adapters);
    }

    private void StartPcDemo(PcDemo scenario)
    {
        if (!settings.For(Module.Pc).Enabled || hubBlocked) return;
        if (scenario == PcDemo.Warning)
        {
            if (hubShown) CloseHub();
            PublishPcWarning(PcResource.Cpu, 97, true);
            return;
        }
        OpenHub(HubSection.Pc, directPc: true, demonstration: scenario);
    }

    private void LoadPcDemo(PcDemo scenario)
    {
        pcDemo = scenario;
        pcDemoHistory = new();
        var now = pcTime.GetTimestamp();
        var utc = pcTime.GetUtcNow();
        for (var seconds = 24; seconds >= 0; seconds--)
            pcDemoHistory.Add(DemoSample(scenario, now - seconds * pcTime.TimestampFrequency, utc.AddSeconds(-seconds), 24 - seconds));
    }

    private void UpdatePcDemoTimer()
    {
        if (pcDemo != PcDemo.Wave || hidden)
        {
            pcDemoTimer?.Stop();
            return;
        }
        if (pcDemoTimer is null)
        {
            pcDemoTimer = new(DispatcherPriority.Background);
            pcDemoTimer.Tick += (_, _) =>
            {
                if (pcDemoHistory is null) return;
                var tick = pcTime.GetTimestamp();
                pcDemoHistory.Add(DemoSample(PcDemo.Wave, tick, pcTime.GetUtcNow(), tick / (double)pcTime.TimestampFrequency));
                RefreshPcPanel(settings.Animations && !economical, true);
            };
        }
        pcDemoTimer.Interval = TimeSpan.FromSeconds(economical ? 2 : 1);
        pcDemoTimer.Start();
    }

    private static PcSample DemoSample(PcDemo scenario, long tick, DateTimeOffset utc, double phase)
    {
        var wobble = Math.Sin(phase / 3);
        var cpu = scenario switch { PcDemo.Low => 8 + 3 * wobble, PcDemo.High => 95 + 3 * wobble, PcDemo.Wave => 51 + 34 * wobble, _ => 31 + 9 * wobble };
        var ram = scenario switch { PcDemo.Low => 26 + 2 * wobble, PcDemo.High => 91 + 2 * wobble, _ => 52 + 5 * Math.Sin(phase / 4) };
        var gpu = scenario switch { PcDemo.Low => 4 + 3 * wobble, PcDemo.High => 96 + 3 * wobble, PcDemo.Wave => 54 + 37 * Math.Sin(phase / 3 + 1), _ => 37 + 16 * wobble };
        const ulong GiB = 1UL << 30, total = 32 * GiB;
        var used = (ulong)(total * ram / 100);
        var available = scenario != PcDemo.Unavailable;
        return new(utc, tick, false, cpu, ram, available ? gpu : null, new("Процессор · образец", 8, 16, total),
            3750, used, total - used, total, available ? new("demo", "Видеокарта · образец", 1, 8 * GiB) : null,
            available ? (ulong)(gpu / 16 * GiB) : null, available ? 42 + gpu * .33 : null);
    }
}
