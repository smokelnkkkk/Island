using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Island.Core;
using Island.UI;

namespace Island;

public partial class App
{
    private async Task ProbeTimelyEditor(string report, List<string> log)
    {
        realSuspended = true;
        ReconcileProviders();
        var fixture = new IslandSettings();
        fixture.Timely.Automatic = true;
        fixture.Timely.Intervals[DayOfWeek.Monday] = new(true, new(6, 30), new(7, 45));
        fixture.Timely.Intervals[DayOfWeek.Tuesday] = new(false, new(7, 25), new(8, 5));
        var root = Path.Combine(Path.GetDirectoryName(report)!, "timely-editor");
        Directory.CreateDirectory(root);
        var storage = new SettingsStore(root);
        var window = new SettingsWindow(fixture, () => storage.Save(fixture), () => { }, () => { }, () => { },
            _ => true, () => Task.CompletedTask, () => null, () => Task.FromResult(Array.Empty<PcAdapter>()), () => { })
        { Width = 844, Height = 850 };
        window.ShowTimely();
        window.Show();
        window.Activate();
        await Task.Delay(250);
        window.UpdateLayout();
        var fields = Descendants<TimePicker>(window).ToArray();
        Check(log, fields.Length == 14 && fields[0].Value == new TimeOnly(6, 30) && !fields[2].IsEnabled &&
            fields[2].Value == new TimeOnly(7, 25), "all days render and disabled days retain their stored values");
        var field = fields[0];
        var inputs = Descendants<TextBox>(field).ToArray();
        Check(log, inputs.Length == 2 && inputs.All(input => input.ActualWidth >= 24), "both segments have room for two digits");
        inputs[0].Focus();
        Text(inputs[0], "0"); Text(inputs[0], "9");
        Text(inputs[1], "0"); Text(inputs[1], "7");
        Keypress(inputs[1], Key.Enter);
        Check(log, field.Value == new TimeOnly(9, 7), "typing HHmm advances to minutes and Enter persists");
        Keypress(inputs[1], Key.Left);
        Keypress(inputs[0], Key.Up);
        Keypress(inputs[0], Key.Right);
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        inputs[1].RaiseEvent(wheel);
        Keypress(inputs[1], Key.Enter);
        Check(log, field.Value == new TimeOnly(10, 8) && wheel.Handled, "arrow navigation and focused wheel change separate segments");
        field.Paste(1, "24:68");
        Check(log, !field.Commit() && field.Value == new TimeOnly(10, 8), "invalid paste cannot be saved");
        Keypress(inputs[1], Key.Escape);
        Check(log, inputs[0].Text == "10" && inputs[1].Text == "08", "Escape restores stored digits");
        field.Paste(1, "7:5");
        Keypress(inputs[1], Key.Enter);
        Check(log, field.Value == new TimeOnly(7, 5), "pasted time is normalized with leading zeros");

        Button FindButton(string label) => Descendants<Button>(window).First(button => Equals(button.Content, label));
        var open = Descendants<Button>(field).Single();
        open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(320);
        var popup = field.PopupSurface;
        Check(log, popup is not null && Descendants<Button>(popup).Count() == 85, "popup renders 24 hours and 60 minutes");
        Save(popup!, Path.Combine(root, "picker.png"), 144);
        var minute = Descendants<Button>(popup!).Single(button => Equals(button.Content, "56"));
        minute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var popupWheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        minute.RaiseEvent(popupWheel);
        Keypress(popup!, Key.Enter);
        Check(log, popupWheel.Handled && field.Value == new TimeOnly(7, 57) && field.PopupSurface is null,
            "popup clicks and scrolls by a single minute, then confirms with Enter");
        field.OpenPopup();
        await Task.Delay(120);
        popup = field.PopupSurface!;
        Descendants<Button>(popup).Single(button => Equals(button.Content, "58")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Keypress(popup, Key.Escape);
        Check(log, field.Value == new TimeOnly(7, 57) && field.PopupSurface is null, "Escape cancels popup changes");

        FindButton("На будни").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(log, fixture.Timely.Intervals[DayOfWeek.Friday].Start == new TimeOnly(7, 57) &&
            !fixture.Timely.Intervals[DayOfWeek.Tuesday].Enabled && !fixture.Timely.Intervals.ContainsKey(DayOfWeek.Sunday),
            "weekday copy preserves switches and leaves weekend alone");
        FindButton("На всю неделю").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(log, fixture.Timely.Intervals[DayOfWeek.Sunday] == new TimelyInterval(false, new(7, 57), new(7, 45)),
            "whole-week copy preserves the weekend toggle");
        FindButton("Выбрать дни").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Descendants<CheckBox>(window).Single(toggle => Equals(toggle.Content, "Суббота")).IsChecked = true;
        field.Value = new(6, 20);
        field.Paste(0, "06:21"); field.Commit();
        FindButton("Скопировать на выбранные").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(log, fixture.Timely.Intervals[DayOfWeek.Saturday].Start == new TimeOnly(6, 21) &&
            fixture.Timely.Intervals[DayOfWeek.Sunday].Start == new TimeOnly(7, 57), "selected-day copy changes only selected targets");
        var restored = storage.Load();
        Check(log, restored.Timely.Intervals[DayOfWeek.Saturday] == fixture.Timely.Intervals[DayOfWeek.Saturday] &&
            restored.Timely.Intervals[DayOfWeek.Monday].Enabled, "test settings persist across reload");

        var combo = Descendants<ComboBox>(window).First();
        combo.IsDropDownOpen = true;
        await Task.Delay(180);
        var drop = combo.Template.FindName("PART_Popup", combo) as System.Windows.Controls.Primitives.Popup;
        Save(drop!.Child as FrameworkElement ?? throw new InvalidOperationException("Missing manual pin popup"), Path.Combine(root, "manual-pin.png"), 96);
        combo.IsDropDownOpen = false;
        window.UpdateLayout();
        Save(window, Path.Combine(root, "settings-844-100.png"), 96);
        window.Width = 720;
        await Task.Delay(180);
        Save(window, Path.Combine(root, "settings-720-150.png"), 144);
        window.MinWidth = 610;
        window.Width = 610;
        await Task.Delay(180);
        Save(window, Path.Combine(root, "settings-610-100.png"), 96);
        Check(log, fields.All(item => item.ActualWidth == TimePicker.PickerWidth) &&
            Grid.GetRow(fields[0]) == 1, $"adaptive layout fits complete fields; desktop DPI {VisualTreeHelper.GetDpi(window).PixelsPerInchX:0}");
        window.Close();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T found) yield return found;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Text(UIElement target, string value) =>
        target.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice,
            new TextComposition(InputManager.Current, target, value)) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });

    private static void Keypress(UIElement target, Key key) =>
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    private static void Save(FrameworkElement surface, string path, double dpi)
    {
        surface.UpdateLayout();
        var scale = dpi / 96;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth * scale),
            (int)Math.Ceiling(surface.ActualHeight * scale), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
}
