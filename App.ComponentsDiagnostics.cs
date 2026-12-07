using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Island.Core;

namespace Island;

public partial class App
{
    private async Task ProbeComponents(string report, List<string> log)
    {
        var fixture = Path.Combine(Path.GetDirectoryName(report)!, $"components-fixture-{Guid.NewGuid():N}.json");
        var hasMouse = components.MouseBattery is not null;
        log.Add($"Timely={components.Timely}; MouseBattery={hasMouse}");
        try
        {
            File.WriteAllText(fixture, """{"bells":[],"days":[]}""");
            settings.Timely.Path = fixture;
            ConfigureTimely();
            ConfigureMouseBattery();
            Check(log, (timely is not null) == components.Timely, "Timely provider follows installed files");
            Check(log, (mousePipe is not null) == hasMouse, "MouseBattery listener follows installed files");
            if (timely is not null)
                Check(log, await WaitFor(() => timely.Source == fixture), "Timely reads the isolated schedule");

            var reply = await MouseWire.Call(MouseAlertsPipe, new("alert", new(Guid.NewGuid(), 10, 10, Demo: true)));
            Check(log, (reply?.Accepted == true) == hasMouse, "only the installed MouseBattery module accepts a local alert");

            OpenHub();
            Check(log, await WaitFor(() => hubTiles is not null), "main menu opens");
            var tiles = Descendants<Button>(hubTiles!).Select(AutomationProperties.GetName).ToArray();
            Check(log, tiles.Contains("Timely") == components.Timely && tiles.Contains("Мышь") == hasMouse,
                "main menu renders only the installed components");
            CloseHub();

            OpenSettings();
            settingsWindow!.UpdateLayout();
            var navigation = Descendants<Button>(settingsWindow!).ToArray();
            Check(log, navigation.Any(button => HasLabel(button, "Timely")) == components.Timely,
                "Timely navigation follows installed files");
            navigation.Single(button => HasLabel(button, "Активности")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            settingsWindow!.UpdateLayout();
            var labels = Descendants<TextBlock>(settingsWindow!).Select(item => item.Text).ToArray();
            Check(log, labels.Contains("Интеграция с MouseBattery") == hasMouse, "MouseBattery settings follow installed files");
        }
        finally
        {
            StopTimely();
            StopMouseBattery();
            File.Delete(fixture);
        }

        static bool HasLabel(Button button, string label) => button.Content is StackPanel panel &&
            panel.Children.OfType<TextBlock>().Any(text => text.Text == label);
    }
}
