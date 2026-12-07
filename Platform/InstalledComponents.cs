using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Island.Platform;

internal sealed record InstalledComponents(bool Timely, string? MouseBattery)
{
    public static InstalledComponents Detect(string applicationDirectory)
    {
        var components = Path.Combine(applicationDirectory, "components");
        var timely = Path.Combine(components, "Timely");
        var mouse = Path.Combine(components, "MouseBattery", "MouseBattery.exe");
        return new(IsCompatible(Path.Combine(timely, "Timely.exe"), "Timely") &&
            IsCompatible(Path.Combine(timely, "TimelyWidget.exe"), "Timely"),
            IsCompatible(mouse, "MouseBattery") ? mouse : null);
    }

    private static bool IsCompatible(string path, string product)
    {
        if (!File.Exists(path)) return false;
        try
        {
            var version = FileVersionInfo.GetVersionInfo(path);
            return version.ProductName == product && version.FileMajorPart == 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return false;
        }
    }
}
