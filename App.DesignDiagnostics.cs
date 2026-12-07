using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Island.Core;
using Island.Platform;

namespace Island;

public partial class App
{
    private async Task ProbePointer(List<string> log)
    {
        realSuspended = true;
        ReconcileProviders();
        await WaitFor(() => island.IsResting && !island.IsAnimating);
        Check(log, await WaitForPointer(() => hubShown && !hubPreview), "physical pointer click opens the base capsule");
        await Task.Delay(4500);
        settings.DisplayMode = IslandDisplayMode.Activities;
        CloseHub();
        island.SetSettings(settings);
        Check(log, await WaitFor(() => !island.IsVisible && !island.IsAnimating), "window is fully hidden before the hover check");
        settings.HubClick = HubAction.None;
        settings.DisplayMode = IslandDisplayMode.Hover;
        island.SetSettings(settings);
        UpdateDesktop();
        Check(log, await WaitForPointer(() => hubShown && hubPreview && island.IsVisible),
            "native pointer enter and delayed hover reveal the hidden island");
    }

    private static async Task<bool> WaitForPointer(Func<bool> read)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try { while (!read()) await Task.Delay(100, timeout.Token); return true; }
        catch (OperationCanceledException) { return false; }
    }

    private async Task ProbeIdleClock(string path, List<string> log)
    {
        realSuspended = true;
        ReconcileProviders();
        settings.DisplayMode = IslandDisplayMode.Capsule;
        island.SetSettings(settings);
        Check(log, await WaitFor(() => island.IsResting && !island.IsAnimating) &&
            !island.IdleClockUpdating && island.CapsuleBounds.Width is >= 132 and <= 138, "default empty capsule has no clock timer");

        settings.IdleContent = IdleCapsuleContent.ClockAndDate;
        settings.IdleClockFormat = IdleClockFormat.Hours12;
        settings.IdleClockSeconds = true;
        var directory = Path.GetDirectoryName(path)!;
        foreach (var theme in Enum.GetValues<IslandTheme>())
        {
            settings.Theme = theme;
            island.SetSettings(settings);
            Check(log, await WaitFor(() => island.IsResting && !island.IsAnimating) &&
                island.IdleClockUpdating && island.CapsuleBounds.Width > 132 && !visualTick.IsEnabled,
                $"{theme}: time and date fit the capsule and use only the clock timer");
            island.UpdateLayout();
            island.SaveVisual(Path.Combine(directory, $"idle-clock-{theme}.png"));
        }
        var clockText = (TextBlock)((StackPanel)island.RestButton.Content).Children[0];
        var previous = clockText.Text;
        Check(log, await WaitFor(() => clockText.Text != previous), "visible seconds update on the next wall-clock boundary");
        OpenHub();
        Check(log, hubShown && !island.IdleClockUpdating, "open menu stops clock updates");
        CloseHub();
        Check(log, island.IdleClockUpdating, "closing the menu restores the clock");
        StartBatch([Module.Timely]);
        Check(log, manager.View.Primary is { Module: Module.Timely } && !island.IdleClockUpdating, "an activity replaces the clock");
        ClearDemos();
        Check(log, await WaitFor(() => island.IsResting && !island.IsAnimating) && island.IdleClockUpdating,
            "clock returns after the activity");
        settings.IdleContent = IdleCapsuleContent.Clock;
        settings.IdleClockFormat = IdleClockFormat.Hours24;
        settings.IdleClockSeconds = false;
        island.SetSettings(settings);
        Check(log, clockText.Text.Length == 5 && ((StackPanel)island.RestButton.Content).Children[1].Visibility == Visibility.Collapsed,
            "clock-only mode omits date and seconds");
        SetSimulatedFullscreen(true);
        Check(log, !island.IdleClockUpdating && !island.IsVisible, "desktop suppression turns the timer off");
        SetSimulatedFullscreen(false);
        foreach (var mode in new[] { IslandDisplayMode.Hover, IslandDisplayMode.Activities })
        {
            settings.DisplayMode = mode;
            island.SetSettings(settings);
            Check(log, await WaitFor(() => !island.IsVisible) && !island.IdleClockUpdating, $"{mode}: hidden idle capsule never starts the clock");
        }
    }

    private async Task ProbeDesign(string path, List<string> log)
    {
        realSuspended = true;
        ReconcileProviders();
        var shots = Path.Combine(Path.GetDirectoryName(path)!, "design");
        Directory.CreateDirectory(shots);

        async Task Shot(string file)
        {
            Check(log, await WaitFor(() => island.IsVisible && !island.IsAnimating), file + " reaches a settled presentation");
            await Task.Delay(225);
            island.UpdateLayout();
            island.SaveVisual(Path.Combine(shots, file + ".png"));
        }

        await Shot("01-idle");
        Check(log, island.IsResting && island.CapsuleBounds.Width is >= 120 and <= 140 &&
            island.CapsuleBounds.Height is >= 30 and <= 34 && !visualTick.IsEnabled, "idle capsule is 132×32 DIP and does not use the progress timer");
        ((IInvokeProvider)new ButtonAutomationPeer(island.RestButton).GetPattern(PatternInterface.Invoke)!).Invoke();
        Check(log, await WaitFor(() => hubShown && !hubPreview && hubPage is null), "click handler of the idle capsule opens the menu");
        realSuspended = false;
        ReconcileProviders();
        if (musicInitialization is not null) await musicInitialization.WaitAsync(TimeSpan.FromSeconds(8));
        OpenHub();
        await Shot("02-menu-black");
        Check(log, island.CapsuleBounds.Height < 195, "menu height follows its rows");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            settings.WeatherPlace = (await WeatherProvider.Search("Helsinki", timeout.Token)).FirstOrDefault();
            settings.Theme = IslandTheme.ClearGlass;
            island.SetSettings(settings);
            OpenHub(HubSection.Weather);
            await weather!.Refresh(true);
            Check(log, weather.Data is { Hours.Length: > 0 }, "weather screenshot uses an actual Open-Meteo forecast");
            await Shot("03-weather-clear");
        }
        catch (System.Net.Http.HttpRequestException e) { log.Add("INFO capture with live forecast unavailable: " + e.Message); }

        settings.Theme = IslandTheme.Black;
        island.SetSettings(settings);
        OpenHub(HubSection.Timer);
        await Shot("04-timer-black");
        settings.Theme = IslandTheme.TintedGlass;
        island.SetSettings(settings);
        clock.Start(TimeSpan.Zero, true);
        OpenHub(HubSection.Stopwatch);
        await Task.Delay(1100);
        clock.Lap();
        await Shot("05-stopwatch-tinted");
        clock.Close();
        realSuspended = true;
        ReconcileProviders();
        CloseHub();
        StartBatch([Module.Music]);
        demos[Module.Music].Execute(ActivityCommand.Toggle, "demo");
        await Shot("06-music-tinted");
        island.SetExpanded(true);
        await Shot("07-music-expanded");
        ClearDemos();
        Check(log, await WaitFor(() => island.IsResting && !island.IsAnimating), "finishing an activity returns to the base capsule");
        settings.DisplayMode = IslandDisplayMode.Activities;
        island.SetSettings(settings);
        Check(log, await WaitFor(() => !island.IsVisible && !island.IsAnimating), "activity-only mode hides the resting island");
        settings.DisplayMode = IslandDisplayMode.Capsule;
        island.SetSettings(settings);
        Check(log, await WaitFor(() => island.IsResting), "persistent mode restores the base capsule");
        SetSimulatedFullscreen(true);
        Check(log, !island.IsVisible && !island.IsAnimating, "fullscreen hides the base capsule");
    }
}
