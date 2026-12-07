using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Net.Http;
using System.Text.Json;
using Island.Core;
using Island.Platform;

namespace Island.UI;

internal sealed partial class SettingsWindow : ControlWindow
{
    private IslandSettings settings;
    private readonly Action changed, openDeveloper, previewSound;
    private readonly Action reset;
    private readonly Func<string, bool> registerHotkey;
    private readonly Func<Task> refreshWeather;
    private readonly Func<string?> weatherStatus;
    private CancellationTokenSource? citySearch;
    private string section = "appearance";
    private readonly bool timelyAvailable, mouseBatteryAvailable;

    public SettingsWindow(IslandSettings settings, Action changed, Action reset, Action openDeveloper, Action previewSound,
        Func<string, bool> registerHotkey, Func<Task> refreshWeather, Func<string?> weatherStatus, Func<Task<PcAdapter[]>> discoverPcAdapters, Action openPc,
        Func<IReadOnlyList<EarbudDevice>>? bluetoothDevices = null, bool timelyAvailable = false, bool mouseBatteryAvailable = false) : base("Настройки")
    {
        this.settings = settings;
        this.changed = changed;
        this.reset = reset;
        this.openDeveloper = openDeveloper;
        this.previewSound = previewSound;
        this.registerHotkey = registerHotkey;
        this.refreshWeather = refreshWeather;
        this.weatherStatus = weatherStatus;
        this.discoverPcAdapters = discoverPcAdapters;
        this.openPc = openPc;
        this.bluetoothDevices = bluetoothDevices ?? (() => []);
        this.timelyAvailable = timelyAvailable;
        this.mouseBatteryAvailable = mouseBatteryAvailable;
        Closed += (_, _) => citySearch?.Cancel();
        AddNav("appearance", "\uE790", "Внешний вид", Appearance);
        AddNav("behavior", "\uE713", "Поведение", Behavior);
        AddNav("modules", "\uE8B7", "Активности", ActivityModules);
        AddNav("sound", "\uE767", "Звук", Sound);
        AddNav("hub", "\uE8FD", "Главное меню", Hub);
        AddNav("weather", "\uE706", "Погода", ShowWeather);
        if (timelyAvailable) AddNav("timely", "\uE787", "Timely", ShowTimely);
        AddNav("pc", "\uE9D9", "Мониторинг ПК", ShowPcSettings);
        AddNav("bluetooth", Glyph.Bluetooth, "Bluetooth", ShowBluetoothSettings);
        AddNav("dev", "\uE943", "Режим разработчика", this.openDeveloper);
        Appearance();
    }

    public void Refresh(IslandSettings current)
    {
        settings = current;
        switch (section)
        {
            case "behavior": Behavior(); break;
            case "modules": ActivityModules(); break;
            case "sound": Sound(); break;
            case "hub": Hub(); break;
            case "weather": ShowWeather(); break;
            case "pc": ShowPcSettings(); break;
            case "timely": ShowTimely(); break;
            case "bluetooth": ShowBluetoothSettings(); break;
            default: Appearance(); break;
        }
    }

    public void Report(string message) => Status.Text = message;

    private void Hub()
    {
        section = "hub";
        SelectPage(section, "Главное меню");
        var activation = Group("Открытие островка");
        Row(activation, "В простое", Choice(new[]
        {
            (IslandDisplayMode.Capsule, "Постоянная капсула"),
            (IslandDisplayMode.Hover, "Скрыт до наведения"),
            (IslandDisplayMode.Activities, "Только активности")
        }, settings.DisplayMode, value => { settings.DisplayMode = value; changed(); }, 205));
        var options = new[] { (HubAction.None, "Ничего"), (HubAction.Preview, "Показать капсулу"), (HubAction.Menu, "Открыть меню") };
        Row(activation, "Верхняя область активации", Switch(settings.ActivationZone, value => { settings.ActivationZone = value; changed(); }));
        Row(activation, "При наведении", Choice(options, settings.HubHover, value => { settings.HubHover = value; changed(); }));
        Row(activation, "При нажатии", Choice(options, settings.HubClick, value => { settings.HubClick = value; changed(); }));
        Row(activation, "Задержка открытия", Range(0, 2500, settings.HubOpenMs, "0' мс'", value => { settings.HubOpenMs = (int)value; changed(); }, 50));
        Row(activation, "Задержка закрытия", Range(150, 10000, settings.HubCloseMs, "0' мс'", value => { settings.HubCloseMs = (int)value; changed(); }, 50));
        var hotkey = new TextBox { Width = 160, Text = settings.HubHotkey, MaxLength = 36 };
        void SetHotkey()
        {
            var value = hotkey.Text.Trim();
            if (value == settings.HubHotkey) return;
            if (!registerHotkey(value)) { Report("Сочетание занято или записано неверно"); return; }
            settings.HubHotkey = value; changed();
        }
        hotkey.LostKeyboardFocus += (_, _) => SetHotkey();
        hotkey.KeyDown += (_, e) => { if (e.Key == Key.Enter) SetHotkey(); };
        Row(activation, "Глобальная клавиша", hotkey, "Например, Ctrl+Alt+I. Пустое поле отключает клавишу.");
        var list = Group("Разделы и порядок");
        var available = settings.HubOrder.Where(item => (item != HubSection.Timely || timelyAvailable) &&
            (item != HubSection.Mouse || mouseBatteryAvailable)).ToArray();
        for (var index = 0; index < available.Length; index++)
        {
            var from = index;
            var item = available[index];
            void Move(int to)
            {
                var source = settings.HubOrder.IndexOf(item);
                var destination = settings.HubOrder.IndexOf(available[to]);
                (settings.HubOrder[source], settings.HubOrder[destination]) = (settings.HubOrder[destination], settings.HubOrder[source]);
                changed(); Hub();
            }
            var up = Ui.IconButton("\uE70E", "Выше", () => Move(from - 1)); up.IsEnabled = from > 0;
            var down = Ui.IconButton("\uE70D", "Ниже", () => Move(from + 1)); down.IsEnabled = from + 1 < available.Length;
            var showIcon = Switch(item == HubSection.Settings || !settings.HubDisabled.Contains(item), value =>
            {
                if (value) settings.HubDisabled.Remove(item); else settings.HubDisabled.Add(item);
                changed();
            });
            showIcon.IsEnabled = item != HubSection.Settings;
            Row(list, App.SectionName(item), Ui.Horizontal(up, down, showIcon));
        }
    }

    public void ShowWeather()
    {
        citySearch?.Cancel();
        section = "weather";
        SelectPage(section, "Погода", "Open-Meteo · прогноз для выбранного города");
        var page = Group("Регион");
        var query = new TextBox { Width = 176, MaxLength = 85 };
        var city = Ui.Text(settings.WeatherPlace?.Label ?? "Город ещё не выбран", 13, Ui.Accent);
        city.MaxWidth = 250;
        Row(page, "Выбранный город", city);
        var results = new StackPanel();
        async Task Search()
        {
            var name = query.Text.Trim();
            if (name.Length < 2) { Report("Введите хотя бы два символа"); return; }
            citySearch?.Cancel();
            using var request = new CancellationTokenSource();
            citySearch = request;
            results.Children.Clear(); Report("Поиск города…");
            try
            {
                var places = await WeatherProvider.Search(name, request.Token);
                if (section != "weather" || citySearch != request || request.IsCancellationRequested) return;
                Report(places.Length == 0 ? "Город не найден" : "Выберите город с нужным регионом и страной");
                foreach (var place in places)
                {
                    var button = Ui.Button(place.Label, () => { settings.WeatherPlace = place; city.Text = place.Label; changed(); });
                    button.Margin = new(0, 0, 0, 4);
                    results.Children.Add(button);
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or KeyNotFoundException or InvalidOperationException)
            {
                if (!request.IsCancellationRequested && citySearch == request) Report("Не удалось получить результаты поиска");
            }
            finally { if (citySearch == request) citySearch = null; }
        }
        query.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Search(); };
        Row(page, "Название города", Ui.Horizontal(query, Ui.Button("Найти", () => _ = Search())));
        page.Children.Add(results);
        var options = Group("Прогноз");
        Row(options, "Включить погоду", Switch(settings.For(Module.Weather).Enabled, value => { settings.For(Module.Weather).Enabled = value; changed(); }));
        Row(options, "Единицы температуры", Choice(new[] { (false, "Цельсий"), (true, "Фаренгейт") }, settings.WeatherFahrenheit,
            value => { settings.WeatherFahrenheit = value; changed(); }));
        Row(options, "Интервал обновления", Range(15, 180, settings.WeatherMinutes, "0' мин'", value => { settings.WeatherMinutes = (int)value; changed(); }, 5));
        Row(options, "Закрепить в островке", Switch(settings.WeatherPinned, value => { settings.WeatherPinned = value; changed(); }));
        Row(options, "Обновить данные", Ui.Button("Обновить", async () =>
        {
            if (!settings.For(Module.Weather).Enabled || settings.WeatherPlace is null) { Report("Включите погоду и выберите город"); return; }
            await refreshWeather(); Report(weatherStatus() ?? "Прогноз обновлён");
        }));
    }

    private void Appearance()
    {
        section = "appearance";
        SelectPage(section, "Внешний вид", "Настройте материал и размещение островка.");
        var materials = Group("Материал");
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(0, 5, 0, 5) };
        var themeButtons = new List<(Button Button, IslandTheme Theme)>();
        foreach (var (value, label, fill) in new[] { (IslandTheme.Black, "Black", "#08090C"), (IslandTheme.ClearGlass, "Clear Glass", "#687D9F"), (IslandTheme.TintedGlass, "Tinted Glass", "#657FD3") })
        {
            var button = Ui.Button(label, () => { settings.Theme = value; UpdateMaterial(); changed(); });
            var card = new StackPanel();
            card.Children.Add(new Border
            {
                Width = 54, Height = 19, CornerRadius = new(10), Margin = new(0, 1, 0, 7),
                Background = new LinearGradientBrush(((SolidColorBrush)Ui.Brush(fill)).Color, Color.FromRgb(19, 24, 37), 65),
                BorderBrush = Ui.Brush("#8290AE"), BorderThickness = new(1)
            });
            card.Children.Add(Ui.Text(label, 12, bold: true));
            button.Content = card;
            button.Margin = new(3);
            cards.Children.Add(button);
            themeButtons.Add((button, value));
        }
        void UpdateMaterial()
        {
            foreach (var (button, theme) in themeButtons)
            {
                button.Background = theme == settings.Theme ? Ui.Brush("#314579") : Ui.Resource("Control");
                button.BorderBrush = theme == settings.Theme ? Ui.Accent : Ui.Resource("Stroke");
            }
        }
        UpdateMaterial();
        materials.Children.Add(cards);
        var tint = new TextBox { Width = 88, MaxLength = 7, Text = settings.Tint, ToolTip = "Цвет в формате #RRGGBB" };
        var swatch = new Border { Width = 21, Height = 21, CornerRadius = new(6), Margin = new(0, 0, 8, 0), Background = Ui.Brush(settings.Tint) };
        tint.TextChanged += (_, _) =>
        {
            tint.BorderBrush = IslandSettings.IsTint(tint.Text) ? Ui.Resource("Stroke") : Ui.Brush("#F4A8B5");
            if (!IslandSettings.IsTint(tint.Text)) return;
            settings.Tint = tint.Text;
            swatch.Background = Ui.Brush(tint.Text);
            changed();
        };
        Row(materials, "Оттенок", Ui.Horizontal(swatch, tint), "Цвет для Tinted Glass");
        Row(materials, "Непрозрачность", Range(.12, 1, settings.Opacity, "P0", v => { settings.Opacity = v; changed(); }), "В режимах Glass");
        Row(materials, "Мягкость стекла", Range(0, 1, settings.Blur, "P0", v => { settings.Blur = v; changed(); }), "Имитация стекла внутри капсулы");
        var idle = Group("Капсула в простое");
        var clockFormat = Choice(new[] { (IdleClockFormat.Hours24, "24 часа"), (IdleClockFormat.Hours12, "12 часов") },
            settings.IdleClockFormat, value => { settings.IdleClockFormat = value; changed(); });
        var clockSeconds = Switch(settings.IdleClockSeconds, value => { settings.IdleClockSeconds = value; changed(); });
        void EnableClockOptions() => clockFormat.IsEnabled = clockSeconds.IsEnabled = settings.IdleContent != IdleCapsuleContent.Empty;
        Row(idle, "Содержимое", Choice(new[]
        {
            (IdleCapsuleContent.Empty, "Пустая капсула"),
            (IdleCapsuleContent.Clock, "Часы"),
            (IdleCapsuleContent.ClockAndDate, "Часы и дата")
        }, settings.IdleContent, value => { settings.IdleContent = value; EnableClockOptions(); changed(); }));
        Row(idle, "Формат времени", clockFormat);
        Row(idle, "Показывать секунды", clockSeconds);
        EnableClockOptions();
        var place = Group("Размещение");
        var screens = new List<(string, string)> { ("", "Основной монитор") };
        screens.AddRange(DesktopSignals.Displays().Select(d => (d.Id, d.Label)));
        if (!screens.Any(x => x.Item1 == settings.Monitor)) screens.Add((settings.Monitor, "Отключённый монитор"));
        Row(place, "Монитор", Choice(screens, settings.Monitor, v => { settings.Monitor = v; changed(); }, 230));
        Row(place, "Размер", Range(.75, 1.65, settings.Scale, "P0", v => { settings.Scale = v; changed(); }));
        Row(place, "Отступ сверху", Range(0, 96, settings.TopOffset, "0' DIP'", v => { settings.TopOffset = v; changed(); }, 1));
    }

    private void Behavior()
    {
        section = "behavior";
        SelectPage(section, "Поведение", "Выберите, когда островок раскрывается и появляется поверх окон.");
        var interactions = Group("Островок");
        Row(interactions, "Раскрытие", Choice(new[] { (ExpansionMode.Hover, "При наведении"), (ExpansionMode.Click, "По нажатию"), (ExpansionMode.Both, "Наведение и нажатие") }, settings.Expansion, v => { settings.Expansion = v; changed(); }));
        Row(interactions, "Анимации", Switch(settings.Animations, v => { settings.Animations = v; changed(); }));
        Row(interactions, "Двойные активности", Switch(settings.PairActivities, v => { settings.PairActivities = v; changed(); }));
        Row(interactions, "Скрывать в полноэкранном режиме", Switch(settings.HideFullscreen, v => { settings.HideFullscreen = v; changed(); }));
        var system = Group("Windows");
        Row(system, "Энергопотребление", Choice(new[] { (EnergyMode.Automatic, "Автоматический"), (EnergyMode.Normal, "Обычный"), (EnergyMode.Economical, "Экономичный") }, settings.Energy, v => { settings.Energy = v; changed(); }), "Автоматический режим экономит заряд при работе от батареи");
        Row(system, "Запускать при входе в Windows", Switch(settings.Autostart, v => { settings.Autostart = v; changed(); }));
        Row(system, "Настройки по умолчанию", Ui.Button("Восстановить", reset));
        var version = typeof(App).Assembly.GetName().Version?.ToString(3);
        Row(Group("О приложении"), $"Island {version}", Ui.Text("smokelnk", 13, Ui.Muted));
    }

    private void ActivityModules()
    {
        section = "modules";
        SelectPage(section, "Активности", "События с большим приоритетом идут первыми. При равном приоритете действует порядок поступления.");
        foreach (var (module, info) in Modules.All)
        {
            if (module == Module.Bluetooth || (module == Module.Mouse && !mouseBatteryAvailable) ||
                (module == Module.Timely && !timelyAvailable)) continue;
            var item = settings.For(module);
            var group = Group(info.Name);
            Row(group, module == Module.Mouse ? "Интеграция с MouseBattery" : "Включено", Switch(item.Enabled, v => { item.Enabled = v; changed(); }));
            Row(group, "Приоритет", Range(0, 100, item.Priority, "0", v => { item.Priority = (int)v; changed(); }, 1));
            Row(group, "Тип демонстрации", Choice(new[] { (EventPolicy.Persistent, "Постоянная"), (EventPolicy.Temporary, "Временное событие") }, item.Policy, v => { item.Policy = v; changed(); }));
            Row(group, "Длительность события", Range(1, 30, item.Seconds, "0' с'", v => { item.Seconds = (int)v; changed(); }, 1));
            if (module == Module.Music) MusicOptions(group);
            if (module == Module.Mouse)
                Row(group, "Звук MouseBattery", Switch(settings.MouseSound, v => { settings.MouseSound = v; changed(); }));
        }
    }

    private void MusicOptions(StackPanel group)
    {
        var custom = new StackPanel { Visibility = settings.MusicPause == MusicPauseMode.Custom ? Visibility.Visible : Visibility.Collapsed };
        Row(group, "Скрывать после паузы", Choice(new[]
        {
            (MusicPauseMode.Immediately, "Сразу"), (MusicPauseMode.Seconds30, "Через 30 секунд"),
            (MusicPauseMode.Minute1, "Через 1 минуту"), (MusicPauseMode.Minutes3, "Через 3 минуты"),
            (MusicPauseMode.Minutes5, "Через 5 минут"), (MusicPauseMode.Minutes10, "Через 10 минут"),
            (MusicPauseMode.Never, "Никогда"), (MusicPauseMode.Custom, "Пользовательское значение")
        }, settings.MusicPause, v => { settings.MusicPause = v; custom.Visibility = v == MusicPauseMode.Custom ? Visibility.Visible : Visibility.Collapsed; changed(); }, 194));
        var seconds = new TextBox { Width = 90, MaxLength = 5, Text = settings.MusicPauseSeconds.ToString() };
        seconds.TextChanged += (_, _) =>
        {
            var valid = int.TryParse(seconds.Text, out var value) && value is >= 1 and <= 86400;
            seconds.BorderBrush = Ui.Resource(valid ? "Stroke" : "Accent");
            if (valid) { settings.MusicPauseSeconds = value; changed(); }
        };
        Row(custom, "Задержка в секундах", seconds, "От 1 до 86 400 секунд");
        group.Children.Add(custom);
        Row(group, "Скрывать музыку, когда открыт источник воспроизведения", Choice(new[]
        {
            (MusicWindowMode.Off, "Выключено"), (MusicWindowMode.Foreground, "Активное окно"),
            (MusicWindowMode.Visible, "Окно видно на мониторе")
        }, settings.MusicWindow, v => { settings.MusicWindow = v; changed(); }, 194));
        var colors = new StackPanel();
        group.Children.Add(colors);
        BuildMusicColorOptions(colors);
    }

    private void Sound()
    {
        section = "sound";
        SelectPage(section, "Звук", "Один короткий сигнал для временного события.");
        var group = Group();
        Row(group, "Звуки событий", Switch(settings.Sounds, v => { settings.Sounds = v; changed(); }));
        Row(group, "Сигнал таймера", Switch(settings.TimerSound, v => { settings.TimerSound = v; changed(); }));
        Row(group, "Громкость сигнала", Range(0, 1, settings.SoundVolume, "P0", v => { settings.SoundVolume = v; changed(); }));
        Row(group, "Проверка уровня", Ui.Button("Прослушать", previewSound));
    }
}
