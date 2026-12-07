using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MouseBattery;

internal static class Receiver
{
    private const string ReceiverId = "HID#VID_1D57&PID_FA60&MI_02&";
    private const uint Present = 0;
    private const int Success = 0x110000;

    public static string? Find()
    {
        var hidClass = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
        if (CM_Get_Device_Interface_List_SizeW(out var length, ref hidClass, null, Present) != 0)
            return null;
        var names = new char[length];
        if (CM_Get_Device_Interface_ListW(ref hidClass, null, names, length, Present) != 0)
            return null;
        return new string(names).Split('\0', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(path =>
            path.Contains(ReceiverId, StringComparison.OrdinalIgnoreCase) && path.Contains("&Col03#", StringComparison.OrdinalIgnoreCase));
    }

    public static async Task Read(string path, Action<int> report, CancellationToken token)
    {
        using var handle = CreateFileW(path, 0x80000000, 3, 0, 3, 0x40000000, 0);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!HidD_GetPreparsedData(handle, out var data)) throw new Win32Exception(Marshal.GetLastWin32Error());

        var caps = new ushort[32];
        try
        {
            if (HidP_GetCaps(data, caps) != Success || caps[0] != 0 || caps[1] != 0x000A || caps[2] != 5)
                throw new IOException("Unexpected Attack Shark R1 HID collection.");
        }
        finally { HidD_FreePreparsedData(data); }

        using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1, isAsync: true);
        var bytes = new byte[caps[2]];
        while (!token.IsCancellationRequested)
        {
            var count = await stream.ReadAsync(bytes.AsMemory(), token).ConfigureAwait(false);
            if (count == 0) return;
            if (BatteryRules.Decode(bytes.AsSpan(0, count)) is { } percent) report(percent);
        }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid guid, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string? deviceId, [Out] char[] names, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition,
        uint flags, nint template);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out nint data);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint data);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint data, [Out] ushort[] caps);
}
