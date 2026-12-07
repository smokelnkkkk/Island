using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Island.Core;

public enum IslandTheme { Black, ClearGlass, TintedGlass }
public enum ExpansionMode { Hover, Click, Both }
public enum EnergyMode { Automatic, Normal, Economical }
public enum MusicPauseMode { Immediately, Seconds30, Minute1, Minutes3, Minutes5, Minutes10, Never, Custom }
public enum MusicWindowMode { Off, Foreground, Visible }
public enum MusicColorMode { Standard, Artwork, Custom }
public sealed record MusicAppearance(MusicColorMode Mode = MusicColorMode.Standard, string Color = "#F89BB1",
    bool Equalizer = true, bool Progress = true, bool Glow = true, double Intensity = .55);
public enum HubAction { None, Preview, Menu }
public enum IslandDisplayMode { Capsule, Hover, Activities }
public enum IdleCapsuleContent { Empty, Clock, ClockAndDate }
public enum IdleClockFormat { Hours24, Hours12 }
public enum HubSection { Weather, Timer, Stopwatch, Music, Volume, Battery, Settings, Mouse, Timely, Pc, Bluetooth }

public sealed class ModuleSettings
{
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; }
    public int Seconds { get; set; } = 4;
    public EventPolicy Policy { get; set; }
}

public sealed class IslandSettings
{
    public PcSettings Pc { get; set; } = new();
    public TimelySettings Timely { get; set; } = new();
    public EarbudSettings Bluetooth { get; set; } = new();
    public bool ActivationZone { get; set; } = true;
    public IslandDisplayMode DisplayMode { get; set; } = IslandDisplayMode.Capsule;
    public IdleCapsuleContent IdleContent { get; set; }
    public IdleClockFormat IdleClockFormat { get; set; }
    public bool IdleClockSeconds { get; set; }
    public HubAction HubHover { get; set; } = HubAction.Preview;
    public HubAction HubClick { get; set; } = HubAction.Menu;
    public int HubOpenMs { get; set; } = 450;
    public int HubCloseMs { get; set; } = 850;
    public string HubHotkey { get; set; } = "Ctrl+Alt+I";
    public List<HubSection> HubOrder { get; set; } = Enum.GetValues<HubSection>().ToList();
    public List<HubSection> HubDisabled { get; set; } = [];
    public WeatherPlace? WeatherPlace { get; set; }
    public bool WeatherFahrenheit { get; set; }
    public bool WeatherPinned { get; set; }
    public int WeatherMinutes { get; set; } = 30;
    public IslandTheme Theme { get; set; } = IslandTheme.Black;
    public string Tint { get; set; } = "#5672D8";
    public double Opacity { get; set; } = .66;
    public double Blur { get; set; } = .65;
    public double Scale { get; set; } = 1;
    public double TopOffset { get; set; } = 12;
    public string Monitor { get; set; } = "";
    public ExpansionMode Expansion { get; set; } = ExpansionMode.Both;
    public bool Animations { get; set; } = true;
    public bool HideFullscreen { get; set; } = true;
    public EnergyMode Energy { get; set; } = EnergyMode.Automatic;
    public MusicPauseMode MusicPause { get; set; } = MusicPauseMode.Minutes3;
    public int MusicPauseSeconds { get; set; } = 180;
    public MusicWindowMode MusicWindow { get; set; } = MusicWindowMode.Visible;
    public MusicAppearance MusicColors { get; set; } = new();

    public TimeSpan? MusicPauseDelay() => MusicPause == MusicPauseMode.Never ? null : TimeSpan.FromSeconds(MusicPause switch
    {
        MusicPauseMode.Immediately => 0, MusicPauseMode.Seconds30 => 30, MusicPauseMode.Minute1 => 60,
        MusicPauseMode.Minutes5 => 300, MusicPauseMode.Minutes10 => 600,
        MusicPauseMode.Custom => MusicPauseSeconds, _ => 180
    });
    public bool PairActivities { get; set; } = true;
    public bool Autostart { get; set; }
    public bool Sounds { get; set; }
    public bool TimerSound { get; set; } = true;
    public bool MouseSound { get; set; }
    public double SoundVolume { get; set; } = .45;
    public Dictionary<Module, ModuleSettings> ActivityModules { get; set; } = Modules.All.ToDictionary(
        x => x.Key, x => new ModuleSettings { Priority = x.Value.Priority, Policy = x.Value.Policy });

    public ModuleSettings For(Module module) => ActivityModules[module];

    public void Normalize()
    {
        Pc ??= new();
        Pc.Normalize();
        Timely ??= new();
        Timely.Normalize();
        Bluetooth ??= new();
        Bluetooth.Normalize();
        DisplayMode = Enum.IsDefined(DisplayMode) ? DisplayMode : IslandDisplayMode.Capsule;
        if (!Enum.IsDefined(IdleContent)) IdleContent = IdleCapsuleContent.Empty;
        if (!Enum.IsDefined(IdleClockFormat)) IdleClockFormat = IdleClockFormat.Hours24;
        HubOrder = (HubOrder ?? []).Where(x => Enum.IsDefined(x)).Concat(Enum.GetValues<HubSection>()).Distinct().ToList();
        HubDisabled = (HubDisabled ?? []).Where(x => Enum.IsDefined(x) && x != HubSection.Settings).Distinct().ToList();
        HubHover = Enum.IsDefined(HubHover) ? HubHover : HubAction.Preview;
        HubClick = Enum.IsDefined(HubClick) ? HubClick : HubAction.Menu;
        HubHotkey ??= "Ctrl+Alt+I";
        HubOpenMs = Math.Clamp(HubOpenMs, 0, 2500);
        HubCloseMs = Math.Clamp(HubCloseMs, 150, 10000);
        WeatherMinutes = Math.Clamp(WeatherMinutes, 15, 180);
        Theme = Enum.IsDefined(Theme) ? Theme : IslandTheme.Black;
        Expansion = Enum.IsDefined(Expansion) ? Expansion : ExpansionMode.Both;
        Energy = Enum.IsDefined(Energy) ? Energy : EnergyMode.Automatic;
        MusicPause = Enum.IsDefined(MusicPause) ? MusicPause : MusicPauseMode.Minutes3;
        MusicPauseSeconds = Math.Clamp(MusicPauseSeconds, 1, 86400);
        MusicWindow = Enum.IsDefined(MusicWindow) ? MusicWindow : MusicWindowMode.Visible;
        MusicColors ??= new();
        MusicColors = MusicColors with
        {
            Mode = Enum.IsDefined(MusicColors.Mode) ? MusicColors.Mode : MusicColorMode.Standard,
            Color = IsTint(MusicColors.Color) ? MusicColors.Color : "#F89BB1",
            Intensity = double.IsFinite(MusicColors.Intensity) ? Math.Clamp(MusicColors.Intensity, 0, 1) : .55
        };
        if (!IsTint(Tint)) Tint = "#5672D8";
        Monitor ??= "";
        Opacity = Range(Opacity, .12, 1, .66);
        Blur = Range(Blur, 0, 1, .65);
        Scale = Range(Scale, .75, 1.65, 1);
        TopOffset = Range(TopOffset, 0, 96, 12);
        SoundVolume = Range(SoundVolume, 0, 1, .45);
        ActivityModules ??= [];
        foreach (var (module, info) in Modules.All)
        {
            if (!ActivityModules.TryGetValue(module, out var entry) || entry is null)
                ActivityModules[module] = entry = new ModuleSettings { Priority = info.Priority, Policy = info.Policy };
            entry.Priority = Math.Clamp(entry.Priority, 0, 100);
            entry.Seconds = Math.Clamp(entry.Seconds, 1, 30);
            if (!Enum.IsDefined(entry.Policy)) entry.Policy = info.Policy;
        }
    }

    public static bool IsTint(string? text) => text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit);
    private static double Range(double value, double minimum, double maximum, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

public sealed class SettingsStore(string folder)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public IslandSettings Load()
    {
        var path = Path.Combine(folder, "settings.json");
        IslandSettings settings;
        try { settings = File.Exists(path) ? JsonSerializer.Deserialize<IslandSettings>(File.ReadAllText(path), Options) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { settings = new(); }
        settings.Normalize();
        return settings;
    }

    public void Save(IslandSettings settings)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(settings, Options));
        File.Move(path + ".tmp", path, true);
    }
}
