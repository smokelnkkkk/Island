using System.Runtime.InteropServices;
using System.Windows.Threading;
using Island.Core;

namespace Island.Platform;

internal sealed class VolumeProvider : ActivityProvider
{
    private static readonly Guid EnumeratorClass = new("bcde0395-e52f-467c-8e3d-c4579291692e");
    private static readonly Guid EndpointInterface = typeof(IAudioEndpointVolume).GUID;
    private static readonly PropertyKey FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private readonly Dispatcher dispatcher;
    private readonly EndpointChanges changes;
    private readonly Guid context = Guid.NewGuid();
    private IMMDeviceEnumerator? enumerator;
    private IAudioEndpointVolume? endpoint;
    private VolumeChanges? volumeEvents;
    private string? deviceId;
    private string deviceName = "Устройство вывода";
    private Activity? last;
    private bool disposed;

    public VolumeProvider(Dispatcher dispatcher) : base(Module.Volume)
    {
        this.dispatcher = dispatcher;
        changes = new(this);
        try
        {
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass, true)!)!;
            Available = enumerator.RegisterEndpointNotificationCallback(changes) >= 0;
            Bind(false);
        }
        catch (COMException) { }
        catch (UnauthorizedAccessException) { }
    }

    public string? DeviceName => endpoint is null ? null : deviceName;
    public double? Level => last?.Progress;
    public Activity? Snapshot => last;
    public bool Listening => Available && volumeEvents is not null;

    private void Bind(bool announce)
    {
        if (disposed || enumerator is null) return;
        IMMDevice? device = null;
        IPropertyStore? store = null;
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(0, 0, out device) < 0 || device is null)
            {
                Unbind();
                Remove("volume");
                return;
            }
            if (device.GetId(out var id) < 0 || id == deviceId) return;
            Unbind();
            if (device.Activate(EndpointInterface, 23, IntPtr.Zero, out var instance) < 0) return;
            if (instance is not IAudioEndpointVolume audio) { Release(instance); return; }
            deviceId = id;
            endpoint = audio;
            deviceName = "Устройство вывода";
            if (device.OpenPropertyStore(0, out store) >= 0 && store is not null && store.GetValue(FriendlyName, out var value) >= 0)
            {
                try { if (value.Type == 31 && Marshal.PtrToStringUni(value.Pointer) is { Length: > 0 } name) deviceName = name; }
                finally { PropVariantClear(ref value); }
            }
            var callback = new VolumeChanges(this);
            if (endpoint.RegisterControlChangeNotify(callback) >= 0) volumeEvents = callback;
            Read(announce);
        }
        catch (COMException) { Unbind(); Remove("volume"); }
        finally { Release(store); Release(device); }
    }

    private void Read(bool announce)
    {
        if (endpoint is null || endpoint.GetMasterVolumeLevelScalar(out var level) < 0 || endpoint.GetMute(out var muted) < 0) return;
        Accept(level, muted, announce);
    }

    private void Accept(float level, bool muted, bool announce)
    {
        if (!float.IsFinite(level)) return;
        var current = new Activity(Module, "volume", muted ? "Без звука" : "Громкость", deviceName, $"Уровень {level:P0}",
            Math.Clamp(level, 0, 1), Muted: muted, Policy: EventPolicy.Temporary, Symbol: muted ? "\uE74F" : null);
        if (last == current) return;
        last = current;
        if (announce) Publish(current);
        else Publish(current, false);
    }

    public override void Execute(ActivityCommand command, string activityId, double value = 0)
    {
        if (endpoint is null || activityId != "volume") return;
        if (command == ActivityCommand.SetLevel && double.IsFinite(value))
            endpoint.SetMasterVolumeLevelScalar((float)Math.Clamp(value, 0, 1), context);
        else if (command == ActivityCommand.Mute && endpoint.GetMute(out var muted) >= 0)
            endpoint.SetMute(!muted, context);
    }

    private void Unbind()
    {
        if (endpoint is not null && volumeEvents is not null) endpoint.UnregisterControlChangeNotify(volumeEvents);
        volumeEvents = null;
        Release(endpoint);
        endpoint = null;
        deviceId = null;
        last = null;
    }

    public override void Dispose()
    {
        disposed = true;
        if (Available) enumerator?.UnregisterEndpointNotificationCallback(changes);
        Unbind();
        Release(enumerator);
        enumerator = null;
        base.Dispose();
    }

    private static void Release(object? obj) { if (obj is not null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj); }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class EndpointChanges(VolumeProvider owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string id, uint state) => 0;
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnPropertyValueChanged(string id, PropertyKey key) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? id)
        {
            if (flow == 0 && role == 0) owner.dispatcher.BeginInvoke(() => owner.Bind(true));
            return 0;
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class VolumeChanges(VolumeProvider owner) : IAudioEndpointVolumeCallback
    {
        private readonly object gate = new();
        private VolumeNotification latest;
        private bool posted;

        public int OnNotify(IntPtr data)
        {
            if (data == IntPtr.Zero) return 0;
            lock (gate)
            {
                latest = Marshal.PtrToStructure<VolumeNotification>(data);
                if (posted) return 0;
                posted = true;
            }
            owner.dispatcher.BeginInvoke(Process);
            return 0;
        }

        private void Process()
        {
            VolumeNotification sample;
            lock (gate) { sample = latest; posted = false; }
            if (!owner.disposed && owner.volumeEvents == this)
                owner.Accept(sample.Level, sample.Muted != 0, sample.Context != owner.context);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct PropertyKey(Guid Format, uint Id);
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Pointer; }
    [StructLayout(LayoutKind.Sequential)] private struct VolumeNotification { public Guid Context; public int Muted; public float Level; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient callback);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient callback);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(in Guid id, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore? store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out Variant value);
    }

    [ComImport, Guid("7991eec9-7e89-4d85-8390-6c703cec60c0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
    }

    [ComImport, Guid("657804fa-d6ad-4496-8a60-352752af4f89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr data);
    }

    [ComImport, Guid("5cdf2c82-841e-4546-9722-0cf74078229a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, in Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, in Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, in Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, in Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, in Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
