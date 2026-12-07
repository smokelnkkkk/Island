using System.Windows;
using System.Windows.Controls;
using Island.Core;

namespace Island.UI;

internal sealed class DeveloperWindow : ControlWindow
{
    private readonly IReadOnlyDictionary<Module, DemoProvider> providers;
    private readonly Action<Module[]> batch;
    private readonly Action clear;
    private readonly Action<bool> simulateFullscreen;
    private readonly Action<PcDemo> pcDemo;
    private readonly Action<EarbudDemo> earbudDemo;
    private Module selected = Module.Music;
    private string section = "samples";
    private bool simulated, updating;
    private TextBox? title, subtitle, details;
    private TextBlock? progressState;
    private CheckBox? progressToggle;
    private readonly HashSet<Module> selection = [Module.Music, Module.Timer, Module.Notifications];

    public DeveloperWindow(IReadOnlyDictionary<Module, DemoProvider> providers, Action<Module[]> batch, Action clear,
        bool simulated, Action<bool> simulateFullscreen, Action<PcDemo> pcDemo, Action<EarbudDemo> earbudDemo) : base("Режим разработчика")
    {
        this.providers = providers;
        this.batch = batch;
        this.clear = clear;
        this.simulated = simulated;
        this.simulateFullscreen = simulateFullscreen;
        this.pcDemo = pcDemo;
        this.earbudDemo = earbudDemo;
        AddNav("samples", "\uE943", "Симуляция", Samples);
        AddNav("scenarios", "\uE8B7", "Сценарии", Scenarios);
        AddNav("pc", "\uE9D9", "Мониторинг ПК", PcScenarios);
        AddNav("bluetooth", Glyph.Bluetooth, "Bluetooth", EarbudScenarios);
        foreach (var provider in providers.Values) provider.Changed += DataChanged;
        Closed += (_, _) => { foreach (var provider in providers.Values) provider.Changed -= DataChanged; };
        Samples();
    }

    public void Report(ActivityView view, int queue, bool hidden)
    {
        var active = view.Primary is null ? "нет активностей" : Modules.All[view.Primary.Module].Name;
        if (view.Secondary is not null) active += " + " + Modules.All[view.Secondary.Module].Name;
        if (view.Transient) active += " · временное событие";
        Status.Text = $"{(hidden ? "Скрыт · " : "")}{active}   /   В очереди: {queue}";
    }

    public void ResetInputs()
    {
        simulated = false;
        if (section == "scenarios") Scenarios();
        else if (section == "samples") FillFields(true);
    }

    private void Samples()
    {
        section = "samples";
        SelectPage(section, "Симуляция", "Все данные демонстрационные. Действия в островке меняют только состояние симулятора.");
        var choose = Group();
        Row(choose, "Модуль", Choice(Modules.All.Select(x => (x.Key, x.Value.Name)), selected, value => { selected = value; Samples(); }));
        var provider = providers[selected];
        var start = Ui.Button("Запустить", provider.Start, true);
        start.Margin = new(0, 0, 7, 0);
        Row(choose, "Активность", Ui.Horizontal(start, Ui.Button("Остановить", provider.Stop)));
        var editor = Group("Данные активности");
        title = Input(provider.Sample.Title, 95);
        subtitle = Input(provider.Sample.Subtitle, 110);
        details = Input(provider.Sample.Details, 170);
        Row(editor, "Заголовок", title, selected == Module.Music ? "Название трека" : null);
        Row(editor, "Подзаголовок", subtitle, selected switch { Module.Music => "Исполнитель", Module.Timely => "Кабинет", Module.Downloads => "Скорость", _ => null });
        Row(editor, "Подробности", details);
        title.TextChanged += (_, _) => Edit();
        subtitle.TextChanged += (_, _) => Edit();
        details.TextChanged += (_, _) => Edit();

        var actions = Group("Управление");
        progressToggle = null;
        progressState = Ui.Text("", 13, Ui.Accent, true);
        if (provider.Sample.Progress is double initial)
        {
            Row(actions, "Установить прогресс", Range(0, 1, initial, "P0", v => Edit(v)));
            Row(actions, "Текущий прогресс", progressState);
            if (selected != Module.Timer)
            {
                progressToggle = Switch(provider.AnimateProgress, provider.SetProgressSimulation);
                Row(actions, "Симулировать прогресс", progressToggle);
            }
        }
        if (selected == Module.Timer)
        {
            var run = Ui.Button("Старт / пауза", () => { if (!provider.Active) provider.Start(); provider.Execute(ActivityCommand.Toggle, "demo"); });
            run.Margin = new(0, 0, 5, 0);
            var toggleMode = Ui.Button("Сменить режим", () => { if (!provider.Active) provider.Start(); provider.Execute(ActivityCommand.ToggleStopwatch, "demo"); });
            toggleMode.Margin = new(0, 0, 5, 0);
            Row(actions, "Таймер / секундомер", Ui.Horizontal(run, toggleMode, Ui.Button("Сброс", () => provider.Execute(ActivityCommand.Reset, "demo"))));
        }
        if (selected == Module.Usb)
        {
            void Usb(string state) { provider.Edit(provider.Sample.Title, state, provider.Sample.Details, null); provider.Start(); }
            var attach = Ui.Button("Подключение", () => Usb("Устройство подключено"));
            attach.Margin = new(0, 0, 6, 0);
            Row(actions, "Тип USB-события", Ui.Horizontal(attach, Ui.Button("Отключение", () => Usb("Устройство отключено"))));
        }
        FillFields(true);
    }

    private void PcScenarios()
    {
        section = "pc";
        SelectPage(section, "Мониторинг ПК", "Образцы отмечены в капсуле как «Демо».");
        var group = Group();
        foreach (var (scenario, label) in new[]
        {
            (PcDemo.Low, "Низкая нагрузка"), (PcDemo.Normal, "Обычная нагрузка"), (PcDemo.High, "Высокая нагрузка"),
            (PcDemo.Wave, "Плавное изменение"), (PcDemo.Warning, "Предупреждение"), (PcDemo.Unavailable, "Недоступные метрики")
        }) Row(group, label, Ui.Button("Показать", () => pcDemo(scenario)));
    }

    private void EarbudScenarios()
    {
        section = "bluetooth";
        SelectPage(section, "Bluetooth", "Демо · HUAWEI FreeBuds 7i");
        var group = Group("События и заряд");
        foreach (var (scenario, label) in new[]
        {
            (EarbudDemo.Connected, "Подключение"), (EarbudDemo.Disconnected, "Отключение"),
            (EarbudDemo.Separate, "Разный заряд наушников"), (EarbudDemo.Case, "Заряд кейса"),
            (EarbudDemo.Overall, "Только общий заряд"), (EarbudDemo.Low, "Низкий заряд"), (EarbudDemo.Unknown, "Неизвестный заряд")
        }) Row(group, label, Ui.Button("Показать", () => earbudDemo(scenario)));
        Group("Внешний вид").Children.Add(new EarbudAppearanceEditor(new(), _ => { }, true));
    }

    private void Scenarios()
    {
        section = "scenarios";
        SelectPage(section, "Сценарии", "В строке состояния видны текущие активности и очередь временных событий.");
        var quick = Group("Быстрые проверки");
        Row(quick, "Двойная активность", Ui.Button("Музыка + таймер", () => batch([Module.Music, Module.Timer])));
        Row(quick, "Очередь событий", Ui.Button("Запустить серию", () => batch([Module.Volume, Module.Battery, Module.Usb, Module.Notifications])));
        Row(quick, "Имитировать полноэкранный режим", Switch(simulated, v => { simulated = v; simulateFullscreen(v); }));
        Row(quick, "Вся симуляция", Ui.Button("Сбросить", clear));

        var choose = Group("Одновременный запуск");
        Row(choose, "Выбранные модули", Ui.Button("Запустить вместе", () => batch(Modules.All.Keys.Where(selection.Contains).ToArray()), true));
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new(2, 6, 1, 4) };
        foreach (var (module, info) in Modules.All)
        {
            var check = Switch(selection.Contains(module), enabled => { if (enabled) selection.Add(module); else selection.Remove(module); }, info.Name);
            check.Margin = new(0, 5, 0, 5);
            grid.Children.Add(check);
        }
        choose.Children.Add(grid);
    }

    private void Edit(double? overrideProgress = null)
    {
        if (updating || title is null || subtitle is null || details is null) return;
        var provider = providers[selected];
        provider.Edit(title.Text, subtitle.Text, details.Text, overrideProgress ?? provider.Sample.Progress);
    }

    private void DataChanged() { if (section == "samples") FillFields(false); }

    private void FillFields(bool force)
    {
        if (title is null || subtitle is null || details is null || progressState is null) return;
        updating = true;
        var current = providers[selected];
        if ((force || !title.IsKeyboardFocusWithin) && title.Text != current.Sample.Title) title.Text = current.Sample.Title;
        if ((force || !subtitle.IsKeyboardFocusWithin) && subtitle.Text != current.Sample.Subtitle) subtitle.Text = current.Sample.Subtitle;
        if ((force || !details.IsKeyboardFocusWithin) && details.Text != current.Sample.Details) details.Text = current.Sample.Details;
        progressState.Text = current.Sample.Progress?.ToString("P0") ?? "—";
        if (progressToggle is not null && progressToggle.IsChecked != current.AnimateProgress) progressToggle.IsChecked = current.AnimateProgress;
        updating = false;
    }

    private static TextBox Input(string value, int limit) => new() { Text = value, Width = 250, MaxLength = limit };
}
