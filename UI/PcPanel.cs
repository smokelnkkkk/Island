using System.Windows;
using System.Windows.Controls;
using Island.Core;

namespace Island.UI;

internal sealed class PcPanel : StackPanel
{
    internal static readonly (int Value, string Label)[] Periods = [(30, "30 с"), (60, "1 мин"), (300, "5 мин")];
    private readonly Dictionary<PcResource, Card> cards = [];
    private readonly Dictionary<int, Button> periods = [];
    private readonly TextBlock scale = Ui.Text("", 10, Ui.Muted);
    private readonly Button pin;
    private readonly bool demo;
    private readonly TimeProvider time = TimeProvider.System;
    private (string Order, bool Graphs, bool Details, bool Temperatures) layout;
    private readonly StackPanel content = new();

    public PcPanel(bool demo, Action<int> changePeriod, Button pin)
    {
        this.demo = demo;
        this.pin = pin;
        var toolbar = new DockPanel { Margin = new(0, 0, 0, 6) };
        DockPanel.SetDock(pin, Dock.Right);
        toolbar.Children.Add(pin);
        var tools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        toolbar.Children.Add(tools);
        foreach (var (seconds, label) in Periods)
        {
            var button = Ui.Button(label, () => changePeriod(seconds));
            button.Padding = new(9, 3, 9, 3);
            button.MinHeight = 26;
            button.Margin = new(0, 1, 4, 1);
            System.Windows.Automation.AutomationProperties.SetName(button, $"История · {label}");
            periods.Add(seconds, button);
            tools.Children.Add(button);
        }
        if (demo)
        {
            var badge = Ui.Text("Демо", 11, Ui.Accent, true);
            badge.Margin = new(4, 6, 2, 0);
            tools.Children.Add(badge);
        }
        Children.Add(toolbar);
        Children.Add(content);
        var axis = new DockPanel { Margin = new(11, 0, 11, 0) };
        var now = Ui.Text("Сейчас", 10, Ui.Muted);
        DockPanel.SetDock(now, Dock.Right);
        axis.Children.Add(now);
        axis.Children.Add(scale);
        Children.Add(axis);
        Unloaded += (_, _) => Stop();
    }

    public void Configure(PcSettings settings)
    {
        var resources = settings.Order.Where(resource => !settings.Disabled.Contains(resource)).ToArray();
        var next = (string.Join(",", resources), settings.Graphs, settings.Details, settings.Temperatures);
        if (layout != next)
        {
            Stop();
            layout = next;
            content.Children.Clear();
            cards.Clear();
            foreach (var resource in resources)
            {
                var card = new Card(resource, settings.Graphs, settings.Details, settings.Temperatures);
                cards.Add(resource, card);
                content.Children.Add(card);
            }
            if (resources.Length == 0)
                content.Children.Add(Ui.Text("Выберите ресурсы в настройках", 12, Ui.Muted));
        }
        var showHistory = settings.Graphs && cards.Count > 0;
        foreach (var (seconds, button) in periods)
        {
            var selected = seconds == settings.HistorySeconds;
            button.Background = Ui.Brush(selected ? "#334E6889" : "#1099B2DA");
            button.BorderBrush = Ui.Brush(selected ? "#739CB7D6" : "#216F88A8");
            button.Visibility = showHistory ? Visibility.Visible : Visibility.Collapsed;
        }
        ((FrameworkElement)scale.Parent).Visibility = showHistory ? Visibility.Visible : Visibility.Collapsed;
        scale.Text = "−" + Periods.First(p => p.Value == settings.HistorySeconds).Label;
        pin.Visibility = demo ? Visibility.Collapsed : Visibility.Visible;
        var label = settings.Pinned ? "Открепить мониторинг" : "Закрепить мониторинг";
        pin.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(pin, label);
        pin.Background = Ui.Brush(settings.Pinned ? "#435A7290" : "#1099B2DA");
    }

    public void Update(PcSample? sample, PcHistory history, int seconds, bool animate, bool live)
    {
        var end = live && sample is not null ? sample.Tick : time.GetTimestamp();
        var points = layout.Graphs ? history.Since(end, time, seconds).ToArray() : [];
        foreach (var (resource, card) in cards)
        {
            var series = points;
            if (resource == PcResource.Gpu)
            {
                var adapter = sample?.Adapter?.Luid;
                series = adapter is null ? [] : points.Select(point => point.Adapter?.Luid == adapter ? point : point with { Gpu = null }).ToArray();
            }
            card.Update(sample, series, end, seconds, animate);
        }
    }

    public void Stop() { foreach (var card in cards.Values) card.Stop(); }

    private sealed class Card : Border
    {
        private readonly PcResource resource;
        private readonly TextBlock name = Ui.Text("", 13, bold: true);
        private readonly TextBlock facts = Ui.Text("", 11, Ui.Muted);
        private readonly TextBlock temperature = Ui.Text("", 11, Ui.Muted);
        private readonly PcReadout readout;
        private readonly PcGraph? graph;

        public Card(PcResource resource, bool graphs, bool details, bool temperatures)
        {
            this.resource = resource;
            var (glyph, label, accent) = PcStyle.For(resource);
            readout = new(resource, false);
            CornerRadius = new(13);
            Background = Ui.Brush("#101E304C");
            BorderBrush = Ui.Brush("#28C5D7F3");
            BorderThickness = new(1);
            Padding = new(9, 4, 9, 5);
            Margin = new(0, 0, 0, 5);
            var body = new StackPanel();
            Child = body;

            var header = new Grid();
            header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var icon = new Border
            {
                Width = 27, Height = 27, Background = Ui.Brush("#24CDDDEF"), CornerRadius = new(8),
                Child = IslandGlyph.Icon(glyph, 17, accent), Margin = new(0, 0, 7, 0)
            };
            header.Children.Add(icon);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var heading = Ui.Text(label, 10, accent, true);
            labels.Children.Add(heading);
            name.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
            labels.Children.Add(name);
            Ui.At(header, labels, 0, 1);
            Ui.At(header, readout, 0, 2);
            body.Children.Add(header);

            var information = new DockPanel { Margin = new(0, 1, 0, 0) };
            temperature.Visibility = temperatures && resource != PcResource.Ram ? Visibility.Visible : Visibility.Collapsed;
            temperature.Margin = new(6, 0, 0, 0);
            DockPanel.SetDock(temperature, Dock.Right);
            information.Children.Add(temperature);
            facts.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
            information.Children.Add(facts);
            body.Children.Add(information);
            if (graphs) body.Children.Add(graph = new(resource, accent) { Margin = new(0, 2, 0, 0) });
        }

        public void Update(PcSample? sample, PcSample[] points, long end, int seconds, bool animate)
        {
            var hardware = sample?.Hardware;
            var adapter = sample?.Adapter;
            var load = sample?.Load(resource);
            var title = resource switch
            {
                PcResource.Cpu => hardware?.Cpu ?? "Процессор",
                PcResource.Ram => "Оперативная память",
                _ => adapter?.Name ?? (sample is null ? "Видеокарта" : "Видеокарта недоступна")
            };
            SetText(name, title);
            if (!Equals(name.ToolTip, title)) name.ToolTip = title;
            var detail = resource switch
            {
                PcResource.Cpu => $"{Count(hardware?.Cores)} ядер · {Count(hardware?.Threads)} потоков · {Frequency(sample?.Mhz)}",
                PcResource.Ram => $"{Bytes(sample?.UsedRam)} / {Bytes(hardware?.InstalledBytes)} ГБ · доступно {Bytes(sample?.AvailableRam)} ГБ",
                _ => $"Выделенная память · {Bytes(sample?.UsedVram)} / {Bytes(adapter?.DedicatedBytes)} ГБ"
            };
            SetText(facts, detail);
            if (!Equals(facts.ToolTip, detail)) facts.ToolTip = detail;
            var thermal = resource == PcResource.Gpu ? sample?.GpuTemperature : null;
            SetText(temperature, thermal is double celsius ? $"{celsius:0.#} °C" : "— °C");
            readout.Set(load, animate);
            graph?.Update(points, end, seconds, animate);
        }

        private static void SetText(TextBlock text, string value)
        {
            if (text.Text != value) text.Text = value;
        }

        private static string Count(int? value) => value is > 0 ? value.Value.ToString() : "—";
        private static string Frequency(int? value) => value is int mhz ? $"{mhz / 1000d:0.00} ГГц" : "— ГГц";
        private static string Bytes(ulong? value) => value is ulong bytes ? $"{bytes / 1073741824d:0.##}" : "—";
        public void Stop() { readout.Stop(); graph?.Stop(); }
    }
}
