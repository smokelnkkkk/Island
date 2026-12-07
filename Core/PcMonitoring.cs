namespace Island.Core;

public enum PcResource { Cpu, Ram, Gpu }
public enum PcDemo { Low, Normal, High, Wave, Warning, Unavailable }

public sealed class PcWarningSettings(int threshold, int sustainedSeconds)
{
    public PcWarningSettings() : this(95, 30) { }

    public bool Enabled { get; set; }
    public int Threshold { get; set; } = threshold;
    public int SustainedSeconds { get; set; } = sustainedSeconds;
    public int DurationSeconds { get; set; } = 5;
    public bool Sound { get; set; }
    public int Priority { get; set; } = 75;

    internal void Normalize()
    {
        Threshold = Math.Clamp(Threshold, 1, 100);
        SustainedSeconds = Math.Clamp(SustainedSeconds, 1, 600);
        DurationSeconds = Math.Clamp(DurationSeconds, 1, 30);
        Priority = Math.Clamp(Priority, 0, 100);
    }
}

public sealed class PcSettings
{
    public bool Pinned { get; set; }
    public bool Percentages { get; set; } = true;
    public bool Indicators { get; set; } = true;
    public bool Details { get; set; } = true;
    public bool Temperatures { get; set; } = true;
    public bool Graphs { get; set; } = true;
    public int HistorySeconds { get; set; } = 60;
    public int IntervalMs { get; set; } = 1000;
    public string GpuId { get; set; } = "";
    public List<PcResource> Order { get; set; } = [.. Enum.GetValues<PcResource>()];
    public List<PcResource> Disabled { get; set; } = [];
    public PcWarningSettings CpuWarning { get; set; } = new(95, 30);
    public PcWarningSettings RamWarning { get; set; } = new(90, 30);
    public PcWarningSettings GpuWarning { get; set; } = new(98, 60);

    public PcWarningSettings Warning(PcResource resource) => resource switch
    {
        PcResource.Cpu => CpuWarning, PcResource.Ram => RamWarning, _ => GpuWarning
    };

    public void Normalize()
    {
        Order = (Order ?? []).Where(x => Enum.IsDefined(x)).Concat(Enum.GetValues<PcResource>()).Distinct().ToList();
        Disabled = (Disabled ?? []).Where(x => Enum.IsDefined(x)).Distinct().ToList();
        if (HistorySeconds is not (30 or 60 or 300)) HistorySeconds = 60;
        if (IntervalMs is not (500 or 1000 or 2000 or 5000)) IntervalMs = 1000;
        GpuId ??= "";
        CpuWarning ??= new(95, 30);
        RamWarning ??= new(90, 30);
        GpuWarning ??= new(98, 60);
        foreach (var resource in Order) Warning(resource).Normalize();
    }
}

public sealed record PcAdapter(string Id, string Name, ulong Luid, ulong DedicatedBytes);
public sealed record PcHardware(string? Cpu, int Cores, int Threads, ulong? InstalledBytes);
public sealed record PcSample(DateTimeOffset Time, long Tick, bool BreakBefore,
    double? Cpu, double? Ram, double? Gpu, PcHardware Hardware, int? Mhz,
    ulong? UsedRam, ulong? AvailableRam, ulong? UsableRam, PcAdapter? Adapter, ulong? UsedVram, double? GpuTemperature)
{
    public double? Load(PcResource kind) => kind switch { PcResource.Cpu => Cpu, PcResource.Ram => Ram, _ => Gpu };
}

public sealed record PcCompact(string Order, bool Percentages, bool Indicators, double? Cpu, double? Ram, double? Gpu)
{
    public IEnumerable<PcResource> Resources => Order.Select(c => (PcResource)(c - '0'));
    public double? Load(PcResource kind) => kind switch { PcResource.Cpu => Cpu, PcResource.Ram => Ram, _ => Gpu };
    public static PcCompact From(PcSettings config, PcSample? sample) => new(
        new string(config.Order.Where(kind => !config.Disabled.Contains(kind)).Select(kind => (char)('0' + (int)kind)).ToArray()),
        config.Percentages, config.Indicators, sample?.Cpu, sample?.Ram, sample?.Gpu);
}

public sealed class PcHistory
{
    // Five minutes at the fastest sample interval, including both endpoints.
    private readonly PcSample?[] samples = new PcSample[601];
    private int next;
    public int Count { get; private set; }

    public void Add(PcSample sample)
    {
        samples[next] = sample;
        next = (next + 1) % samples.Length;
        Count = Math.Min(Count + 1, samples.Length);
    }

    public PcSample? Latest => Count == 0 ? null : samples[(next + samples.Length - 1) % samples.Length];

    public IEnumerable<PcSample> Since(long tick, TimeProvider time, int seconds)
    {
        for (var i = Count; i > 0; i--)
        {
            var sample = samples[(next + samples.Length - i) % samples.Length]!;
            if (time.GetElapsedTime(sample.Tick, tick).TotalSeconds <= seconds && sample.Tick <= tick) yield return sample;
        }
    }
}

public sealed class PcWarningGate
{
    private long? since;
    private bool latched;
    private long? lastNotice;
    private (int Threshold, int Duration)? policy;

    public void Interrupt() => since = null;

    public bool Observe(double? load, long tick, TimeProvider time, PcWarningSettings options)
    {
        if (policy != (options.Threshold, options.SustainedSeconds))
        {
            policy = (options.Threshold, options.SustainedSeconds);
            since = null;
            latched = false;
        }
        if (!options.Enabled || load is null)
        {
            since = null;
            if (!options.Enabled) latched = false;
            return false;
        }
        if (load.Value < options.Threshold)
        {
            since = null;
            if (load.Value <= Math.Max(0, options.Threshold - 5)) latched = false;
            return false;
        }
        if (latched) return false;
        since ??= tick;
        if (time.GetElapsedTime(since.Value, tick).TotalSeconds < options.SustainedSeconds ||
            lastNotice is long last && time.GetElapsedTime(last, tick).TotalMinutes < 2) return false;
        lastNotice = tick;
        latched = true;
        return true;
    }
}
