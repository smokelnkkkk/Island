using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using Island.Core;

namespace MouseBattery;

internal enum Material { Black, ClearGlass, TintedGlass }

internal sealed class Preferences
{
    public Material Theme { get; set; }
    public string Tint { get; set; } = "#5672D8";
    public int Opacity { get; set; } = 76;
    public int RefreshMinutes { get; set; } = 5;
    public bool Autostart { get; set; }
    public Dictionary<int, bool> Thresholds { get; set; } = new() { [20] = true, [10] = true, [5] = true };

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MouseBattery", "settings.json");

    public static Preferences Load()
    {
        var settings = new Preferences();
        try { if (File.Exists(FilePath)) settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        if (!Enum.IsDefined(settings.Theme)) settings.Theme = Material.Black;
        if (!IslandSettings.IsTint(settings.Tint)) settings.Tint = "#5672D8";
        settings.Opacity = Math.Clamp(settings.Opacity, 20, 100);
        settings.RefreshMinutes = Math.Clamp(settings.RefreshMinutes, 1, 60);
        settings.Thresholds = (settings.Thresholds ?? []).Where(pair => pair.Key is >= 1 and <= 100).ToDictionary();
        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FilePath + ".tmp", FilePath, overwrite: true);
    }

    public static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        var command = $"\"{Environment.ProcessPath}\" --startup";
        if (enabled) key.SetValue("MouseBattery", command);
        else if (StringComparer.OrdinalIgnoreCase.Equals(key.GetValue("MouseBattery") as string, command))
            key.DeleteValue("MouseBattery", throwOnMissingValue: false);
    }
}
