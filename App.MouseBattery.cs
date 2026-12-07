using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Island.Core;
using Island.UI;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

namespace Island;

public partial class App
{
    private readonly MouseAlertHistory mouseAlertHistory = new();
    private CancellationTokenSource? mousePipe;
    private CancellationTokenSource? mouseQuery;
    private string MouseAlertsPipe => diagnosticKind == "--components-smoke" ?
        $"{MouseWire.IslandPipe}.Test.{Environment.ProcessId}" : MouseWire.IslandPipe;

    private void ConfigureMouseBattery()
    {
        if (!MouseBatteryAvailable || !settings.For(Module.Mouse).Enabled)
        {
            StopMouseBattery();
            if (hubShown && hubPage == HubSection.Mouse) OpenHub();
            return;
        }
        if (mousePipe is not null) return;
        mousePipe = new();
        _ = MouseWire.Listen(MouseAlertsPipe, ReceiveMouse, mousePipe.Token);
    }

    private void StopMouseBattery()
    {
        CancelMouseQuery();
        mousePipe?.Cancel();
        mousePipe?.Dispose();
        mousePipe = null;
    }

    private void CancelMouseQuery()
    {
        mouseQuery?.Cancel();
        mouseQuery?.Dispose();
        mouseQuery = null;
    }

    private Task<MouseReply> ReceiveMouse(MouseRequest request, CancellationToken token)
    {
        if (request is not { Operation: "alert", Alert: { Valid: true } alert })
            return Task.FromResult(new MouseReply(false));
        return Dispatcher.InvokeAsync(() =>
        {
            if (quitting || paused || hidden || !settings.For(Module.Mouse).Enabled) return new MouseReply(false);
            if (!mouseAlertHistory.First(alert.Id, DateTimeOffset.UtcNow)) return new MouseReply(true);
            var item = new Activity(Module.Mouse, alert.Id.ToString("N"), MouseWire.DeviceName, $"Осталось {alert.Percent}%",
                alert.Caption, Progress: alert.Percent / 100d, IsDemo: alert.Demo, Policy: EventPolicy.Temporary);
            Published(item, true);
            if (manager.Contains(item)) return new MouseReply(true);
            mouseAlertHistory.Remove(alert.Id);
            return new MouseReply(false);
        }, DispatcherPriority.Normal, token).Task;
    }

    private async Task DrawMouseBattery()
    {
        if (hubBody is not { } body) return;
        CancelMouseQuery();
        mouseQuery = new();
        var token = mouseQuery.Token;
        body.Children.Clear();
        body.Children.Add(Ui.Text(MouseWire.DeviceName, 16, bold: true));
        var state = Ui.Text("Подключение к MouseBattery…", 13, Ui.Muted);
        state.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(state);
        RefreshHubSize();

        var reply = await MouseWire.Call(MouseWire.AppPipe, new("status"), token);
        if (token.IsCancellationRequested || body != hubBody || !hubShown || hubPage != HubSection.Mouse) return;
        var charge = reply?.Accepted == true ? reply.Charge : null;
        var now = DateTimeOffset.Now;
        var fresh = charge?.IsFresh(now) == true;
        var color = !fresh ? "#A5ADBB" : charge?.Percent is <= 10 ? "#FA99A7" : charge?.Percent is <= 20 ? "#FFD08D" : "#ADE6CC";
        var gauge = Ui.Horizontal(IslandGlyph.Icon(Glyph.Battery, 27, Ui.Brush(color)),
            Ui.Text(charge?.Percent is { } percent ? $"{percent}%" : "—", 36, Ui.Brush(color), true));
        gauge.Margin = new(0, 4, 0, 5);
        body.Children.Insert(1, gauge);
        state.Text = charge?.ConnectionLabel(now) ?? "MouseBattery не запущен или недоступен";
        if (charge is not null) body.Children.Add(Ui.Text(charge.DataLabel(now), 12, Ui.Muted));
        var actions = Ui.Horizontal(
            ToolButton(Glyph.Refresh, "Обновить", () => _ = DrawMouseBattery()),
            ToolButton(Glyph.Mouse, "Открыть MouseBattery", () => _ = OpenMouseBattery(), showLabel: true));
        actions.Margin = new(0, 8, 0, 0);
        body.Children.Add(actions);
        RefreshHubSize();
    }

    private async Task OpenMouseBattery()
    {
        if (!MouseBatteryAvailable || !settings.For(Module.Mouse).Enabled) return;
        if ((await MouseWire.Call(MouseWire.AppPipe, new("open")))?.Accepted == true || components.MouseBattery is not { } executable) return;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false });
        }
        catch (Win32Exception) { }
    }
}
