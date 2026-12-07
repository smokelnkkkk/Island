using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Island.Core;
using Island.Platform;
using Island.UI;

namespace Island;

public partial class App
{
    private ActivationWindow? activationZone;
    private WeatherProvider? weather;
    private DispatcherTimer? hubOpen, hubClose;
    private bool hubShown, hubPreview, hubBlocked;
    private HubSection? hubPage;
    private StackPanel? hubBody;
    private TextBlock? hubReadout;
    private TextBlock? hubNotice;
    private Grid? hubLayout;
    private DockPanel? hubHeader;
    private Border? clockProgress;
    private Grid? clockTrack;
    private ActivityCard? hubMedia;
    private (Module, string)? hubMediaKey;
    private int clockHours, clockMinutes = 5, clockSeconds, clockField = 1;

    internal static string SectionName(HubSection section) => section switch
    {
        HubSection.Weather => "Погода", HubSection.Timer => "Таймер", HubSection.Stopwatch => "Секундомер",
        HubSection.Music => "Музыка", HubSection.Volume => "Громкость", HubSection.Battery => "Батарея",
        HubSection.Mouse => "Мышь", HubSection.Timely => "Timely", HubSection.Pc => "Мониторинг ПК",
        HubSection.Bluetooth => "Bluetooth", _ => "Настройки"
    };

    private void InitHub(string folder)
    {
        weather = new(folder);
        Register(weather);
        weather.Changed += () => { if (hubShown && hubPage == HubSection.Weather) DrawWeather(); };
        activationZone = new(pointerCheck);
        hubOpen = new(DispatcherPriority.Input);
        hubClose = new(DispatcherPriority.Background);
        hubOpen.Tick += (_, _) => { hubOpen.Stop(); ActivateHub(settings.HubHover); };
        hubClose.Tick += (_, _) => { hubClose.Stop(); CloseHub(); };
        activationZone.Entered += () =>
        {
            hubClose.Stop();
            if (hubShown || settings.HubHover == HubAction.None) return;
            hubOpen.Interval = TimeSpan.FromMilliseconds(Math.Max(1, settings.HubOpenMs));
            hubOpen.Start();
        };
        activationZone.Departed += () => { hubOpen.Stop(); ScheduleHubClose(); };
        activationZone.Invoked += () => { hubOpen.Stop(); ActivateHub(settings.HubClick); };
        island.MenuRequested += () => OpenHub();
        tray.HubDragEscape += () => hubTiles?.Cancel();
        island.HubPointer += inside => { if (inside) hubClose.Stop(); else ScheduleHubClose(); };
        if (!diagnosticMode) tray.SetHubHotkey(settings.HubHotkey);
        weather.Configure(settings, false);
    }

    private void UpdateHubDesktop(Display? target, bool fullscreen)
    {
        hubBlocked = paused || fullscreen || target is null;
        if (!diagnosticMode) tray.SetHubHotkey(hubBlocked ? "" : settings.HubHotkey);
        RefreshActivation(target);
        if (hubBlocked)
        {
            hubOpen?.Stop();
            if (hubShown) CloseHub();
        }
    }

    private void RefreshActivation(Display? target)
    {
        var enabled = (!diagnosticMode || pointerCheck) && !hubBlocked && !hubShown && manager.View.Primary is null &&
            settings.DisplayMode == IslandDisplayMode.Hover && settings.ActivationZone &&
            (settings.HubHover != HubAction.None || settings.HubClick != HubAction.None);
        if (!enabled) hubOpen?.Stop();
        activationZone?.Place(target, enabled, settings.TopOffset);
    }

    private void ScheduleHubClose()
    {
        if (!hubShown || hubClose is null || hubEditing) return;
        hubClose.Interval = TimeSpan.FromMilliseconds(settings.HubCloseMs);
        hubClose.Stop(); hubClose.Start();
    }

    private void ActivateHub(HubAction action)
    {
        if (hubBlocked || action == HubAction.None) return;
        if (action == HubAction.Menu) { OpenHub(); return; }
        if (hubShown) return;
        hubShown = hubPreview = true;
        RefreshActivation(IslandDisplay());
        island.ShowHub(IslandWindow.CreateRestButton(() => OpenHub()), 32, 132);
        ScheduleHubClose();
    }

    private bool EnabledSection(HubSection section) => section == HubSection.Settings || !settings.HubDisabled.Contains(section) && section switch
    {
        HubSection.Weather => settings.For(Module.Weather).Enabled,
        HubSection.Timer or HubSection.Stopwatch => settings.For(Module.Timer).Enabled,
        HubSection.Music => settings.For(Module.Music).Enabled,
        HubSection.Volume => (real.GetValueOrDefault(Module.Volume) as VolumeProvider)?.Snapshot is not null,
        HubSection.Battery => real.GetValueOrDefault(Module.Battery)?.Available == true,
        HubSection.Mouse => MouseBatteryAvailable && settings.For(Module.Mouse).Enabled,
        HubSection.Timely => TimelyAvailable && settings.For(Module.Timely).Enabled,
        HubSection.Pc => settings.For(Module.Pc).Enabled,
        HubSection.Bluetooth => settings.For(Module.Bluetooth).Enabled,
        _ => true
    };

    private void OpenHub(HubSection? section = null, DayOfWeek? scheduleDay = null, bool demoSchedule = false,
        bool directPc = false, PcDemo? demonstration = null)
    {
        if (hubBlocked) return;
        hubTiles?.Cancel();
        hubTiles = null;
        if (section is not null) hubEditing = false;
        CancelMouseQuery();
        ClosePcPanel();
        if (section is { } requested && !EnabledSection(requested) &&
            !(requested == HubSection.Timely && scheduleDay.HasValue && (TimelyAvailable || demoSchedule) && settings.For(Module.Timely).Enabled) &&
            !(requested == HubSection.Pc && directPc && settings.For(Module.Pc).Enabled)) section = null;
        if (section == HubSection.Pc && demonstration is PcDemo scenario) LoadPcDemo(scenario);
        timelyDemoPage = section == HubSection.Timely && demoSchedule;
        timelyDay = scheduleDay ?? DateTime.Today.DayOfWeek;
        hubClose?.Stop();
        hubShown = true;
        RefreshActivation(IslandDisplay());
        hubPreview = false;
        hubPage = section;
        hubReadout = null;
        hubMediaKey = null;
        hubMedia?.StopIndicator(); hubMedia = null;
        var layout = hubLayout = new Grid { Margin = new(17, 10, 17, 14) };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var header = hubHeader = new DockPanel { LastChildFill = true, Margin = new(0, 0, 0, 6) };
        if (section is not null)
        {
            var back = ToolButton(Glyph.Back, "Главное меню", () => OpenHub());
            back.Margin = new(0, 0, 8, 0);
            header.Children.Add(back);
            var title = Ui.Text(SectionName(section.Value), 14, bold: true);
            title.VerticalAlignment = VerticalAlignment.Center; header.Children.Add(title);
        }
        else
        {
            header.LastChildFill = true;
            var marker = new Border { Width = 20, Height = 2, CornerRadius = new(1), Margin = new(0, 2, 0, 4), Background = Ui.Brush("#747B86") };
            header.Children.Add(new Grid { Children = { marker } });
            if (hubEditing)
            {
                var done = Ui.Button("Готово", ToggleHubEditor);
                done.Focusable = false;
                done.MinHeight = 27;
                done.Padding = new(10, 4, 10, 4);
                DockPanel.SetDock(done, Dock.Right);
                header.Children.Insert(0, done);
            }
        }
        layout.Children.Add(header);
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        hubNotice = Ui.Text("", 13, Ui.Accent, true);
        hubNotice.Margin = new(0, 0, 0, 5);
        hubNotice.MouseLeftButtonUp += (_, _) =>
        {
            if (manager.View is { Transient: true, Primary.Module: Module.Mouse }) _ = OpenMouseBattery();
        };
        Ui.At(layout, hubNotice, 2, 0);
        ReportHubEvent(manager.View);
        hubBody = new StackPanel();
        var scroll = new ScrollViewer { Content = hubBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        Ui.At(layout, scroll, 1, 0);
        weather?.Configure(settings, section == HubSection.Weather);
        switch (section)
        {
            case HubSection.Weather: DrawWeather(); break;
            case HubSection.Timer or HubSection.Stopwatch: DrawClock(section == HubSection.Stopwatch); break;
            case HubSection.Music:
                (real.GetValueOrDefault(Module.Music) as MusicProvider)?.RefreshForHub();
                DrawMedia(); break;
            case HubSection.Volume: DrawMedia(); break;
            case HubSection.Battery: DrawBattery(); break;
            case HubSection.Mouse: _ = DrawMouseBattery(); break;
            case HubSection.Timely: DrawTimely(); break;
            case HubSection.Pc: DrawPc(); break;
            case HubSection.Bluetooth: DrawBluetooth(); break;
            case HubSection.Settings:
                var themes = new WrapPanel();
                foreach (var value in Enum.GetValues<IslandTheme>()) Add(themes, value.ToString(), () => { settings.Theme = value; ApplySettings(); });
                hubBody.Children.Add(themes);
                Add(hubBody, "Все настройки", () => { CloseHub(); OpenSettings(); });
                break;
            default:
                BuildMainMenu(layout);
                break;
        }
        ConfigurePc();
        RefreshHubSize();
        ScheduleProgress();
    }

    private static int Columns(int count) => count switch { > 6 => 4, > 4 => 3, _ => 2 };

    private void RefreshHubSize()
    {
        if (hubLayout is null || hubBody is null || hubHeader is null || !hubShown || hubPreview) return;
        var preferred = hubPage switch
        {
            null => Math.Max(hubEditing ? 320 : 0, Columns(settings.HubOrder.Count(EnabledSection)) * 83 + 44),
            HubSection.Weather => 388, HubSection.Timer => 350, HubSection.Stopwatch => 300,
            HubSection.Timely => 396, HubSection.Pc => 424, HubSection.Bluetooth => 364,
            HubSection.Music or HubSection.Volume => 320, _ => 294
        };
        var width = Math.Min(preferred, island.HubWidthLimit);
        var available = new Size(width - 38, double.PositiveInfinity);
        hubHeader.Measure(available);
        hubBody.Measure(available);
        var notice = 0d;
        if (hubNotice is { Visibility: Visibility.Visible }) { hubNotice.Measure(available); notice = hubNotice.DesiredSize.Height; }
        var height = hubHeader.DesiredSize.Height + hubBody.DesiredSize.Height + notice + hubLayout.Margin.Top + hubLayout.Margin.Bottom + 6;
        island.ShowHub(hubLayout, Math.Clamp(Math.Ceiling(height), 56, hubPage == HubSection.Pc ? island.HubHeightLimit : 406), width);
    }

    private Button SectionTile(HubSection section, double width)
    {
        var label = section == HubSection.Pc ? "Мониторинг" : SectionName(section);
        var (glyph, accent) = IslandGlyph.Section(section);
        var icon = new Border
        {
            Width = 43, Height = 43, CornerRadius = new(15), Margin = new(0, 0, 0, 5),
            Background = Ui.Brush("#19" + accent[1..]), BorderBrush = Ui.Brush("#34" + accent[1..]), BorderThickness = new(1),
            Child = IslandGlyph.Icon(glyph, 23, Ui.Brush(accent))
        };
        var title = Ui.Text(label, section is HubSection.Stopwatch or HubSection.Pc ? 10.5 : 11.5, bold: true);
        title.TextAlignment = TextAlignment.Center;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var body = new StackPanel { Children = { icon, title }, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Style = (Style)FindResource("HubTileButton"),
            Content = body, Width = width - 3, Height = 72, Margin = new(1.5),
            Padding = new(2, 3, 2, 3), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Focusable = false
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => { if (!hubEditing) OpenHub(section); };
        if (hubEditing) return button;
        var highlight = new SolidColorBrush(Colors.White) { Opacity = 0 };
        button.Background = highlight;
        var press = new ScaleTransform(1, 1);
        body.RenderTransform = press;
        body.RenderTransformOrigin = new(.5, .5);
        void Transition(Animatable target, DependencyProperty property, double next, int milliseconds)
        {
            if ((double)target.GetAnimationBaseValue(property) == next &&
                (settings.Animations && !economical || (double)target.GetValue(property) == next)) return;
            var from = (double)target.GetValue(property);
            target.SetValue(property, next);
            target.BeginAnimation(property, settings.Animations && !economical && from != next
                ? new DoubleAnimation(from, next, TimeSpan.FromMilliseconds(milliseconds))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                } : null, HandoffBehavior.SnapshotAndReplace);
        }

        void Hover(bool inside) => Transition(highlight, Brush.OpacityProperty,
            inside ? (settings.Theme == IslandTheme.Black ? .085 : .065) : 0, 135);
        void Press(bool down)
        {
            var scale = down && settings.Animations && !economical ? .94 : 1;
            Transition(press, ScaleTransform.ScaleXProperty, scale, down ? 90 : 165);
            Transition(press, ScaleTransform.ScaleYProperty, scale, down ? 90 : 165);
        }
        button.MouseEnter += (_, _) =>
        {
            Hover(true);
            Press(button.IsMouseCaptured && System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed);
        };
        button.MouseLeave += (_, _) => { Hover(false); Press(false); };
        button.PreviewMouseLeftButtonDown += (_, _) => Press(true);
        button.PreviewMouseLeftButtonUp += (_, _) => Press(false);
        button.LostMouseCapture += (_, _) => Press(false);
        return button;
    }

    private static Button ToolButton(Glyph glyph, string label, Action action, bool prominent = false, bool showLabel = false)
    {
        var button = Ui.Button(label, action, prominent);
        button.Padding = showLabel ? new(12, 6, 14, 6) : new(6);
        button.MinWidth = 30; button.MinHeight = 30;
        button.Focusable = false;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        var color = prominent ? Ui.Brush("#18232B") : Ui.Ink;
        var icon = IslandGlyph.Icon(glyph, 17, color);
        if (showLabel)
        {
            var text = Ui.Text(label, 13, color, true); text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new(6, 0, 0, 0);
            button.Content = Ui.Horizontal(icon, text);
        }
        else button.Content = icon;
        return button;
    }

    private static void Add(Panel row, string label, Action click, bool prominent = false)
    {
        var button = Ui.Button(label, click, prominent);
        button.Margin = new(0, 0, 5, 5);
        row.Children.Add(button);
    }

    private void CloseHub()
    {
        if (!hubShown) return;
        hubTiles?.Cancel();
        hubTiles = null;
        hubEditing = false;
        CancelMouseQuery();
        ClosePcPanel();
        hubShown = hubPreview = false;
        hubPage = null;
        hubClose?.Stop();
        hubMedia?.StopIndicator(); hubMedia = null;
        hubBody = null; hubReadout = null;
        hubNotice = null;
        hubLayout = null; hubHeader = null; clockTrack = null; clockProgress = null;
        island.ShowHub(null);
        RefreshActivation(IslandDisplay());
        weather?.Configure(settings, false);
        ConfigurePc();
        ScheduleProgress();
    }

    private Activity? HubMedia() => hubPage == HubSection.Music ? (real.GetValueOrDefault(Module.Music) as MusicProvider)?.Snapshot :
        (real.GetValueOrDefault(Module.Volume) as VolumeProvider)?.Snapshot;

    private void DrawMedia()
    {
        if (hubBody is null) return;
        var media = HubMedia();
        if (hubMediaKey != media?.Key || hubBody.Children.Count == 0)
        {
            hubMedia?.StopIndicator(); hubMedia = null;
            hubMediaKey = media?.Key;
            hubBody.Children.Clear();
            if (media is null)
            {
                hubBody.Children.Add(Ui.Text(hubPage == HubSection.Music ? "Нет активных медиасессий" : "Нет активной медиасессии", 14, Ui.Muted));
                RefreshHubSize();
                return;
            }
            hubMedia = new ActivityCard(media, Execute) { Height = 115 };
            hubBody.Children.Add(hubMedia);
            hubMedia.Reveal(115);
            RefreshHubSize();
        }
        if (media is not null)
        {
            hubMedia?.SetMusicAppearance(settings, economical);
            hubMedia?.Update(media, settings.Animations && !economical);
        }
    }

    private void DrawBattery()
    {
        var reading = SystemPower.Battery();
        hubBody!.Children.Clear();
        hubBody.Children.Add(Ui.Text(reading.Present ? $"{reading.Percent}%" : "Батарея недоступна", 26, bold: true));
        if (reading.Present) hubBody.Children.Add(Ui.Text(reading.Charging ? "Идёт зарядка" : reading.OnAc ? "От сети" : "От батареи", 13, Ui.Muted));
    }

    private void DrawWeather()
    {
        if (hubBody is null) return;
        hubBody.Children.Clear();
        if (settings.WeatherPlace is null)
        {
            var choose = ToolButton(Glyph.Location, "Выбрать город", OpenWeatherSettings, true, true);
            choose.HorizontalAlignment = HorizontalAlignment.Left;
            hubBody.Children.Add(choose); RefreshHubSize(); return;
        }
        if (weather?.Data is { } data)
        {
            var fahrenheit = settings.WeatherFahrenheit;
            var hero = new Grid { Margin = new(0, 1, 0, 9) };
            hero.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            hero.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var face = new StackPanel();
            var city = Ui.Text(data.Place.Name, 18, bold: true); city.ToolTip = data.Place.Label;
            face.Children.Add(city);
            var temperature = Ui.Text(WeatherData.Degrees(data.Temperature, fahrenheit), 47);
            temperature.FontWeight = FontWeights.Light; temperature.Margin = new(0, -4, 0, -2);
            face.Children.Add(temperature);
            face.Children.Add(Ui.Text(WeatherData.Condition(data.Code), 12, Ui.Muted));
            face.Children.Add(Ui.Text($"Мин. {WeatherData.Degrees(data.Minimum, fahrenheit)}  ·  макс. {WeatherData.Degrees(data.Maximum, fahrenheit)}", 11, Ui.Muted));
            hero.Children.Add(face);
            Ui.At(hero, new Border
            {
                Child = Sky(data.Code, 57), CornerRadius = new(22), Padding = new(12, 8, 12, 8),
                Background = Ui.Brush("#15B8DDFF"), BorderThickness = new(1), BorderBrush = Ui.Brush("#25BAE2FF"), VerticalAlignment = VerticalAlignment.Center
            }, 0, 1);
            hubBody.Children.Add(hero);
            var rain = data.Hours.FirstOrDefault()?.Rain;
            var facts = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            foreach (var (label, value) in new[] { ("Ощущается", WeatherData.Degrees(data.Feels, fahrenheit)), ("Влажность", $"{data.Humidity}%"),
                ("Ветер", $"{data.Wind:0.#} км/ч"), ("Осадки · час", rain is int p ? $"{p}%" : "—") })
            {
                var box = new StackPanel();
                box.Children.Add(Ui.Text(label, 10, Ui.Muted)); box.Children.Add(Ui.Text(value, 12, bold: true));
                facts.Children.Add(new Border { Child = box, CornerRadius = new(8), Background = Ui.Brush("#13FFFFFF"), Padding = new(6), Margin = new(1) });
            }
            hubBody.Children.Add(facts);
            var hours = new System.Windows.Controls.Primitives.UniformGrid { Columns = Math.Max(1, data.Hours.Length) };
            foreach (var point in data.Hours)
            {
                var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                cell.Children.Add(Ui.Text(point.Time.Length >= 16 ? point.Time[11..16] : point.Time, 10, Ui.Muted));
                if (point.Code is int code) { var icon = Sky(code, 17); icon.Margin = new(0, 3, 0, 3); cell.Children.Add(icon); }
                var temp = Ui.Text(WeatherData.Degrees(point.Temperature, fahrenheit), 12, bold: true);
                temp.HorizontalAlignment = HorizontalAlignment.Center; cell.Children.Add(temp);
                hours.Children.Add(cell);
            }
            if (data.Hours.Length > 0) hubBody.Children.Add(new Border
            {
                Child = hours, Padding = new(4, 6, 4, 6), Background = Ui.Brush("#0DFFFFFF"), CornerRadius = new(11), Margin = new(0, 7, 0, 0)
            });
        }
        else hubBody.Children.Add(Ui.Text(settings.WeatherPlace.Label, 15, bold: true));
        var actions = Ui.Horizontal(ToolButton(Glyph.Refresh, "Обновить", () => _ = weather?.Refresh(true)),
            ToolButton(Glyph.Pin, settings.WeatherPinned ? "Открепить" : "Закрепить", () => { settings.WeatherPinned = !settings.WeatherPinned; ApplySettings(); DrawWeather(); }),
            ToolButton(Glyph.Location, "Выбрать город", OpenWeatherSettings));
        foreach (Button button in actions.Children) button.Margin = new(4, 0, 0, 0);
        var footer = new DockPanel { Margin = new(0, 8, 0, 0) };
        DockPanel.SetDock(actions, Dock.Right); footer.Children.Add(actions);
        var dataTime = weather?.Data is { } snapshot ? $"{snapshot.Fetched.ToLocalTime():dd.MM HH:mm} · Open-Meteo" : "Open-Meteo";
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(dataTime, 10, Ui.Muted));
        if (weather?.Status is { } status) texts.Children.Add(Ui.Text(status, 10, Ui.Accent));
        footer.Children.Add(texts);
        hubBody.Children.Add(footer);
        RefreshHubSize();

        static FrameworkElement Sky(int code, double size)
        {
            var glyph = IslandGlyph.Weather(code);
            return IslandGlyph.Icon(glyph, size, glyph is Glyph.Sun or Glyph.Partly or Glyph.Storm ? Ui.Brush("#F6CD8F") : Ui.Brush("#A9D9F7"));
        }
    }

    private void OpenWeatherSettings() { CloseHub(); OpenSettings(); settingsWindow?.ShowWeather(); }

    private void DrawClock(bool stopwatch)
    {
        if (hubBody is null) return;
        hubBody.Children.Clear();
        var current = clock.Active && clock.Stopwatch == stopwatch;
        hubReadout = Ui.Text("", 47);
        hubReadout.FontWeight = FontWeights.Light;
        hubReadout.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;
        hubReadout.HorizontalAlignment = HorizontalAlignment.Center;
        hubBody.Children.Add(hubReadout);
        clockProgress = null; clockTrack = null;
        if (current && !stopwatch)
        {
            clockProgress = new Border { Width = 0, CornerRadius = new(2.5), HorizontalAlignment = HorizontalAlignment.Left, Background = Ui.Brush("#F1BB86") };
            clockTrack = new Grid { Children = { clockProgress } };
            clockTrack.SizeChanged += (_, _) => RefreshHubClock();
            hubBody.Children.Add(new Border { Child = clockTrack, Height = 5, CornerRadius = new(2.5), Margin = new(3, 3, 3, 11), Background = Ui.Brush("#25FFFFFF") });
        }
        if (!current && !stopwatch)
        {
            var fields = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(0, 0, 0, 6) };
            foreach (var (index, label, value) in new[] { (0, "ч", clockHours), (1, "мин", clockMinutes), (2, "с", clockSeconds) })
                Add(fields, $"{value:00} {label}", () => { clockField = index; DrawClock(false); }, clockField == index);
            hubBody.Children.Add(fields);
            var keypad = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6 };
            for (var i = 0; i <= 9; i++)
            {
                var digit = i;
                Add(keypad, i.ToString(), () => { EnterClockDigit(digit); DrawClock(false); });
            }
            var erase = ToolButton(Glyph.Delete, "Стереть цифру", () => { SetClockField(ClockFieldValue() / 10); DrawClock(false); });
            erase.Margin = new(0, 0, 5, 5); keypad.Children.Add(erase);
            hubBody.Children.Add(keypad);
            var presets = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new(0, 4, 0, 0) };
            foreach (var minutes in new[] { 1, 3, 5, 10, 15, 30, 60 })
            {
                var preset = Ui.Button($"{minutes} мин", () => { clockHours = minutes / 60; clockMinutes = minutes % 60; clockSeconds = 0; DrawClock(false); });
                preset.FontSize = 10; preset.Padding = new(2, 4, 2, 4); preset.MinHeight = 25; preset.Margin = new(0, 0, 4, 4);
                presets.Children.Add(preset);
            }
            hubBody.Children.Add(presets);
        }
        if (clock.Active && !current) hubBody.Children.Add(Ui.Text("Сейчас работает другой режим. Старт заменит его.", 12, Ui.Muted));
        var commands = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 6, 0, 0) };
        void Control(Glyph glyph, string label, Action action, bool primary = false)
        {
            var button = ToolButton(glyph, label, action, primary, primary);
            button.Margin = new(0, 0, 5, 3); commands.Children.Add(button);
        }
        if (!current)
            Control(Glyph.Play, "Запустить", () =>
            {
                var duration = new TimeSpan(clockHours, clockMinutes, clockSeconds);
                if (!stopwatch && duration == TimeSpan.Zero) return;
                CloseHub(); island.SetExpanded(false); clock.Start(duration, stopwatch);
            }, true);
        else
        {
            Control(clock.Running ? Glyph.Pause : Glyph.Play, clock.Running ? "Пауза" : "Продолжить", () => clock.Execute(ActivityCommand.Toggle, ClockProvider.Id), true);
            Control(Glyph.Reset, "Сброс", () => clock.Execute(ActivityCommand.Reset, ClockProvider.Id));
            Control(Glyph.Stop, "Отмена", clock.Close);
            if (stopwatch && clock.Running) Control(Glyph.Flag, "Круг", clock.Lap);
        }
        hubBody.Children.Add(commands);
        if (current && stopwatch)
            foreach (var (time, index) in clock.Laps.Select((time, index) => (time, index)).Reverse().Take(8))
            {
                var row = new DockPanel { Margin = new(8, 4, 8, 0) };
                var timed = Ui.Text($"{ClockProvider.Format(time.TotalSeconds)}.{time.Milliseconds / 10:00}", 12, Ui.Ink, true);
                DockPanel.SetDock(timed, Dock.Right); row.Children.Add(timed);
                row.Children.Add(Ui.Text($"Круг {index + 1}", 12, Ui.Muted)); hubBody.Children.Add(row);
            }
        RefreshHubClock();
        RefreshHubSize();
    }

    private int ClockFieldValue() => clockField switch { 0 => clockHours, 1 => clockMinutes, _ => clockSeconds };
    private void EnterClockDigit(int digit) => SetClockField((ClockFieldValue() % 10) * 10 + digit);
    private void SetClockField(int value)
    {
        if (clockField == 0) clockHours = Math.Min(23, value);
        else if (clockField == 1) clockMinutes = Math.Min(59, value);
        else clockSeconds = Math.Min(59, value);
    }

    private void RefreshHubClock()
    {
        if (!hubShown || hubReadout is null) return;
        var stopwatch = hubPage == HubSection.Stopwatch;
        var seconds = clock.Active && clock.Stopwatch == stopwatch ? stopwatch ? clock.Elapsed.TotalSeconds :
            Math.Ceiling((clock.Duration - clock.Elapsed).TotalSeconds) : stopwatch ? 0 : clockHours * 3600 + clockMinutes * 60 + clockSeconds;
        var formatted = ClockProvider.Format(seconds);
        if (hubReadout.Text != formatted) hubReadout.Text = formatted;
        if (clockProgress is not null && clockTrack is { ActualWidth: > 0 } track && clock.Duration > TimeSpan.Zero)
        {
            var width = track.ActualWidth * Math.Clamp(clock.Elapsed / clock.Duration, 0, 1);
            if (clockProgress.GetAnimationBaseValue(FrameworkElement.WidthProperty) is double last && Math.Abs(last - width) < .1) return;
            var from = clockProgress.ActualWidth;
            clockProgress.BeginAnimation(FrameworkElement.WidthProperty, null);
            clockProgress.Width = width;
            if (settings.Animations && !economical && clock.Running)
                clockProgress.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(from, width, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.Stop });
        }
    }

    private void ReportHubEvent(ActivityView view)
    {
        if (hubNotice is null) return;
        hubNotice.Text = view.Transient && view.Primary is { } item ?
            (item.IsDemo && item.Module is Module.Mouse or Module.Pc or Module.Bluetooth ? "Демо · " : "") + item.Title + " · " + item.Subtitle : "";
        hubNotice.Cursor = view is { Transient: true, Primary.Module: Module.Mouse } ?
            System.Windows.Input.Cursors.Hand : null;
        hubNotice.Visibility = hubNotice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
