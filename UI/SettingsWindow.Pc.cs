using System.Windows;
using System.Windows.Controls;
using Island.Core;

namespace Island.UI;

internal sealed partial class SettingsWindow
{
    private readonly Func<Task<PcAdapter[]>> discoverPcAdapters;
    private readonly Action openPc;

    internal void ShowPcSettings()
    {
        section = "pc";
        SelectPage(section, "Мониторинг ПК", "Настройте вид капсулы, историю и предупреждения о длительной высокой нагрузке.");
        var config = settings.Pc;
        var module = settings.For(Module.Pc);
        var group = Group();
        Row(group, "Мониторинг включён", Switch(module.Enabled, value => { module.Enabled = value; changed(); }));
        Row(group, "В главном меню", Switch(!settings.HubDisabled.Contains(HubSection.Pc), value =>
        {
            if (value) settings.HubDisabled.Remove(HubSection.Pc);
            else if (!settings.HubDisabled.Contains(HubSection.Pc)) settings.HubDisabled.Add(HubSection.Pc);
            changed();
        }));
        Row(group, "Постоянная капсула", Switch(config.Pinned, value => { config.Pinned = value; changed(); }),
            "Без закрепления панель открывается вручную.");
        Row(group, "Приоритет капсулы", Range(0, 100, module.Priority, "0", value => { module.Priority = (int)value; changed(); }, 1));
        Row(group, "Панель ресурсов", Ui.Button("Открыть мониторинг", openPc));

        var resources = Group("Показатели и порядок");
        FillResources();
        var design = Group("Отображение");
        Row(design, "Проценты в капсуле", Switch(config.Percentages, value => { config.Percentages = value; changed(); }));
        Row(design, "Индикаторы в капсуле", Switch(config.Indicators, value => { config.Indicators = value; changed(); }));
        Row(design, "Характеристики оборудования", Switch(config.Details, value => { config.Details = value; changed(); }));
        Row(design, "Температуры", Switch(config.Temperatures, value => { config.Temperatures = value; changed(); }));
        Row(design, "Графики", Switch(config.Graphs, value => { config.Graphs = value; changed(); }));
        Row(design, "Период истории", Choice(PcPanel.Periods, config.HistorySeconds, value => { config.HistorySeconds = value; changed(); }));
        Row(design, "Интервал измерений", Choice(new[] { (500, "500 мс"), (1000, "1 секунда"), (2000, "2 секунды"), (5000, "5 секунд") },
            config.IntervalMs, value => { config.IntervalMs = value; changed(); }), "В экономичном режиме интервал может увеличиваться.");

        foreach (var resource in Enum.GetValues<PcResource>())
        {
            var options = config.Warning(resource);
            var warning = Group($"Предупреждения · {PcStyle.For(resource).Name}");
            Row(warning, "Высокая нагрузка", Switch(options.Enabled, value => { options.Enabled = value; changed(); }));
            Row(warning, "Порог", Range(1, 100, options.Threshold, "0'%'", value => { options.Threshold = (int)value; changed(); }, 1));
            Row(warning, "Время выше порога", Range(1, 600, options.SustainedSeconds, "0' с'", value => { options.SustainedSeconds = (int)value; changed(); }, 1));
            Row(warning, "Длительность уведомления", Range(1, 30, options.DurationSeconds, "0' с'", value => { options.DurationSeconds = (int)value; changed(); }, 1));
            Row(warning, "Приоритет уведомления", Range(0, 100, options.Priority, "0", value => { options.Priority = (int)value; changed(); }, 1));
            Row(warning, "Звук предупреждения", Switch(options.Sound, value => { options.Sound = value; changed(); }));
        }

        void FillResources()
        {
            resources.Children.Clear();
            for (var position = 0; position < config.Order.Count; position++)
            {
                var index = position;
                var kind = config.Order[index];
                var visible = Switch(!config.Disabled.Contains(kind), value =>
                {
                    if (value) config.Disabled.Remove(kind);
                    else config.Disabled.Add(kind);
                    changed();
                });
                var order = Choice(new[] { (0, "1-й"), (1, "2-й"), (2, "3-й") }, index, value =>
                {
                    if (index == value) return;
                    config.Order.RemoveAt(index);
                    config.Order.Insert(value, kind);
                    changed();
                    Dispatcher.BeginInvoke(new Action(FillResources));
                }, 81);
                visible.Margin = new(0, 0, 11, 0);
                System.Windows.Automation.AutomationProperties.SetName(visible, $"Показывать {PcStyle.For(kind).Name}");
                System.Windows.Automation.AutomationProperties.SetName(order, $"Позиция {PcStyle.For(kind).Name}");
                Row(resources, PcStyle.For(kind).Name, Ui.Horizontal(visible, order));
            }
            var selector = new StackPanel();
            Row(resources, "Видеокарта", selector);
            _ = FillAdapters(selector, config);
        }
    }

    private async Task FillAdapters(Panel selector, PcSettings config)
    {
        selector.Children.Add(Ui.Text("Чтение адаптеров…", 12, Ui.Muted));
        PcAdapter[] adapters;
        try { adapters = await discoverPcAdapters(); }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or DllNotFoundException or EntryPointNotFoundException)
        { adapters = []; }
        if (section != "pc" || settings.Pc != config) return;
        selector.Children.Clear();
        var choices = new List<(string, string)> { ("", "Автоматически") };
        foreach (var adapter in adapters)
        {
            var duplicate = adapters.Count(item => item.Name == adapter.Name) > 1;
            var label = duplicate ? $"{adapter.Name} · {Array.IndexOf(adapters, adapter) + 1}" : adapter.Name;
            choices.Add((adapter.Id, label));
        }
        if (!choices.Any(item => item.Item1 == config.GpuId)) choices.Add((config.GpuId, "Сохранённая видеокарта недоступна"));
        var combo = Choice(choices, config.GpuId, value => { config.GpuId = value; changed(); }, 228);
        System.Windows.Automation.AutomationProperties.SetName(combo, "Выбор видеокарты");
        foreach (ComboBoxItem item in combo.Items) item.ToolTip = item.Content;
        selector.Children.Add(combo);
        if (adapters.Length == 0)
            selector.Children.Add(Ui.Text("Видеокарты недоступны", 11, Ui.Muted));
    }
}
