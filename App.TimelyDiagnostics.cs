using System.IO;
using Island.Core;
using Island.Platform;

namespace Island;

public partial class App
{
    private async Task ProbeTimely(string report, List<string> log)
    {
        var fixture = Path.Combine(Path.GetDirectoryName(report)!, $"timely-fixture-{Guid.NewGuid():N}.json");
        const string data = """
            {"bells":[{"start":"08:00","end":"08:40"}],"days":[{"weekday":3,"lessons":[{"slot":1,"subject":"Тест","room":"101"}]}]}
            """;
        try
        {
            File.WriteAllText(fixture, data);
            settings.Timely.Path = fixture;
            await ProbeTimelySource(report, log, fixture, data);
        }
        finally
        {
            File.Delete(fixture);
            File.Delete(fixture + ".tmp");
        }
    }

    private async Task ProbeTimelySource(string report, List<string> log, string fixture, string data)
    {
        realSuspended = true;
        ReconcileProviders();
        ConfigureTimely();
        Check(log, await WaitFor(() => timely?.Schedule is not null), $"Timely source loads ({timely?.Status})");
        var found = timely!;
        Check(log, found.Source == fixture && found.Schedule!.First(DayOfWeek.Wednesday)?.Room == "101", "explicit source path");
        var first = found.Schedule!.First(DayOfWeek.Wednesday)!;
        var shots = Path.Combine(Path.GetDirectoryName(report)!, "timely-visuals");
        Directory.CreateDirectory(shots);
        settings.Timely.PinnedDay = DayOfWeek.Wednesday;
        found.RefreshPin();
        Check(log, manager.View.Primary is { Module: Module.Timely, Lesson: { } pinned } &&
            pinned == first && !visualTick.IsEnabled, "manual pin uses first lesson and no visual tick");
        foreach (var material in Enum.GetValues<IslandTheme>())
        {
            settings.Theme = material;
            island.SetSettings(settings);
            Check(log, await WaitFor(() => island.IsVisible && !island.IsAnimating), $"{material} settles in compact state");
            await Task.Delay(120);
            island.SaveVisual(Path.Combine(shots, $"{material}-compact.png"));
            Execute(manager.View.Primary!, ActivityCommand.OpenSection, 0);
            Check(log, await WaitFor(() => hubShown && hubPage == HubSection.Timely && !island.IsAnimating) &&
                timelyDay == DayOfWeek.Wednesday, $"{material} opens the pinned day");
            await Task.Delay(120);
            island.SaveVisual(Path.Combine(shots, $"{material}-schedule.png"));
            CloseHub();
        }
        OpenHub(HubSection.Timely);
        InvokeHub("Воскресенье");
        Check(log, await WaitFor(() => timelyDay == DayOfWeek.Sunday) && found.Schedule.Day(timelyDay).Count == 0, "weekday navigation and empty Sunday");
        InvokeHub("Сегодня");
        Check(log, await WaitFor(() => timelyDay == DateTime.Today.DayOfWeek), "today shortcut");
        CloseHub();
        var timer = new Activity(Module.Timer, "timely-test-timer", "Таймер", "", "");
        manager.Publish(timer);
        Check(log, manager.View.Secondary?.Module == Module.Timely, "Timely pairs with a higher priority timer");
        manager.Remove(Module.Timer, timer.Id);
        settings.For(Module.Usb).Seconds = 1;
        Published(new(Module.Usb, "timely-test-usb", "USB", "", ""), true);
        Check(log, manager.View.Primary?.Module == Module.Usb, "USB temporary event takes priority");
        Check(log, await WaitFor(() => manager.View.Primary?.Module == Module.Timely), "Timely returns after temporary event");
        settings.Timely.PinnedDay = null;
        found.RefreshPin();
        Check(log, manager.View.Primary is null, "unpin ends the activity");

        File.WriteAllText(fixture + ".tmp", data.Replace("101", "205"));
        File.Move(fixture + ".tmp", fixture, true);
        Check(log, await WaitFor(() => found.Schedule?.First(DayOfWeek.Wednesday)?.Room == "205"), "filesystem event reloads atomic replacement");
        File.Delete(fixture);
        Check(log, await WaitFor(() => found.Schedule is null && found.Status.Contains("не найден")), "missing source is shown without stale lessons");
    }
}
