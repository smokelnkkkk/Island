using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Island.Core;
using Island.UI;

namespace Island;

public partial class App
{
    private async Task ProbeHubEditor(string path, List<string> log)
    {
        HubSection[] nine = [HubSection.Weather, HubSection.Timer, HubSection.Stopwatch, HubSection.Music, HubSection.Volume,
            HubSection.Settings, HubSection.Mouse, HubSection.Timely, HubSection.Pc];
        settings.DisplayMode = IslandDisplayMode.Capsule;
        settings.HubOrder = nine.ToList();
        settings.HubDisabled.Clear();
        island.SetSettings(settings);
        Check(log, await WaitFor(() => EnabledSection(HubSection.Volume)), "the real volume section is available for the nine-icon layout");
        OpenHub();
        Check(log, await WaitFor(() => hubTiles is not null && !island.IsAnimating), "regular menu shown");
        var grid = hubTiles!;
        var cells = grid.Children.OfType<Grid>().ToArray();
        const double tolerance = .2;
        Check(log, cells.Length == 9 && Canvas.GetTop(cells[8]) == 2 * HubTileGrid.RowHeight &&
            Math.Abs(Canvas.GetLeft(cells[8]) + cells[8].Width / 2 - grid.Width / 2) < tolerance,
            "the ninth monitoring icon is centered on the third row");
        Shot("hub-nine");

        ToggleHubEditor();
        Check(log, hubEditing && hubTiles is not null, "editor appears directly in the hub");
        grid = hubTiles!;
        var slot = grid.Width / 4;
        grid.BeginDrag(HubSection.Weather);
        grid.DragTo(new Point(slot * 2.5, 30));
        grid.Finish(commit: true);
        Check(log, settings.HubOrder[2] == HubSection.Weather, "drag within a row commits the reordered icon");

        grid.BeginDrag(HubSection.Timer);
        grid.DragTo(new Point(grid.Width / 2, 2 * HubTileGrid.RowHeight + 35));
        await WaitFor(() => !island.IsAnimating);
        Shot("hub-drag");
        grid.Finish(commit: true);
        Check(log, settings.HubOrder[8] == HubSection.Timer, "drag between rows commits at the centered final slot");
        Save();
        Check(log, store.Load().HubOrder.Take(9).SequenceEqual(settings.HubOrder), "the persisted order is restored on reload");

        grid.BeginDrag(HubSection.Timer);
        grid.DragTo(new Point(slot / 2, 20));
        grid.Cancel();
        Check(log, settings.HubOrder[8] == HubSection.Timer, "cancel leaves the persisted order intact");
        grid.BeginDrag(HubSection.Timer);
        grid.DragTo(new Point(slot / 2, 20));
        manager.Publish(new(Module.Usb, "hub-editor-check", "USB", "", "", Policy: EventPolicy.Temporary));
        grid.Finish(commit: true);
        Check(log, settings.HubOrder[8] == HubSection.Timer && hubEditing, "a priority event cancels an in-progress move");
        manager.Remove(Module.Usb, "hub-editor-check");

        SetHubIconHidden(HubSection.Pc, true);
        Check(log, !EnabledSection(HubSection.Pc) && settings.For(Module.Pc).Enabled, "hiding an icon leaves its module enabled");
        Save();
        Check(log, store.Load().HubDisabled.Contains(HubSection.Pc), "hidden icon persists");
        SetHubIconHidden(HubSection.Settings, true);
        Check(log, EnabledSection(HubSection.Settings), "settings stays available");
        SetHubIconHidden(HubSection.Pc, false);
        Check(log, EnabledSection(HubSection.Pc), "hidden icon can be restored");
        settings.Scale = 1.5;
        settings.Theme = IslandTheme.ClearGlass;
        island.SetSettings(settings);
        Check(log, await WaitFor(() => !island.IsAnimating), "editor fits at 150 percent capsule scaling");
        Shot("hub-editor-glass");
        settings.Scale = 1;
        settings.Theme = IslandTheme.TintedGlass;
        island.SetSettings(settings);
        await WaitFor(() => !island.IsAnimating);
        Shot("hub-editor-tinted");
        if (displays.FirstOrDefault(d => d.Scale != IslandDisplay()?.Scale) is { } other)
        {
            island.SetDesktop(other, false, false, false);
            Check(log, await WaitFor(() => !island.IsAnimating) && hubTiles is { IsVisible: true },
                $"menu remains visible on the display at {other.Scale:P0} DPI scaling");
            Shot("hub-editor-second-dpi");
        }
        ResetHubMenu();
        Check(log, settings.HubOrder.SequenceEqual(Enum.GetValues<HubSection>()) && settings.HubDisabled.Count == 0,
            "reset restores the default order and visibility");
        ToggleHubEditor();
        InvokeHub("Таймер");
        Check(log, await WaitFor(() => hubPage == HubSection.Timer), "tiles launch modules in normal mode");

        void Shot(string name)
        {
            island.UpdateLayout();
            island.SaveVisual(Path.Combine(Path.GetDirectoryName(path)!, name + ".png"));
        }
    }
}
