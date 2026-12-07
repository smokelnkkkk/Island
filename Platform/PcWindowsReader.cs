using System.Runtime.InteropServices;
using Island.Core;
using Microsoft.Win32;

namespace Island.Platform;

internal sealed unsafe class PcWindowsReader : IDisposable
{
    private const uint AllProcessorGroups = 0xffff;
    internal const string GpuEnginePath = @"\GPU Engine(*)\Utilization Percentage";
    private readonly PcPerformanceCounters counters = new();
    private readonly IntPtr cpuCounter, gpuCounter, vramCounter;
    private readonly PcHardware hardware;
    private readonly PcAdapter? adapter;
    private readonly ProcessorPower[] power;
    private readonly bool singleGroup;
    private readonly TimeProvider time;
    private readonly uint gpuHandle;
    private (ulong Idle, ulong Total)? previousCpu;
    private long? temperatureTick;
    private double? temperature;
    private bool initialized;

    public PcWindowsReader(PcRequest request, TimeProvider time)
    {
        this.time = time;
        try
        {
            var threads = (int)GetActiveProcessorCount(AllProcessorGroups);
            singleGroup = GetActiveProcessorGroupCount() == 1;
            string? name = null;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                name = (key?.GetValue("ProcessorNameString") as string)?.Trim();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { }
            var installed = GetPhysicallyInstalledSystemMemory(out var kilobytes) ? kilobytes * 1024 : (ulong?)null;
            hardware = new(name, PhysicalCores(), threads, installed);
            power = request.Frequency && singleGroup ? new ProcessorPower[threads] : [];
            cpuCounter = counters.Add(@"\Processor Information(_Total)\% Processor Time");
            if (!request.Gpu) return;
            var adapters = Adapters();
            adapter = request.GpuId.Length == 0 ? adapters.FirstOrDefault() : adapters.FirstOrDefault(x => x.Id == request.GpuId);
            if (adapter is null) return;
            gpuCounter = counters.Add(GpuEnginePath);
            if (request.Vram)
                vramCounter = counters.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            if (request.Temperature)
            {
                var open = new OpenAdapter { Luid = adapter.Luid };
                if (D3DKMTOpenAdapterFromLuid(ref open) == 0) gpuHandle = open.Handle;
            }
        }
        catch
        {
            counters.Dispose();
            throw;
        }
    }

    public PcSample Read(bool discontinuity)
    {
        var timestamp = time.GetTimestamp();
        var collected = counters.Collect();
        var cpuFromTimes = singleGroup ? CpuFromTimes() : null;
        var state = new MemoryStatus { Length = (uint)sizeof(MemoryStatus) };
        var ramOk = GlobalMemoryStatusEx(ref state) && state.Total > 0 && state.Available <= state.Total;
        var used = ramOk ? state.Total - state.Available : (ulong?)null;
        var cpuLoad = initialized && !discontinuity ?
            (collected ? PcPerformanceCounters.Read(cpuCounter) : null) ?? cpuFromTimes : null;
        if (cpuLoad.HasValue) cpuLoad = Math.Clamp(cpuLoad.Value, 0, 100);
        var gpuLoad = initialized && !discontinuity && collected && adapter is not null ? counters.ReadGpuLoad(gpuCounter, adapter.Luid) : null;
        initialized = true;
        return new(time.GetUtcNow(), timestamp, discontinuity, cpuLoad, used * 100d / state.Total, gpuLoad, hardware, Frequency(),
            used, ramOk ? state.Available : null, ramOk ? state.Total : null, adapter,
            collected && adapter is not null ? counters.ReadDedicatedMemory(vramCounter, adapter.Luid) : null,
            Temperature(timestamp));
    }

    private double? CpuFromTimes()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            previousCpu = null;
            return null;
        }
        var total = kernel.Ticks + user.Ticks;
        var prior = previousCpu;
        previousCpu = (idle.Ticks, total);
        if (prior is not { } last || total <= last.Total || idle.Ticks < last.Idle || idle.Ticks - last.Idle > total - last.Total)
            return null;
        return 100 - (idle.Ticks - last.Idle) * 100d / (total - last.Total);
    }

    private int? Frequency()
    {
        if (power.Length == 0) return null;
        fixed (ProcessorPower* data = power)
        {
            if (CallNtPowerInformation(11, IntPtr.Zero, 0, data, (uint)(sizeof(ProcessorPower) * power.Length)) != 0)
                return null;
        }
        long sum = 0;
        foreach (var core in power)
        {
            if (core.CurrentMhz is 0 or > 20000) return null;
            sum += core.CurrentMhz;
        }
        return (int)(sum / power.Length);
    }

    private double? Temperature(long tick)
    {
        if (gpuHandle == 0) return null;
        if (temperatureTick is long last && time.GetElapsedTime(last, tick).TotalSeconds < 5) return temperature;
        temperatureTick = tick;
        // KMTQAITYPE_ADAPTERPERFDATA, physical index zero for the DXGI adapter.
        AdapterPerfData data = default;
        var request = new QueryAdapter { Handle = gpuHandle, Type = 62, Data = &data, Size = (uint)sizeof(AdapterPerfData) };
        temperature = D3DKMTQueryAdapterInfo(ref request) == 0 && data.Temperature is > 0 and <= 1500 ? data.Temperature / 10d : null;
        return temperature;
    }

    private static int PhysicalCores()
    {
        uint size = 0;
        GetLogicalProcessorInformationEx(0, null, ref size);
        if (size is 0 or > 1048576) return 0;
        var buffer = new byte[size];
        fixed (byte* address = buffer)
        {
            if (!GetLogicalProcessorInformationEx(0, address, ref size)) return 0;
            int count = 0;
            for (uint offset = 0; offset + 8 <= size;)
            {
                var length = *(uint*)(address + offset + 4);
                if (length < 8 || length > size - offset) return 0;
                if (*(int*)(address + offset) == 0) count++;
                offset += length;
            }
            return count;
        }
    }

    internal static PcAdapter[] Adapters()
    {
        // IDXGIFactory1::EnumAdapters1 and IDXGIAdapter1::GetDesc1.
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(in iid, out var factory) < 0) return [];
        var result = new List<PcAdapter>();
        var ids = new Dictionary<string, int>();
        try
        {
            var enumerate = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)(*(IntPtr**)factory)[12];
            for (uint index = 0; ; index++)
            {
                IntPtr current;
                if (enumerate(factory, index, &current) < 0) break;
                try
                {
                    var describe = (delegate* unmanaged[Stdcall]<IntPtr, AdapterDescription*, int>)(*(IntPtr**)current)[10];
                    AdapterDescription description = default;
                    if (describe(current, &description) < 0 || (description.Flags & 3) != 0) continue;
                    var key = $"{description.Vendor:X4}:{description.Device:X4}:{description.Subsystem:X8}:{description.Revision:X2}";
                    var ordinal = ids.GetValueOrDefault(key);
                    ids[key] = ordinal + 1;
                    result.Add(new($"{key}:{ordinal}", new string(description.Name).Trim(), description.Luid, (ulong)description.DedicatedVideo + description.DedicatedSystem));
                }
                finally { Marshal.Release(current); }
            }
        }
        finally { Marshal.Release(factory); }
        return result.ToArray();
    }

    public void Dispose()
    {
        if (gpuHandle != 0)
        {
            var handle = gpuHandle;
            D3DKMTCloseAdapter(ref handle);
        }
        counters.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, ExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct FileTime
    {
        private readonly uint low, high;
        public ulong Ticks => ((ulong)high << 32) | low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ProcessorPower
    {
        public readonly uint Number, MaximumMhz, CurrentMhz, LimitMhz, MaxIdleState, CurrentIdleState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDescription
    {
        public fixed char Name[128];
        public uint Vendor, Device, Subsystem, Revision;
        public nuint DedicatedVideo, DedicatedSystem, SharedSystem;
        public ulong Luid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenAdapter { public ulong Luid; public uint Handle; }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryAdapter { public uint Handle, Type; public void* Data; public uint Size; }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct AdapterPerfData { [FieldOffset(56)] public uint Temperature; }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong kilobytes);
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll")]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, byte* buffer, ref uint size);
    [DllImport("kernel32.dll")]
    private static extern uint GetActiveProcessorCount(uint group);
    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();
    [DllImport("powrprof.dll")]
    private static extern int CallNtPowerInformation(int level, IntPtr input, uint inputLength, ProcessorPower* output, uint outputLength);
    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(in Guid iid, out IntPtr factory);
    [DllImport("gdi32.dll")]
    private static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapter request);
    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryAdapterInfo(ref QueryAdapter request);
    [DllImport("gdi32.dll")]
    private static extern int D3DKMTCloseAdapter(ref uint handle);
}
