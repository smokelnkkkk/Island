using System.Runtime.InteropServices;
using Island.Core;

namespace Island.Platform;

internal static class SystemPower
{
    public static bool OnBattery => GetSystemPowerStatus(out var state) && state.AC == 0;
    public static BatteryReading Battery()
    {
        if (!GetSystemPowerStatus(out var state) || state.Flags == 255 || (state.Flags & 128) != 0 || state.Percent > 100)
            return default;
        return new(true, state.Percent, state.AC == 1, (state.Flags & 8) != 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Status { public byte AC, Flags, Percent, Saver; public uint Lifetime, FullLifetime; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Status status);
}

internal sealed class BootTime : TimeProvider
{
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => (long)GetTickCount64();
    [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
}

internal sealed class BatteryProvider : ActivityProvider
{
    private static readonly Guid AcSource = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");
    private static readonly Guid PercentRemaining = new("a7ad8041-b45a-4cae-87a3-eecbb468a9e1");
    private readonly BatteryState state = new();
    private readonly Tray tray;
    private readonly IntPtr acHandle, percentHandle;
    private BatteryReading reading;
    private string? headline;

    public BatteryProvider(Tray tray) : base(Module.Battery)
    {
        this.tray = tray;
        reading = SystemPower.Battery();
        Available = reading.Present;
        // A desktop without a battery needs no capacity notifications. The broadcast still covers power hardware changes.
        if (Available)
        {
            acHandle = RegisterPowerSettingNotification(tray.Handle, AcSource, 0);
            percentHandle = RegisterPowerSettingNotification(tray.Handle, PercentRemaining, 0);
        }
        tray.PowerChanged += OnPower;
    }

    public void Start() => Refresh();

    private void OnPower(int message)
    {
        if (message is 0xA or 0x8013 or 7 or 0x12) Refresh();
    }

    private void Refresh()
    {
        var current = SystemPower.Battery();
        Available = current.Present;
        var next = state.Observe(current);
        if (!Available) { if (reading.Present) Remove("battery"); reading = current; headline = null; return; }
        if (current == reading && next is null) return;
        reading = current;
        headline = next ?? headline;
        if (headline is null) return;
        var status = current.Charging ? "Идёт зарядка" : current.OnAc ? "От сети" : "От батареи";
        Publish(new(Module, "battery", headline, status, $"Заряд {current.Percent}%", current.Percent / 100.0,
            Policy: EventPolicy.Temporary, Symbol: current.Charging ? "\uE83E" : null), next is not null);
    }

    public override void Dispose()
    {
        tray.PowerChanged -= OnPower;
        if (acHandle != IntPtr.Zero) UnregisterPowerSettingNotification(acHandle);
        if (percentHandle != IntPtr.Zero) UnregisterPowerSettingNotification(percentHandle);
        base.Dispose();
    }

    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr window, in Guid setting, uint flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
