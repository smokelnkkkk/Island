using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Island.Core;
using Island.Platform;
using Island.UI;

namespace Island;

public partial class App
{
    private const string EarbudPin = "earbud-pin";
    private EarbudMonitor? earbudMonitor;
    private IReadOnlyList<EarbudDevice> EarbudDevices => earbudMonitor?.Devices ?? visibleEarbuds;
    private IReadOnlyList<EarbudDevice> visibleEarbuds = [];
    private EarbudAlerts earbudAlerts = new();
    private DateTimeOffset lastEarbudResume;

    private void ConfigureBluetooth()
    {
        if (settings.For(Module.Bluetooth).Enabled)
        {
            if (earbudMonitor is null)
            {
                earbudMonitor = new(Dispatcher) { Economical = economical };
                earbudMonitor.Changed += BluetoothChanged;
                earbudMonitor.Start(settings.Bluetooth.KnownFreeBuds);
            }
            SyncEarbudActivities(EarbudDevices, false);
        }
        else if (earbudMonitor is not null)
        {
            earbudMonitor.Dispose();
            earbudMonitor = null;
            visibleEarbuds = [];
            earbudAlerts = new();
            settingsWindow?.UpdateBluetoothDevices();
            if (hubShown && hubPage == HubSection.Bluetooth) OpenHub();
        }
    }

    private void BluetoothPowerChanged(int message)
    {
        if (earbudMonitor is null) return;
        if (message == 4)
        {
            earbudMonitor.Suspend();
            visibleEarbuds = [];
            manager.RemoveWhere(a => a.Module == Module.Bluetooth && !a.IsDemo);
            return;
        }
        if (message is not (7 or 0x12) || DateTimeOffset.UtcNow - lastEarbudResume < TimeSpan.FromSeconds(2)) return;
        lastEarbudResume = DateTimeOffset.UtcNow;
        visibleEarbuds = [];
        manager.RemoveWhere(a => a.Module == Module.Bluetooth && !a.IsDemo);
        earbudMonitor.Resume(settings.Bluetooth.KnownFreeBuds);
        settingsWindow?.UpdateBluetoothDevices();
        if (hubShown && hubPage == HubSection.Bluetooth) DrawBluetooth();
    }

    private void BluetoothChanged(bool notify)
    {
        if (quitting || earbudMonitor is null) return;
        var devices = earbudMonitor.Devices;
        foreach (var device in devices.Where(d => d.FreeBuds))
        {
            if (settings.Bluetooth.KnownFreeBuds.Contains(device.Id)) continue;
            settings.Bluetooth.KnownFreeBuds.Add(device.Id);
            savePending = true;
            save.Start();
        }
        if (!visibleEarbuds.Select(d => (d.Id, d.Name, d.FreeBuds)).SequenceEqual(devices.Select(d => (d.Id, d.Name, d.FreeBuds))))
            settingsWindow?.UpdateBluetoothDevices();
        SyncEarbudActivities(devices, notify);
        visibleEarbuds = devices;
        if (hubShown && hubPage == HubSection.Bluetooth) DrawBluetooth();
    }

    private void SyncEarbudActivities(IReadOnlyList<EarbudDevice> devices, bool notify)
    {
        var options = settings.Bluetooth;
        bool Targeted(EarbudDevice device) => options.Target.Length == 0 || device.Id == options.Target;
        var previous = visibleEarbuds.Where(d => d.Connected).ToDictionary(d => d.Id);
        var connected = devices.Where(d => d.Connected).ToDictionary(d => d.Id);
        var changes = new List<Activity>();
        var currentWarnings = new HashSet<string>();
        foreach (var device in connected.Values.Where(Targeted))
            foreach (var (part, value) in device.Charge.Values())
                if (value <= 20 && device.Charge.Observed is not null &&
                    (device.Charge.Sample(part) is { } sample ? sample.Charging : device.Charge.Charging) != true)
                    currentWarnings.Add(EarbudWarningId(device.Id, part, value));
        manager.RemoveWhere(a => a is { Module: Module.Bluetooth, IsDemo: false, Earbuds.Event: EarbudEvent.LowBattery } &&
            !currentWarnings.Contains(a.Id));
        foreach (var device in previous.Values.Where(d => !connected.ContainsKey(d.Id)))
        {
            manager.Remove(Module.Bluetooth, "bt-connect:" + device.Id);
            if (notify && Targeted(device) && options.NotifyDisconnect)
                changes.Add(EarbudActivity(device with { Charge = new() }, EarbudEvent.Disconnected));
        }
        foreach (var device in connected.Values.Where(Targeted))
        {
            if (notify && !previous.ContainsKey(device.Id))
            {
                manager.Remove(Module.Bluetooth, "bt-disconnect:" + device.Id);
                if (options.NotifyConnect) changes.Add(EarbudActivity(device, EarbudEvent.Connected));
            }
            var current = EarbudActivity(device, EarbudEvent.Connected);
            if (manager.Contains(current)) manager.Update(current);
            foreach (var (part, value) in earbudAlerts.Observe(device, options))
                if (notify) changes.Add(EarbudActivity(device, EarbudEvent.LowBattery, part, value));
        }
        var preferred = connected.Values.FirstOrDefault(Targeted);
        if (options.Pinned && preferred is not null) manager.Publish(EarbudActivity(preferred, EarbudEvent.Pinned));
        else manager.Remove(Module.Bluetooth, EarbudPin);
        if (changes.Count > 0) manager.PublishBatch(changes);
        ScheduleExpiry();
    }

    private static string EarbudWarningId(string device, BatteryParts part, int value) => $"bt-low:{device}:{part}:{value}";

    private Activity EarbudActivity(EarbudDevice device, EarbudEvent kind, BatteryParts part = BatteryParts.None, int value = 0,
        bool demo = false)
    {
        var (id, subtitle) = kind switch
        {
            EarbudEvent.Pinned => (EarbudPin, device.AudioAvailable ? "Подключено" : "Аудио недоступно"),
            EarbudEvent.Connected => ("bt-connect:" + device.Id, "Подключено"),
            EarbudEvent.Disconnected => ("bt-disconnect:" + device.Id, "Отключено"),
            _ => (EarbudWarningId(device.Id, part, value), part == BatteryParts.Overall ? $"Низкий заряд · {value}%" :
                $"Низкий заряд · {EarbudCharge.Label(part).ToLowerInvariant()} {value}%")
        };
        var options = settings.Bluetooth;
        var parts = kind == EarbudEvent.Pinned ? options.CompactParts : BatteryParts.All;
        return new(Module.Bluetooth, demo ? "earbud-demo" : id, device.Name, subtitle, "",
            IsDemo: demo, CanPair: kind == EarbudEvent.Pinned, Policy: kind == EarbudEvent.Pinned ? EventPolicy.Persistent : EventPolicy.Temporary,
            SoundOverride: options.Sounds && settings.Sounds, Earbuds: new(options.For(device.Id), device.Charge, kind, parts));
    }

    private void StartEarbudDemo(EarbudDemo scenario)
    {
        var (charge, kind) = scenario switch
        {
            EarbudDemo.Disconnected => (new EarbudCharge(), EarbudEvent.Disconnected),
            EarbudDemo.Separate => (new(76, 92), EarbudEvent.Connected),
            EarbudDemo.Case => (new(76, 92, 64, Charging: true), EarbudEvent.Connected),
            EarbudDemo.Overall => (new(Overall: 82), EarbudEvent.Connected),
            EarbudDemo.Low => (new(Left: 5, Right: 44), EarbudEvent.LowBattery),
            EarbudDemo.Unknown => (new(), EarbudEvent.Connected),
            _ => (new(82, 86, 61), EarbudEvent.Connected)
        };
        var device = new EarbudDevice("demo", "HUAWEI FreeBuds 7i", kind != EarbudEvent.Disconnected, kind != EarbudEvent.Disconnected, true, charge);
        manager.Remove(Module.Bluetooth, "earbud-demo");
        manager.Publish(EarbudActivity(device, kind, BatteryParts.Left, 5, true));
        ScheduleExpiry();
    }

    private void DrawBluetooth()
    {
        if (hubBody is null) return;
        hubBody.Children.Clear();
        var connected = EarbudDevices.Where(d => d.Connected).ToArray();
        if (connected.Length == 0)
        {
            var icon = IslandGlyph.Icon(Glyph.Bluetooth, 25, Ui.Brush("#9BC7FF"));
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.Margin = new(0, 10, 0, 8);
            hubBody.Children.Add(icon);
            var empty = Ui.Text("Наушники не подключены", 14, Ui.Muted);
            empty.TextAlignment = TextAlignment.Center;
            empty.Margin = new(0, 0, 0, 12);
            hubBody.Children.Add(empty);
        }
        else
        {
            var cards = new StackPanel();
            foreach (var device in connected)
            {
                var model = new EarbudModel { Height = 86 };
                model.Show(settings.Bluetooth.For(device.Id));
                var title = Ui.Text(device.Name, 16, bold: true);
                title.TextWrapping = TextWrapping.Wrap;
                title.TextAlignment = TextAlignment.Center;
                var status = Ui.Text(device.AudioAvailable ? "Подключено" : "Подключено · аудио недоступно", 12, Ui.Muted);
                status.TextAlignment = TextAlignment.Center;
                status.Margin = new(0, 2, 0, 8);
                var details = new StackPanel { Children = { model, title, status, EarbudReadout.Bars(device.Charge) } };
                if (device.Charge.Observed is { } observed)
                {
                    var freshness = Ui.Text($"{(device.Charge.Charging == true ? "Заряжается · " : "")}Обновлено в {observed.ToLocalTime():HH:mm}", 10, Ui.Muted);
                    freshness.TextAlignment = TextAlignment.Center;
                    freshness.Margin = new(0, 5, 0, 0);
                    details.Children.Add(freshness);
                }
                cards.Children.Add(new Border
                {
                    Background = Ui.Brush("#20A3B6D7"), BorderBrush = Ui.Brush("#24B8C9E4"), BorderThickness = new(1),
                    CornerRadius = new(17), Padding = new(11, 4, 11, 10), Margin = new(0, 0, 0, 7), Child = details
                });
            }
            hubBody.Children.Add(new ScrollViewer { MaxHeight = Math.Max(105, island.HubHeightLimit - 125),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cards });
        }
        var system = Ui.Button("Параметры Bluetooth Windows", OpenBluetoothSettings);
        system.HorizontalAlignment = HorizontalAlignment.Center;
        system.Margin = new(0, 4, 0, 0);
        hubBody.Children.Add(system);
        RefreshHubSize();
    }

    private static void OpenBluetoothSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
