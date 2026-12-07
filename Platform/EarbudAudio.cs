using System.Runtime.InteropServices;

namespace Island.Platform;

// The endpoint is queried in the Core Audio catalog without activating an audio client.
internal sealed class EarbudAudio : IDisposable
{
    private readonly Enumerator? enumerator;
    private readonly Notifications notifications;
    private readonly bool registered;

    public EarbudAudio(Action changed)
    {
        notifications = new(changed);
        try
        {
            enumerator = (Enumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("bcde0395-e52f-467c-8e3d-c4579291692e"), true)!)!;
            registered = enumerator.RegisterEndpointNotificationCallback(notifications) >= 0;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { }
    }

    public bool? IsActive(string interfaceId)
    {
        const string prefix = "MMDEVAPI#";
        var start = interfaceId.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || enumerator is null) return null;
        start += prefix.Length;
        var end = interfaceId.IndexOf('#', start);
        if (end < 0) end = interfaceId.Length;
        Endpoint? device = null;
        try
        {
            if (enumerator.GetDevice(interfaceId[start..end], out device) < 0 || device is null) return null;
            return device.GetState(out var state) >= 0 ? (state & 1) != 0 : null;
        }
        catch (COMException) { return null; }
        finally { if (device is not null) Marshal.ReleaseComObject(device); }
    }

    public void Dispose()
    {
        if (registered) enumerator?.UnregisterEndpointNotificationCallback(notifications);
        if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
    }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Enumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out Endpoint? device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out Endpoint? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(EndpointNotification handler);
        [PreserveSig] int UnregisterEndpointNotificationCallback(EndpointNotification handler);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Endpoint
    {
        [PreserveSig] int Activate(in Guid iid, uint context, IntPtr parameters, out IntPtr instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IntPtr store);
        [PreserveSig] int GetId(out IntPtr id);
        [PreserveSig] int GetState(out uint state);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PropertyKey(Guid Format, uint Id);

    [ComImport, Guid("7991eec9-7e89-4d85-8390-6c703cec60c0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface EndpointNotification
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Notifications(Action changed) : EndpointNotification
    {
        public int OnDeviceStateChanged(string id, uint state) { changed(); return 0; }
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? id) => 0;
        public int OnPropertyValueChanged(string id, PropertyKey key) => 0;
    }
}
