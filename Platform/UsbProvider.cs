using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Island.Core;

namespace Island.Platform;

internal sealed class UsbProvider : ActivityProvider
{
    private static readonly Guid UsbInterface = new("a5dcbf10-6530-11d2-901f-00c04fb951ed");
    private static readonly PropertyKey InstanceId = new(new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), 256);
    private static readonly Guid DeviceProperties = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly PropertyKey BusDescription = new(new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 4);
    private readonly Dictionary<string, Device> connected = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> changedDuringScan = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> disconnected = new(StringComparer.OrdinalIgnoreCase);
    private readonly Tray tray;
    private readonly Dispatcher dispatcher;
    private readonly IntPtr registration;
    private bool disposed, scanning = true;

    public UsbProvider(Tray tray, Dispatcher dispatcher) : base(Module.Usb)
    {
        this.tray = tray;
        this.dispatcher = dispatcher;
        var filter = new InterfaceFilter { Size = Marshal.SizeOf<InterfaceFilter>(), Type = 5, Class = UsbInterface };
        registration = RegisterDeviceNotification(tray.Handle, ref filter, 0);
        Available = registration != IntPtr.Zero;
        if (!Available) return;
        tray.DeviceChanged += DeviceChanged;
        _ = Initialize();
    }

    private async Task Initialize()
    {
        var initial = await Task.Run(Enumerate);
        if (disposed) return;
        foreach (var (path, device) in initial)
            if (!changedDuringScan.Contains(path)) connected.TryAdd(path, device);
        changedDuringScan.Clear();
        scanning = false;
    }

    private void DeviceChanged(int message, IntPtr data)
    {
        if (message is not (0x8000 or 0x8004) || data == IntPtr.Zero || Marshal.ReadInt32(data, 4) != 5 ||
            Marshal.ReadInt32(data) <= 28 || Marshal.PtrToStructure<Guid>(data + 12) != UsbInterface) return;
        var path = Marshal.PtrToStringUni(data + 28);
        if (string.IsNullOrEmpty(path) || path.Contains("&mi_", StringComparison.OrdinalIgnoreCase)) return;
        var arrival = message == 0x8000;
        if (scanning) changedDuringScan.Add(path);
        if (arrival)
        {
            if (connected.ContainsKey(path)) return;
            if (connected.Count >= 256) connected.Remove(connected.Keys.First());
            disconnected.Remove(path);
            connected[path] = Device.Unknown;
            _ = Arrive(path);
        }
        else
        {
            connected.Remove(path, out var previous);
            if (disconnected.Count >= 128) disconnected.Clear();
            if (disconnected.Add(path)) Show(path, previous ?? Device.Unknown, false);
        }
    }

    private async Task Arrive(string path)
    {
        // The placeholder identifies this arrival even if the device disconnects and reconnects before lookup completes.
        var marker = Device.Unknown with { };
        connected[path] = marker;
        var device = await Task.Run(() => Describe(path));
        if (disposed || !connected.TryGetValue(path, out var entry) || !ReferenceEquals(entry, marker)) return;
        connected[path] = device;
        Show(path, device, true);
    }

    private void Show(string path, Device device, bool arrival)
    {
        if (!dispatcher.CheckAccess() || disposed) return;
        var action = arrival ? "Устройство подключено" : "Устройство отключено";
        Publish(new(Module, $"usb:{(arrival ? "in" : "out")}:{path.ToUpperInvariant()}", device.Name, action,
            device.Kind, Policy: EventPolicy.Temporary, Symbol: device.Symbol));
    }

    private static List<(string, Device)> Enumerate()
    {
        var result = new List<(string, Device)>();
        if (CM_Get_Device_Interface_List_Size(out var count, UsbInterface, null, 0) != 0 || count is 0 or > 131072) return result;
        var buffer = new char[count];
        if (CM_Get_Device_Interface_List(UsbInterface, null, buffer, count, 0) != 0) return result;
        foreach (var path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).Take(256))
            if (!path.Contains("&mi_", StringComparison.OrdinalIgnoreCase)) result.Add((path, Describe(path)));
        return result;
    }

    private static Device Describe(string path)
    {
        var buffer = new byte[2048];
        var length = (uint)buffer.Length;
        if (CM_Get_Device_Interface_Property(path, InstanceId, out _, buffer, ref length, 0) != 0) return Device.Unknown;
        var instance = ReadString(buffer, length);
        if (CM_Locate_DevNode(out var node, instance, 0) != 0) return Device.Unknown;
        string? Read(PropertyKey key)
        {
            length = (uint)buffer.Length;
            return CM_Get_DevNode_Property(node, key, out var type, buffer, ref length, 0) == 0 && type == 18
                ? ReadString(buffer, length) : null;
        }
        var name = Read(BusDescription) ?? Read(new(DeviceProperties, 14)) ?? Read(new(DeviceProperties, 2));
        var service = Read(new(DeviceProperties, 6))?.ToUpperInvariant();
        var (kind, symbol) = service switch
        {
            "USBSTOR" or "UASPSTOR" => ("Накопитель", "\uEDA2"),
            "HIDUSB" => ("Устройство ввода", "\uE765"),
            "USBAUDIO" or "USBAUDIO2" => ("Аудиоустройство", "\uE767"),
            "USBVIDEO" => ("Камера", "\uE722"),
            "USBHUB" or "USBHUB3" => ("USB-концентратор", "\uE88E"),
            "USBPRINT" => ("Принтер", "\uE749"),
            _ => ("USB-устройство", "\uE88E")
        };
        return new(string.IsNullOrWhiteSpace(name) ? kind : name, kind, symbol);
    }

    private static string ReadString(byte[] buffer, uint size) => Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');

    public override void Dispose()
    {
        disposed = true;
        tray.DeviceChanged -= DeviceChanged;
        if (registration != IntPtr.Zero) UnregisterDeviceNotification(registration);
        base.Dispose();
    }

    private sealed record Device(string Name, string Kind, string Symbol)
    {
        public static readonly Device Unknown = new("USB-устройство", "USB", "\uE88E");
    }

    [StructLayout(LayoutKind.Sequential)] private struct InterfaceFilter { public int Size, Type, Reserved; public Guid Class; public short Name; }
    [StructLayout(LayoutKind.Sequential)] private readonly record struct PropertyKey(Guid Format, uint Id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RegisterDeviceNotification(IntPtr window, ref InterfaceFilter filter, uint flags);
    [DllImport("user32.dll")] private static extern bool UnregisterDeviceNotification(IntPtr handle);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_List_Size(out uint size, in Guid type, string? id, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_List(in Guid type, string? id, [Out] char[] buffer, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_Property(string path, in PropertyKey key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_Property(uint node, in PropertyKey key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);
}
