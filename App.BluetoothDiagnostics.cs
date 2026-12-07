using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Island.Core;
using Island.UI;

namespace Island;

public partial class App
{
    private async Task ProbeBluetooth(string report, List<string> log)
    {
        realSuspended = true;
        ReconcileProviders();
        settings.DisplayMode = IslandDisplayMode.Capsule;
        settings.HideFullscreen = false;
        settings.Energy = EnergyMode.Normal;
        settings.For(Module.Bluetooth).Seconds = 2;
        settings.Sounds = false;
        ApplySettings();
        manager.Clear();
        ConfigureBluetooth();
        var native = earbudMonitor!;
        Check(log, await WaitFor(() => native.IsReady), "native WinRT Bluetooth enumeration reaches baseline");
        log.Add($"INFO Native watchers ready: {native.WatcherCount}/4. Headphone devices: {native.Devices.Count}; connected: {native.Devices.Count(d => d.Connected)}; FreeBuds 7i: {native.Devices.Count(d => d.FreeBuds)}.");
        log.Add($"INFO {native.Diagnostics}.");
        foreach (var device in native.Devices.Where(d => d.FreeBuds))
            log.Add($"INFO FreeBuds 7i: connected={device.Connected}, audio={device.AudioAvailable}, battery fields={device.Charge.Values().Count()}.");
        Check(log, manager.View.Primary?.Module != Module.Bluetooth, "native startup baseline publishes no connection toast");
        BluetoothPowerChanged(4);
        Check(log, native.WatcherCount == 0 && native.Devices.Count == 0, "suspend closes device subscriptions and invalidates samples");
        BluetoothPowerChanged(7);
        Check(log, await WaitFor(() => native.IsReady) && manager.View.Primary?.Module != Module.Bluetooth, "resume seeds a quiet baseline");
        settings.For(Module.Bluetooth).Enabled = false;
        ConfigureBluetooth();
        Check(log, earbudMonitor is null && native.WatcherCount == 0, "disabling the module disposes native subscriptions");
        settings.For(Module.Bluetooth).Enabled = true;
        var shots = Path.Combine(Path.GetDirectoryName(report)!, "bluetooth-visuals");
        Directory.CreateDirectory(shots);

        var paired = new EarbudDevice("bt:diagnostic", "HUAWEI FreeBuds 7i · Демо", false, false, true, new());
        var connected = paired with { Connected = true, AudioAvailable = true, Charge = new(76, 91, 58, Charging: true, Observed: DateTimeOffset.Now) };
        var music = demos[Module.Music].Sample;
        manager.Publish(music);
        settings.Bluetooth.Pinned = true;
        Accept([connected], false);
        Check(log, manager.View is { Transient: false, Primary.Module: Module.Music, Secondary.Module: Module.Bluetooth },
            "connected startup state pairs a pinned model with music");
        Accept([connected with { AudioAvailable = false }], true);
        Accept([connected], true);
        Check(log, !manager.View.Transient && manager.PendingCount == 0, "audio endpoint changes alone never queue a connection toast");
        Accept([paired], true);
        Check(log, manager.View.Primary?.Earbuds?.Event == EarbudEvent.Disconnected && manager.View.Primary.Earbuds.Charge.Values().Count() == 0,
            "one disconnection toast clears battery data");
        Accept([paired], true);
        Check(log, manager.PendingCount == 0, "repeated native state does not queue duplicate events");
        Accept([connected], true);
        Check(log, manager.View.Primary?.Earbuds?.Event == EarbudEvent.Connected && manager.PendingCount == 0,
            "reconnection replaces the obsolete disconnect toast");
        Check(log, await WaitFor(() => !manager.View.Transient && manager.View.Primary == music), "temporary connection restores the previous music activity");

        settings.Bluetooth.Pinned = false;
        foreach (var theme in Enum.GetValues<IslandTheme>())
        {
            settings.Theme = theme;
            ApplySettings();
            StartEarbudDemo(EarbudDemo.Case);
            await Shot($"{theme}-connected");
            manager.Remove(Module.Bluetooth, "earbud-demo");
            OpenHub();
            InvokeHub("Bluetooth");
            Check(log, await WaitFor(() => hubPage == HubSection.Bluetooth), $"{theme} Bluetooth tile opens the persistent hub page");
            await Shot($"{theme}-hub");
            CloseHub();
        }
        StartEarbudDemo(EarbudDemo.Disconnected);
        await Shot("disconnected");
        StartEarbudDemo(EarbudDemo.Low);
        await Shot("low-battery");
        StartEarbudDemo(EarbudDemo.Unknown);
        await Shot("unknown");
        StartEarbudDemo(EarbudDemo.Overall);
        await Shot("overall");
        manager.Remove(Module.Bluetooth, "earbud-demo");
        visibleEarbuds = [];
        OpenHub(HubSection.Bluetooth);
        await Shot("empty");
        CloseHub();

        visibleEarbuds = [connected];
        OpenSettings();
        settingsWindow!.ShowBluetoothSettings();
        await Task.Delay(250);
        Save(settingsWindow, Path.Combine(shots, "settings.png"), 96);
        var changing = settings.Bluetooth;
        var editor = new EarbudAppearanceEditor(new(), value => changing.Appearances[connected.Id] = value, false);
        var gallery = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(12) };
        foreach (var (shape, label) in EarbudAppearanceEditor.Shapes)
        {
            var model = new EarbudModel { Height = 102 };
            model.Show(new(Shape: shape));
            gallery.Children.Add(new StackPanel { Children = { Ui.Text(label, 12), model }, Margin = new(12) });
        }
        foreach (var (finish, label) in EarbudAppearanceEditor.Finishes)
        {
            var model = new EarbudModel { Height = 102 };
            model.Show(new("#51946E", "#B8BEC7", Finish: finish));
            gallery.Children.Add(new StackPanel { Children = { Ui.Text(label, 12), model }, Margin = new(12) });
        }
        var window = new Window { Title = "Island · Bluetooth · Демо", Width = 780, Height = 495, Content = gallery,
            Background = Ui.Brush("#242A36"), WindowStartupLocation = WindowStartupLocation.CenterScreen };
        window.Show();
        await Task.Delay(150);
        Save(window, Path.Combine(shots, "forms-and-finishes.png"), 96);
        window.Close();

        var controls = editor.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<ComboBox>()).ToArray();
        var colorRows = editor.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<StackPanel>())
            .Where(row => row.Children.OfType<WrapPanel>().Any()).ToArray();
        foreach (var row in colorRows)
        {
            var field = row.Children.OfType<TextBox>().Single();
            var buttons = row.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToArray();
            Check(log, buttons.Length == EarbudAppearanceEditor.Colors.Length, "all eight presets are available");
            for (var index = 0; index < buttons.Length; index++)
            {
                buttons[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (field.Text != EarbudAppearanceEditor.Colors[index].Hex) throw new InvalidOperationException("color preset is not applied");
            }
        }
        editor.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(log, changing.For(connected.Id) == new EarbudAppearance(), "appearance reset restores stock colors, case and finish");
        controls[0].SelectedValue = EarbudCase.Capsule;
        controls[1].SelectedValue = EarbudFinish.Metal;
        var hex = editor.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<StackPanel>())
            .SelectMany(row => row.Children.OfType<TextBox>()).ToArray();
        hex[0].Text = "#123456";
        hex[1].Text = "#708090";
        ApplySettings();
        Check(log, await WaitFor(() => store.Load().Bluetooth.For(connected.Id) is
            { Shape: EarbudCase.Capsule, Finish: EarbudFinish.Metal, BudColor: "#123456", CaseColor: "#708090" }),
            "independent appearance fields are saved for the device");
        settingsWindow.Close();
        manager.Clear();

        using var process = Process.GetCurrentProcess();
        ConfigureBluetooth();
        Check(log, await WaitFor(() => earbudMonitor?.IsReady == true), "native watchers restart after re-enabling the module");
        await Task.Delay(2500);
        process.Refresh();
        var before = process.TotalProcessorTime;
        var elapsed = Stopwatch.StartNew();
        await Task.Delay(6000);
        process.Refresh();
        log.Add($"INFO Settled idle CPU time: {(process.TotalProcessorTime - before).TotalMilliseconds:F0} ms over {elapsed.Elapsed.TotalSeconds:F1} s.");

        void Accept(IReadOnlyList<EarbudDevice> devices, bool notify)
        {
            SyncEarbudActivities(devices, notify);
            visibleEarbuds = devices;
        }

        async Task Shot(string name)
        {
            Check(log, await WaitFor(() => island.IsVisible && !island.IsAnimating), name + " settles");
            await Task.Delay(460);
            island.UpdateLayout();
            island.SaveVisual(Path.Combine(shots, name + ".png"));
        }
    }
}
