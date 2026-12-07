using System.Globalization;
using System.Runtime.InteropServices;

namespace Island.Platform;

internal sealed unsafe class PcPerformanceCounters : IDisposable
{
    private const uint MoreData = 0x800007D2;
    private const uint Double = 0x200;
    private const uint NoCap = 0x8000;
    private IntPtr query;
    private IntPtr buffer;
    private uint capacity;
    private readonly Dictionary<(ulong Luid, int Physical, int Engine), double> loads = [];

    public PcPerformanceCounters() => PdhOpenQueryW(null, IntPtr.Zero, out query);

    public IntPtr Add(string path) => query != IntPtr.Zero &&
        PdhAddEnglishCounterW(query, path, IntPtr.Zero, out var counter) == 0 ? counter : IntPtr.Zero;

    public bool Collect() => query != IntPtr.Zero && PdhCollectQueryData(query) == 0;

    public static double? Read(IntPtr counter) => counter != IntPtr.Zero &&
        PdhGetFormattedCounterValue(counter, Double, IntPtr.Zero, out var value) == 0 && value.Valid ? value.Number : null;

    public double? ReadGpuLoad(IntPtr counter, ulong? adapter, int? processId = null)
    {
        var entries = ReadArray(counter);
        loads.Clear();
        foreach (ref readonly var entry in entries)
        {
            if (!entry.Value.Valid || entry.Value.Number < 0) continue;
            var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(entry.Name);
            if (!TryGpuInstance(name, out var luid, out var physical, out var engine, out var pid) ||
                engine < 0 || (adapter.HasValue && luid != adapter) || (processId.HasValue && pid != processId)) continue;
            var key = (luid, physical, engine);
            loads[key] = loads.GetValueOrDefault(key) + entry.Value.Number;
        }
        return loads.Count == 0 ? null : Math.Clamp(loads.Values.Max(), 0, 100);
    }

    public ulong? ReadDedicatedMemory(IntPtr counter, ulong adapter)
    {
        ulong? bytes = null;
        var nodes = new HashSet<int>();
        foreach (ref readonly var entry in ReadArray(counter))
        {
            if (!entry.Value.Valid || entry.Value.Number < 0) continue;
            var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(entry.Name);
            if (!TryGpuInstance(name, out var luid, out var physical, out _, out _) || luid != adapter ||
                !nodes.Add(physical)) continue;
            bytes = (bytes ?? 0) + (ulong)entry.Value.Number;
        }
        return bytes;
    }

    private ReadOnlySpan<CounterItem> ReadArray(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return [];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var size = capacity;
            var status = PdhGetFormattedCounterArrayW(counter, Double | NoCap, ref size, out var count, buffer);
            if (status == 0) return new((void*)buffer, (int)count);
            if (status != MoreData || size <= capacity || size > 16 * 1024 * 1024) break;
            buffer = Marshal.ReAllocHGlobal(buffer, (IntPtr)size);
            capacity = size;
        }
        return [];
    }

    internal static bool TryGpuInstance(ReadOnlySpan<char> name, out ulong luid, out int physical, out int engine, out int pid)
    {
        luid = 0; physical = engine = pid = -1;
        var luidStart = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        if (luidStart < 0) return false;
        if (name.StartsWith("pid_", StringComparison.OrdinalIgnoreCase) && !Number(name[4..luidStart], out pid))
            return false;
        name = name[(luidStart + 5)..];
        if (!Hex(ref name, out var high) || !Hex(ref name, out var low) ||
            !name.StartsWith("phys_", StringComparison.OrdinalIgnoreCase) || !Number(name[5..], out physical)) return false;
        luid = ((ulong)high << 32) | low;
        var engineStart = name.IndexOf("_eng_", StringComparison.OrdinalIgnoreCase);
        return engineStart < 0 || Number(name[(engineStart + 5)..], out engine);

        static bool Number(ReadOnlySpan<char> value, out int number)
        {
            var end = value.IndexOfAny('_', '#');
            return int.TryParse(end < 0 ? value : value[..end], NumberStyles.None, CultureInfo.InvariantCulture, out number);
        }

        static bool Hex(ref ReadOnlySpan<char> value, out uint number)
        {
            number = 0;
            if (!value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return false;
            var end = value.IndexOf('_');
            if (end < 3 || !uint.TryParse(value[2..end], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out number)) return false;
            value = value[(end + 1)..];
            return true;
        }
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero) PdhCloseQuery(query);
        Marshal.FreeHGlobal(buffer);
        query = buffer = IntPtr.Zero;
        capacity = 0;
    }

    [StructLayout(LayoutKind.Explicit)]
    private readonly struct CounterValue
    {
        [FieldOffset(0)] public readonly uint Status;
        [FieldOffset(8)] public readonly double Number;
        public bool Valid => Status <= 1 && double.IsFinite(Number);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CounterItem
    {
        public readonly char* Name;
        public readonly CounterValue Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr handle);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounterW(IntPtr handle, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr handle);
    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr handle);
}
