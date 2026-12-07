using Island.Core;
using MouseBattery;

var failures = 0;
var success = 0;
Run("empty, pairing and priority", () =>
{
    var (manager, settings, _) = Setup();
    Equal(null, manager.View.Primary);
    manager.PublishBatch([Item(Module.Music), Item(Module.Weather), Item(Module.Timer)]);
    Equal(Module.Timer, manager.View.Primary?.Module);
    Equal(Module.Music, manager.View.Secondary?.Module);
    settings.For(Module.Weather).Priority = 99;
    manager.RefreshSettings();
    Equal(Module.Weather, manager.View.Primary?.Module);
    Equal(Module.Timer, manager.View.Secondary?.Module);
    settings.PairActivities = false;
    manager.RefreshSettings();
    Equal(null, manager.View.Secondary);
    manager.Clear();
    Equal(null, manager.View.Primary);
});
Run("compatibility and disabled module", () =>
{
    var (manager, settings, _) = Setup();
    manager.PublishBatch([Item(Module.Music), Item(Module.Timer) with { CanPair = false }]);
    Equal(null, manager.View.Secondary);
    settings.For(Module.Timer).Enabled = false;
    manager.RefreshSettings();
    manager.Publish(Item(Module.Timer));
    Equal(Module.Music, manager.View.Primary?.Module);
});
Run("temporary queue, priority, restoration and no late replay", () =>
{
    var (manager, _, clock) = Setup();
    manager.PublishBatch([Item(Module.Timer), Item(Module.Music)]);
    manager.Publish(Item(Module.Battery));
    manager.PublishBatch([Item(Module.Volume), Item(Module.Usb), Item(Module.Notifications)]);
    Equal(Module.Battery, manager.View.Primary?.Module);
    Equal(3, manager.PendingCount);
    Equal(null, manager.View.Secondary);
    foreach (var next in new[] { Module.Notifications, Module.Volume, Module.Usb, Module.Timer })
    {
        clock.Advance(4);
        manager.Advance();
        Equal(next, manager.View.Primary?.Module);
    }
    manager.Update(Item(Module.Volume));
    Equal(Module.Music, manager.View.Secondary?.Module);
    Equal(false, manager.View.Transient);
    Equal(null, manager.Remaining);
});
Run("deduplication and stable ordering for equal priorities", () =>
{
    var (manager, settings, clock) = Setup();
    settings.For(Module.Battery).Priority = settings.For(Module.Usb).Priority;
    manager.Publish(Item(Module.Volume));
    manager.PublishBatch([Item(Module.Battery), Item(Module.Usb), Item(Module.Battery) with { Title = "updated" }]);
    Equal(2, manager.PendingCount);
    clock.Advance(2);
    manager.Publish(Item(Module.Volume) with { Title = "updated while shown" });
    Equal(TimeSpan.FromSeconds(2), manager.Remaining);
    clock.Advance(2);
    manager.Advance();
    Equal("updated", manager.View.Primary?.Title);
    clock.Advance(4);
    manager.Advance();
    Equal(Module.Usb, manager.View.Primary?.Module);
});
Run("bounded queue and ongoing policy change", () =>
{
    var (manager, settings, _) = Setup();
    manager.PublishBatch(Enumerable.Range(0, 40).Select(i => Item(Module.Volume, $"e{i}")));
    Equal(31, manager.PendingCount);
    Equal("e0", manager.View.Primary?.Id);
    settings.For(Module.Volume).Policy = EventPolicy.Persistent;
    manager.RefreshSettings();
    Equal(0, manager.PendingCount);
    Equal(false, manager.View.Transient);
    manager.Remove(Module.Volume, "e0");
    Equal("e1", manager.View.Primary?.Id);
});
Run("all demos labeled, local controls and timer lifecycle", () =>
{
    foreach (var module in Modules.All.Keys)
    {
        using var demo = new DemoProvider(module);
        Equal(true, demo.Sample.IsDemo);
        Equal(false, demo.Active);
    }
    using var timer = new DemoProvider(Module.Timer);
    timer.Start();
    timer.Execute(ActivityCommand.Toggle, "demo");
    timer.Tick(10.2);
    Equal("04:50", timer.Sample.Details);
    timer.Execute(ActivityCommand.Toggle, "demo");
    timer.Tick(12);
    Equal("04:50", timer.Sample.Details);
    timer.Execute(ActivityCommand.Toggle, "demo");
    timer.Tick(300);
    Equal("00:00", timer.Sample.Details);
    Equal(false, timer.Sample.Running);
    timer.Execute(ActivityCommand.ToggleStopwatch, "demo");
    timer.Execute(ActivityCommand.Toggle, "demo");
    timer.Tick(61.1);
    Equal("01:01", timer.Sample.Details);
    timer.Execute(ActivityCommand.Reset, "demo");
    Equal("00:00", timer.Sample.Details);
    using var volume = new DemoProvider(Module.Volume);
    volume.Start();
    volume.Execute(ActivityCommand.Mute, "demo");
    Equal(true, volume.Sample.Muted);
    volume.Execute(ActivityCommand.SetLevel, "demo", .25);
    Equal(.25, volume.Sample.Progress);
    Equal(false, volume.Sample.Muted);
    using var music = new DemoProvider(Module.Music);
    music.Start();
    music.Execute(ActivityCommand.Toggle, "demo");
    music.Execute(ActivityCommand.Next, "demo");
    Equal("Violet Hours", music.Sample.Title);
    music.Tick(1);
    Equal(true, music.Sample.Progress > 0);
    music.Reset();
    Equal(false, music.NeedsTicks);
});
Run("settings persistence, normalization and corrupt input", () =>
{
    var folder = Path.Combine(AppContext.BaseDirectory, "settings-test");
    var store = new SettingsStore(folder);
    var settings = new IslandSettings { Theme = IslandTheme.TintedGlass, Tint = "#123456", Scale = 99 };
    settings.For(Module.Music).Enabled = false;
    settings.For(Module.Battery).Seconds = 12;
    settings.ActivityModules.Remove(Module.Weather);
    store.Save(settings);
    var loaded = store.Load();
    Equal(IslandTheme.TintedGlass, loaded.Theme);
    Equal("#123456", loaded.Tint);
    Equal(1.65, loaded.Scale);
    Equal(false, loaded.For(Module.Music).Enabled);
    Equal(12, loaded.For(Module.Battery).Seconds);
    Equal(true, loaded.For(Module.Weather).Enabled);
    File.WriteAllText(Path.Combine(folder, "settings.json"), "not JSON");
    Equal(IslandTheme.Black, store.Load().Theme);
});
Run("real policies and developer cleanup preserve real activities", () =>
{
    var (manager, settings, _) = Setup();
    settings.For(Module.Music).Policy = EventPolicy.Temporary;
    settings.For(Module.Usb).Policy = EventPolicy.Persistent;
    var music = Item(Module.Music, "real") with { Policy = EventPolicy.Persistent };
    manager.Publish(music);
    manager.Publish(Item(Module.Timer, "demo") with { IsDemo = true });
    manager.Publish(Item(Module.Usb, "arrival") with { Policy = EventPolicy.Temporary });
    Equal(Module.Usb, manager.View.Primary?.Module);
    manager.RemoveWhere(a => a.IsDemo);
    manager.RefreshSettings(settings);
    manager.Remove(Module.Usb, "arrival");
    Equal(music, manager.View.Primary);
    Equal(null, manager.View.Secondary);
    Equal(false, manager.View.Transient);
});
Run("clock uses elapsed time across sleep, pause and terminal event", () =>
{
    var time = new ManualTime();
    using var clock = new ClockProvider(time);
    var published = new List<Activity>();
    clock.Published += (item, _) => published.Add(item);
    clock.Start(TimeSpan.FromSeconds(60), false);
    time.Advance(10);
    clock.Execute(ActivityCommand.Toggle, ClockProvider.Id);
    time.Advance(75);
    clock.Tick();
    Equal("00:50", published.Last().Details);
    clock.Execute(ActivityCommand.Toggle, ClockProvider.Id);
    time.Advance(51);
    clock.Tick();
    clock.Tick();
    Equal(1, published.Count(a => a.CompletionSound));
    Equal(EventPolicy.Temporary, published.Last().Policy);
    Equal(false, clock.Active);
    clock.Start(TimeSpan.Zero, true);
    time.Advance(3661);
    clock.Tick();
    Equal("01:01:01", published.Last().Details);
    clock.Execute(ActivityCommand.Reset, ClockProvider.Id);
    Equal("00:00", published.Last().Details);
    Equal(null, clock.UntilCompletion);
});
Run("battery reports AC transitions and latches low charge without a phantom battery", () =>
{
    var battery = new BatteryState();
    Equal(null, battery.Observe(default));
    Equal(null, battery.Observe(new(true, 23, false, false)));
    Equal("Низкий заряд", battery.Observe(new(true, 15, false, false)));
    Equal(null, battery.Observe(new(true, 14, false, false)));
    Equal("Питание подключено", battery.Observe(new(true, 14, true, true)));
    Equal(null, battery.Observe(new(true, 16, true, true)));
    Equal("Питание отключено", battery.Observe(new(true, 16, false, false)));
    Equal("Низкий заряд", battery.Observe(new(true, 15, false, false)));
    Equal(null, battery.Observe(default));
});
Run("music pause settings and monotonic deadline", () =>
{
    var time = new ManualTime();
    var policy = new PauseRetention(time);
    var settings = new IslandSettings();
    Equal(TimeSpan.FromMinutes(3), settings.MusicPauseDelay());
    Equal(TimeSpan.FromSeconds(180), policy.Remaining(settings.MusicPauseDelay()));
    time.Advance(70);
    Equal(TimeSpan.FromSeconds(110), policy.Remaining(settings.MusicPauseDelay()));
    settings.MusicPause = MusicPauseMode.Never;
    Equal(null, policy.Remaining(settings.MusicPauseDelay()));
    time.Advance(50);
    settings.MusicPause = MusicPauseMode.Custom;
    settings.MusicPauseSeconds = 120;
    Equal(TimeSpan.Zero, policy.Remaining(settings.MusicPauseDelay()));
    policy.Reset();
    Equal(TimeSpan.FromMinutes(2), policy.Remaining(settings.MusicPauseDelay()));
});
Run("music window filtering preserves the live track, timer and temporary queue", () =>
{
    var (manager, settings, time) = Setup();
    settings.For(Module.Music).Priority = 80;
    var track = Item(Module.Music, "real");
    manager.PublishBatch([track, Item(Module.Timer)]);
    manager.SetMusicHidden(true);
    Equal(Module.Timer, manager.View.Primary?.Module);
    manager.Publish(Item(Module.Volume));
    manager.Update(track with { Title = "latest" });
    manager.SetMusicHidden(false);
    Equal(Module.Volume, manager.View.Primary?.Module);
    time.Advance(4);
    manager.Advance();
    Equal("latest", manager.View.Primary?.Title);
    Equal(Module.Timer, manager.View.Secondary?.Module);
    manager.SetMusicHidden(true);
    manager.Remove(Module.Music, "real");
    manager.SetMusicHidden(false);
    Equal(Module.Timer, manager.View.Primary?.Module);
    manager.SetMusicHidden(true);
    manager.Publish(Item(Module.Music, "demo") with { IsDemo = true });
    Equal(true, manager.View.Primary?.IsDemo);
});
Run("GSMTC command choice honors live capabilities and rejects unsupported fallback", () =>
{
    Equal(PlaybackRequest.Pause, PlaybackCommands.Choose(true, true, true, true));
    Equal(PlaybackRequest.Play, PlaybackCommands.Choose(false, true, true, true));
    Equal(PlaybackRequest.Toggle, PlaybackCommands.Choose(false, false, true, true));
    Equal(PlaybackRequest.None, PlaybackCommands.Choose(false, false, true, false));
    Equal(PlaybackRequest.Toggle, PlaybackCommands.Choose(false, true, true, true, toggleOnly: true));
    Equal(PlaybackRequest.None, PlaybackCommands.Choose(true, true, true, false, toggleOnly: true));
});
Run("paused GSMTC samples freeze, ignore late data and allow a paused seek", () =>
{
    var clock = new MusicTimeline();
    var stamp = DateTimeOffset.UnixEpoch;
    var anchor = new MusicTimelineSample(TimeSpan.Zero, TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(20), stamp);
    clock.Read(true, 1, anchor);
    Equal(25.0, clock.PositionAt(stamp.AddSeconds(5)));
    var paused = anchor with { Position = TimeSpan.FromSeconds(25), Stamp = stamp.AddSeconds(5) };
    clock.Read(false, 1, paused);
    clock.Read(false, 1, anchor);
    Equal(25.0, clock.PositionAt(stamp.AddSeconds(40)));
    var seek = paused with { Position = TimeSpan.FromSeconds(9), Stamp = stamp.AddSeconds(40) };
    clock.Read(false, 1, seek);
    Equal(9.0, clock.PositionAt(stamp.AddSeconds(50)));
    clock.Read(true, 1, seek with { Stamp = stamp.AddSeconds(50) });
    Equal(11.0, clock.PositionAt(stamp.AddSeconds(52)));
    clock.Reset();
    var next = anchor with { End = TimeSpan.FromSeconds(50), Position = TimeSpan.Zero };
    clock.Read(false, 1, next);
    Equal(0.0, clock.PositionAt(stamp.AddSeconds(100)));
});
Run("weather geocoding labels and city-local upcoming hours", () =>
{
    using var cities = System.Text.Json.JsonDocument.Parse("""
        {"results":[{"name":"Springfield","admin1":"Illinois","country":"United States","latitude":39.8,"longitude":-89.6}]}
        """);
    var city = WeatherData.Places(cities.RootElement).Single();
    Equal("Springfield, Illinois, United States", city.Label);
    using var forecast = System.Text.Json.JsonDocument.Parse("""
        {"current":{"time":"2026-12-04T15:15","temperature_2m":0,"apparent_temperature":-3,"relative_humidity_2m":81,"wind_speed_10m":8,"weather_code":2},
         "hourly":{"time":["2026-12-04T15:00","2026-12-04T16:00"],"temperature_2m":[0,-1],"precipitation_probability":[0,25],"weather_code":[2,71]},
         "daily":{"temperature_2m_min":[-4],"temperature_2m_max":[2]}}
        """);
    var data = WeatherData.Parse(city, forecast.RootElement, DateTimeOffset.UtcNow);
    Equal("32°F", WeatherData.Degrees(data.Temperature, true));
    Equal(25, data.Hours.Single().Rain);
    Equal(-4.0, data.Minimum);
});
Run("menu ordering migration and stopwatch laps share the monotonic clock", () =>
{
    var settings = new IslandSettings { HubOrder = [HubSection.Stopwatch, HubSection.Stopwatch], WeatherMinutes = 0 };
    settings.Normalize();
    Equal(HubSection.Stopwatch, settings.HubOrder[0]);
    Equal(Enum.GetValues<HubSection>().Length, settings.HubOrder.Count);
    Equal(15, settings.WeatherMinutes);
    var time = new ManualTime();
    using var clock = new ClockProvider(time);
    clock.Start(TimeSpan.Zero, true);
    time.Advance(3); clock.Lap();
    time.Advance(2); clock.Lap();
    Equal(TimeSpan.FromSeconds(3), clock.Laps[0]);
    Equal(TimeSpan.FromSeconds(5), clock.Laps[1]);
    clock.Execute(ActivityCommand.Reset, ClockProvider.Id);
    Equal(0, clock.Laps.Count);
});
Run("Attack Shark R1 wireless reports use verified 10% steps and reject other reports", () =>
{
    Equal(100, BatteryRules.Decode([0x03, 0x10, 0x40, 0x01, 0x0A]));
    Equal(60, BatteryRules.Decode([0x03, 0x10, 0x40, 0x01, 0x06]));
    Equal(0, BatteryRules.Decode([0x03, 0x10, 0x40, 0x01, 0x00]));
    Equal(null, BatteryRules.Decode([0x03, 0x55, 0x40, 0x01, 0x0A]));
    Equal(null, BatteryRules.Decode([0x03, 0x10, 0x41, 0x01, 0x0A]));
    Equal(null, BatteryRules.Decode([0x03, 0x10, 0x40, 0x01, 0x11]));
    Equal(null, BatteryRules.Decode([0x03, 0x10, 0x40, 0x01]));
});
Run("mouse thresholds start quietly, deduplicate, favor the lowest crossing and rearm", () =>
{
    int[] enabled = [20, 10, 5, 35];
    var lowOnStart = new BatteryThresholds();
    Equal(null, lowOnStart.Observe(10, enabled));
    Equal(null, lowOnStart.Observe(10, enabled));
    var alerts = new BatteryThresholds();
    Equal(null, alerts.Observe(100, enabled));
    Equal(35, alerts.Observe(30, enabled));
    Equal(10, alerts.Observe(10, enabled));
    Equal(null, alerts.Observe(10, enabled));
    Equal(5, alerts.Observe(0, enabled));
    Equal(null, alerts.Observe(30, enabled));
    Equal(20, alerts.Observe(20, enabled));
    Equal(null, alerts.Observe(10, [20]));
    alerts.Rebase();
    Equal(null, alerts.Observe(0, enabled));
    Equal(null, alerts.Observe(20, enabled));
    Equal(10, alerts.Observe(10, enabled));
});
Run("mouse readings age and alerts return to the preceding activity", () =>
{
    var now = DateTimeOffset.UtcNow;
    var charge = new MouseCharge(true, 10, now, 5);
    Equal(true, charge.IsFresh(now.AddMinutes(9)));
    Equal(false, charge.IsFresh(now.AddMinutes(10)));
    Equal(false, (charge with { ReceiverPresent = false }).IsFresh(now));
    Equal(false, (charge with { ListenerUnavailable = true }).IsFresh(now));
    Equal(false, (charge with { AwaitingSample = true }).IsFresh(now));
    var (manager, settings, clock) = Setup();
    var alert = new MouseAlert(Guid.NewGuid(), 10, 10);
    var item = Item(Module.Mouse, alert.Id.ToString());
    var history = new MouseAlertHistory();
    Equal(true, alert.Valid);
    Equal(false, (alert with { Percent = 11 }).Valid);
    Equal(true, history.First(alert.Id, now));
    Equal(false, history.First(alert.Id, now));
    manager.Publish(Item(Module.Music));
    manager.Publish(item);
    Equal(true, manager.Contains(item));
    Equal(Module.Mouse, manager.View.Primary?.Module);
    clock.Advance(settings.For(Module.Mouse).Seconds);
    manager.Advance();
    Equal(Module.Music, manager.View.Primary?.Module);
    settings.For(Module.Mouse).Enabled = false;
    manager.Publish(item);
    Equal(false, manager.Contains(item));
});
Run("mouse pipe verifies acknowledgement and reports no listener", () =>
{
    var name = "Island.Tests.Mouse." + Guid.NewGuid().ToString("N");
    using var stop = new CancellationTokenSource();
    var listener = MouseWire.Listen(name, (request, _) => Task.FromResult(new MouseReply(request is { Operation: "alert", Alert.Valid: true })), stop.Token);
    try
    {
        Equal(true, MouseWire.Call(name, new("alert", new(Guid.NewGuid(), 10, 10))).GetAwaiter().GetResult()?.Accepted);
        Equal(false, MouseWire.Call(name, new("alert", new(Guid.NewGuid(), 10, 5))).GetAwaiter().GetResult()?.Accepted);
    }
    finally
    {
        stop.Cancel();
        listener.GetAwaiter().GetResult();
    }
    using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(60));
    Equal(null, MouseWire.Call(name, new("status"), deadline.Token).GetAwaiter().GetResult());
});

Run("Bluetooth battery parts are independent and alerts rearm on a fresh recovery", () =>
{
    var alerts = new EarbudAlerts();
    var settings = new EarbudSettings();
    var time = DateTimeOffset.UtcNow;
    var device = new EarbudDevice("bt:sample", "FreeBuds", true, true, true, new());
    int Notices(EarbudCharge charge) => alerts.Observe(device with { Charge = charge }, settings).Count();
    Equal(0, Notices(new(Overall: 5)));
    Equal(0, Notices(new(Overall: 255, Observed: time)));
    Equal(0, Notices(new(Overall: 5, Charging: true, Observed: time)));
    Equal(1, Notices(new(Overall: 5, Observed: time.AddSeconds(1))));
    Equal(0, Notices(new(Overall: 5, Observed: time.AddSeconds(2))));
    Equal(0, Notices(new(Overall: 24, Observed: time)));
    Equal(0, Notices(new(Overall: 5, Observed: time.AddSeconds(3))));
    Equal(0, Notices(new(Overall: 12, Observed: time.AddSeconds(4))));
    Equal(1, Notices(new(Overall: 5, Observed: time.AddSeconds(5))));
    settings.Warn20 = false;
    Equal(0, Notices(new(Left: 19, Right: 58, Overall: 9, Observed: time.AddSeconds(6))));
    Equal(1, Notices(new(Left: 9, Right: 58, Overall: 9, Observed: time.AddSeconds(7))));
    Equal(0, Notices(new(Left: 9, Right: 58, Overall: 9, Observed: time.AddSeconds(8),
        LeftSample: new(9, false, time.AddSeconds(7)))));
    Equal(BatteryParts.Overall, new EarbudCharge(Overall: 0).Values().Single().Part);
    Equal(0, new EarbudCharge(Overall: 49).Values(BatteryParts.Left | BatteryParts.Right).Count());
});
Run("Bluetooth appearance round-trips by device with legacy settings defaults", () =>
{
    var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    try
    {
        File.WriteAllText(Path.Combine(directory, "settings.json"), """{"HubOrder":["Music"],"ActivityModules":{"Music":{"Enabled":true}}}""");
        var store = new SettingsStore(directory);
        var settings = store.Load();
        Equal(true, settings.For(Module.Bluetooth).Enabled);
        Equal(false, settings.Bluetooth.Pinned);
        Equal(true, settings.HubOrder.Contains(HubSection.Bluetooth));
        var custom = new EarbudAppearance("#112233", "#F1F2F3", EarbudCase.Capsule, EarbudFinish.Gloss);
        settings.Bluetooth.Appearances["bt:ABC"] = custom;
        settings.Bluetooth.KnownFreeBuds.Add("bt:ABC");
        settings.Bluetooth.Target = "bt:ABC";
        store.Save(settings);
        var restored = store.Load().Bluetooth;
        Equal(custom, restored.For("bt:ABC"));
        Equal(new EarbudAppearance(), restored.For("bt:DEF"));
        Equal("bt:ABC", restored.Target);
        Equal("bt:ABC", restored.KnownFreeBuds.Single());
    }
    finally { Directory.Delete(directory, true); }
});

Run("Timely decodes the source format, Bell slots, cancellation and profile groups", () =>
{
    using var file = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
      {"Schedule":{"bells":[{"start":"08:00","end":"08:40"},{"start":"08:50","end":"09:30"}],
       "days":[{"weekday":3,"lessons":[{"slot":2,"subject":"Язык","room":"103/107"},
         {"slot":1,"subject":"Отмена","cancelled":true},{"slot":0,"subject":"Ошибка"}]}]},
       "Groups":[{"Key":"Язык","Value":2}]}
      """));
    var schedule = TimelySchedule.Read(file);
    var first = schedule.First(DayOfWeek.Wednesday);
    Equal(2, first?.Slot);
    Equal("107", first?.Room);
    Equal("08:50–09:30", first?.Hours);
    Equal(0, schedule.Day(DayOfWeek.Sunday).Count);
});
Run("Timely pins the first lesson across boundaries, resume, manual overrides and weekends", () =>
{
    var monday = new DateTime(2026, 11, 30);
    var first = new TimelyLesson(1, "Тест", "", new(8, 0), new(8, 40));
    var schedule = new TimelySchedule(new() { [DayOfWeek.Monday] = [first], [DayOfWeek.Wednesday] = [first] });
    var options = new TimelySettings { Automatic = true, Intervals = new()
    {
        [DayOfWeek.Monday] = new(true, new(6, 30), new(10, 0)),
        [DayOfWeek.Wednesday] = new(true, new(23, 0), new(1, 0)),
        [DayOfWeek.Sunday] = new(true, new(6, 0), new(9, 0))
    }};
    Equal((null, monday.AddHours(6.5)), schedule.Pin(options, monday));
    Equal((DayOfWeek.Monday, monday.AddHours(10)), schedule.Pin(options, monday.AddHours(9)));
    Equal((null, monday.AddDays(2).AddHours(23)), schedule.Pin(options, monday.AddHours(10)));
    Equal(DayOfWeek.Wednesday, schedule.Pin(options, monday.AddDays(3)).Day);
    Equal(null, schedule.Pin(options, monday.AddDays(6).AddHours(7)).Day);
    options.PinnedDay = DayOfWeek.Monday;
    Equal(DayOfWeek.Monday, schedule.Pin(options, monday.AddDays(6)).Day);
    options.PinnedDay = null;
    options.SuppressUntil = monday.AddHours(10);
    Equal(null, schedule.Pin(options, monday.AddHours(7)).Day);
});
Run("Timely pin settings persist with independent day intervals and menu visibility", () =>
{
    var folder = Path.Combine(AppContext.BaseDirectory, "timely-settings-test");
    var store = new SettingsStore(folder);
    var settings = new IslandSettings();
    settings.Timely.Path = "path.json";
    settings.Timely.Automatic = true;
    settings.Timely.PinnedDay = DayOfWeek.Friday;
    settings.Timely.Icon = false;
    settings.Timely.Intervals[DayOfWeek.Monday] = new(true, new(6, 30), new(7, 45));
    settings.HubDisabled.Add(HubSection.Timely);
    store.Save(settings);
    var restored = store.Load();
    Equal("path.json", restored.Timely.Path);
    Equal(true, restored.Timely.Automatic);
    Equal(DayOfWeek.Friday, restored.Timely.PinnedDay);
    Equal(false, restored.Timely.Icon);
    Equal(settings.Timely.Intervals[DayOfWeek.Monday], restored.Timely.Intervals[DayOfWeek.Monday]);
    Equal(true, restored.HubDisabled.Contains(HubSection.Timely));
});

Run("time picker accepts 24-hour input and rejects invalid hours and minutes", () =>
{
    foreach (var text in new[] { " 7:5 ", "07:05", "705", "0705" })
    {
        Equal(true, TimePickerValue.TryParse(text, out var time));
        Equal(new TimeOnly(7, 5), time);
    }
    Equal(true, TimePickerValue.TryParse("23:59", out _));
    Equal(true, TimePickerValue.TryParse("00:00", out _));
    foreach (var text in new[] { "", "24:00", "12:60", "1:005", "12:3:4", "-1:12", "12:xx" })
        Equal(false, TimePickerValue.TryParse(text, out _));
});

Run("PC warning dwell, hysteresis, cooldown and missing samples", () =>
{
    var time = new ManualTime();
    var gate = new PcWarningGate();
    var options = new PcSettings().CpuWarning;
    bool Observe(double? load) => gate.Observe(load, time.GetTimestamp(), time, options);
    Equal(false, Observe(98));
    options.Enabled = true;
    Equal(false, Observe(96));
    time.Advance(29);
    Equal(false, Observe(96));
    time.Advance(1);
    Equal(true, Observe(96));
    Equal(false, Observe(92));
    time.Advance(121);
    Equal(false, Observe(97));
    Equal(false, Observe(90));
    Equal(false, Observe(96));
    time.Advance(29);
    gate.Interrupt();
    Equal(false, Observe(96));
    time.Advance(29);
    Equal(false, Observe(null));
    Equal(false, Observe(96));
    time.Advance(30);
    Equal(true, Observe(96));
    Equal(false, Observe(89));
    Equal(false, Observe(96));
    time.Advance(30);
    Equal(false, Observe(96));
    time.Advance(90);
    Equal(true, Observe(96));
});

Run("PC warning priority and duration restore the paired pinned activity", () =>
{
    var (manager, _, time) = Setup();
    var pc = Item(Module.Pc) with { Policy = EventPolicy.Persistent };
    manager.Publish(pc);
    manager.Publish(Item(Module.Music));
    Equal(pc, manager.View.Secondary);
    manager.Publish(Item(Module.Usb));
    manager.PublishBatch([
        Item(Module.Pc, "cpu") with { Policy = EventPolicy.Temporary, PriorityOverride = 30, SecondsOverride = 9 },
        Item(Module.Pc, "ram") with { Policy = EventPolicy.Temporary, PriorityOverride = 95, SecondsOverride = 2 }]);
    time.Advance(4);
    manager.Advance();
    Equal("ram", manager.View.Primary?.Id);
    Equal(TimeSpan.FromSeconds(2), manager.Remaining);
    time.Advance(2);
    manager.Advance();
    Equal("cpu", manager.View.Primary?.Id);
    time.Advance(9);
    manager.Advance();
    Equal(Module.Music, manager.View.Primary?.Module);
    Equal(pc, manager.View.Secondary);
});

Run("PC history keeps 601 real samples and preserves continuity markers", () =>
{
    var time = new ManualTime();
    var history = new PcHistory();
    var hardware = new PcHardware(null, 0, 0, null);
    for (var i = 0; i < 720; i++)
    {
        history.Add(new(DateTimeOffset.UnixEpoch.AddSeconds(i), time.GetTimestamp(), i == 710, 35, 40, null, hardware,
            null, null, null, null, null, null, null));
        time.Advance(1);
    }
    Equal(601, history.Count);
    Equal(300, history.Since(time.GetTimestamp(), time, 300).Count());
    Equal(1, history.Since(time.GetTimestamp(), time, 30).Count(x => x.BreakBefore));
    Equal(null, history.Latest?.Gpu);
});

Run("PC settings preserve ordering, GPU selection and independent warning policies", () =>
{
    var storage = new SettingsStore(Path.Combine(AppContext.BaseDirectory, "pc-settings-test"));
    var settings = new IslandSettings();
    settings.Pc.Order = [PcResource.Gpu, PcResource.Cpu, PcResource.Gpu];
    settings.Pc.Disabled = [PcResource.Ram];
    settings.Pc.GpuId = "10DE:0000:00000000:00:0";
    settings.Pc.IntervalMs = 400;
    settings.Pc.HistorySeconds = 300;
    settings.Pc.GpuWarning.Enabled = true;
    settings.Pc.GpuWarning.SustainedSeconds = 67;
    settings.Pc.Pinned = true;
    storage.Save(settings);
    var loaded = storage.Load();
    Equal("Gpu,Cpu,Ram", string.Join(",", loaded.Pc.Order));
    Equal(PcResource.Ram, loaded.Pc.Disabled.Single());
    Equal(settings.Pc.GpuId, loaded.Pc.GpuId);
    Equal(1000, loaded.Pc.IntervalMs);
    Equal(300, loaded.Pc.HistorySeconds);
    Equal(true, loaded.Pc.Pinned);
    Equal(true, loaded.Pc.GpuWarning.Enabled);
    Equal(67, loaded.Pc.GpuWarning.SustainedSeconds);
    Equal(90, loaded.Pc.RamWarning.Threshold);
    Equal(false, loaded.Pc.RamWarning.Enabled);
    Equal(1, loaded.HubOrder.Count(section => section == HubSection.Pc));
});

Run("idle clock uses wall-clock boundaries and 12/24-hour formats", () =>
{
    var time = new DateTime(2026, 7, 28, 23, 59, 59, 750);
    Equal("23:59", IdleClock.Time(time, IdleClockFormat.Hours24, false));
    Equal("11:59:59 PM", IdleClock.Time(time, IdleClockFormat.Hours12, true));
    Equal("12:00 AM", IdleClock.Time(time.Date, IdleClockFormat.Hours12, false));
    Equal(TimeSpan.FromMilliseconds(250), IdleClock.UntilNextTick(time, false));
    Equal(TimeSpan.FromMilliseconds(250), IdleClock.UntilNextTick(time, true));
    Equal(TimeSpan.FromMinutes(1), IdleClock.UntilNextTick(time.Date, false));
    Equal(IdleCapsuleContent.Empty, new IslandSettings().IdleContent);
    var settings = new IslandSettings
    {
        IdleContent = IdleCapsuleContent.ClockAndDate, IdleClockFormat = IdleClockFormat.Hours12, IdleClockSeconds = true
    };
    var store = new SettingsStore(Path.Combine(AppContext.BaseDirectory, "idle-clock-settings"));
    store.Save(settings);
    var restored = store.Load();
    Equal(settings.IdleContent, restored.IdleContent);
    Equal(settings.IdleClockFormat, restored.IdleClockFormat);
    Equal(settings.IdleClockSeconds, restored.IdleClockSeconds);
});

Run("music appearance defaults to standard and persists independent color settings", () =>
{
    var settings = new IslandSettings();
    Equal(MusicColorMode.Standard, settings.MusicColors.Mode);
    settings.MusicColors = new(MusicColorMode.Custom, "#42BCD9", false, true, false, .31);
    var store = new SettingsStore(Path.Combine(AppContext.BaseDirectory, "music-color-settings"));
    store.Save(settings);
    Equal(settings.MusicColors, store.Load().MusicColors);
    settings.MusicColors = new((MusicColorMode)99, "broken", Intensity: 4);
    settings.Normalize();
    Equal(new MusicAppearance(Intensity: 1), settings.MusicColors);
});

Run("music timeline recognizes natural rollover, repeat and duration change", () =>
{
    var start = DateTimeOffset.UnixEpoch.AddHours(1);
    var music = new MusicTimeline();
    var sample = new MusicTimelineSample(TimeSpan.Zero, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(16), start);
    music.Read(true, 1, sample);
    Equal(false, music.CrossedTrackBoundary(sample));
    Equal(false, music.CrossedTrackBoundary(sample with { Position = TimeSpan.Zero, Stamp = start.AddSeconds(-1) }));
    Equal(true, music.CrossedTrackBoundary(sample with { Position = TimeSpan.Zero, Stamp = start.AddSeconds(4) }));
    Equal(true, music.CrossedTrackBoundary(sample with { Position = TimeSpan.Zero, End = TimeSpan.FromSeconds(36), Stamp = start.AddSeconds(4) }));
    music.Read(false, 1, sample);
    Equal(false, music.CrossedTrackBoundary(sample with { Position = TimeSpan.Zero, Stamp = start.AddSeconds(4) }));
});

Run("hub rows center one to four icons and reorder visible slots by stable ids", () =>
{
    for (var count = 1; count <= 4; count++)
    {
        const int columns = 4;
        const double width = 83;
        var lastRow = 8 + count;
        Equal(2 * width, (HubGridLayout.Left(8, lastRow, columns, width) +
            HubGridLayout.Left(lastRow - 1, lastRow, columns, width) + width) / 2);
        Equal(8, HubGridLayout.Closest(0, 170, lastRow, columns, width, 75));
        Equal(lastRow - 1, HubGridLayout.Closest(400, 170, lastRow, columns, width, 75));
    }
    List<HubSection> order = [HubSection.Music, HubSection.Mouse, HubSection.Pc, HubSection.Settings];
    HubGridLayout.MergeOrder(order, [HubSection.Settings, HubSection.Music, HubSection.Pc]);
    Equal(true, order.SequenceEqual(new[] { HubSection.Settings, HubSection.Mouse, HubSection.Music, HubSection.Pc }));
    var settings = new IslandSettings { HubOrder = order, HubDisabled = [HubSection.Mouse, HubSection.Settings] };
    settings.Normalize();
    Equal(true, settings.HubOrder.Take(4).SequenceEqual(order));
    Equal(true, settings.HubDisabled.SequenceEqual(new[] { HubSection.Mouse }));
});

Console.WriteLine($"{success} passed, {failures} failed.");
return failures == 0 ? 0 : 1;

void Run(string name, Action test)
{
    try { test(); success++; Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failures++; Console.Error.WriteLine($"FAIL {name}: {ex.Message}"); }
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}.");
}

static Activity Item(Module module, string id = "test") => new(module, id, module.ToString(), "", "");

static (ActivityManager, IslandSettings, ManualTime) Setup()
{
    var settings = new IslandSettings();
    var clock = new ManualTime();
    return (new ActivityManager(settings, clock), settings, clock);
}

sealed class ManualTime : TimeProvider
{
    private long timestamp;
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => timestamp;
    public void Advance(int seconds) => timestamp += 1000L * seconds;
}
