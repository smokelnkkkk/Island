namespace Island.Core;

public enum EarbudCase { Round, HorizontalOval, VerticalOval, Rectangle, Square, Capsule }
public enum EarbudFinish { Matte, Gloss, Metal }
public enum EarbudEvent { Pinned, Connected, Disconnected, LowBattery }
public enum EarbudDemo { Connected, Disconnected, Separate, Case, Overall, Low, Unknown }

[Flags]
public enum BatteryParts { None = 0, Left = 1, Right = 2, Case = 4, Overall = 8, All = 15 }

public sealed record EarbudAppearance(string BudColor = "#23272D", string CaseColor = "#23272D",
    EarbudCase Shape = EarbudCase.Round, EarbudFinish Finish = EarbudFinish.Matte)
{
    public EarbudAppearance Normalize() => this with
    {
        BudColor = IslandSettings.IsTint(BudColor) ? BudColor : "#23272D",
        CaseColor = IslandSettings.IsTint(CaseColor) ? CaseColor : "#23272D",
        Shape = Enum.IsDefined(Shape) ? Shape : EarbudCase.Round,
        Finish = Enum.IsDefined(Finish) ? Finish : EarbudFinish.Matte
    };
}

public sealed class EarbudSettings
{
    public string Target { get; set; } = "";
    public bool NotifyConnect { get; set; } = true;
    public bool NotifyDisconnect { get; set; } = true;
    public bool Sounds { get; set; } = true;
    public bool Pinned { get; set; }
    public BatteryParts CompactParts { get; set; } = BatteryParts.All;
    public bool Warn20 { get; set; } = true;
    public bool Warn10 { get; set; } = true;
    public bool Warn5 { get; set; } = true;
    public Dictionary<string, EarbudAppearance> Appearances { get; set; } = [];
    public List<string> KnownFreeBuds { get; set; } = [];
    public EarbudAppearance Preview { get; set; } = new();

    public EarbudAppearance For(string id) => id.Length == 0 ? Preview : Appearances.GetValueOrDefault(id) ?? new();
    public void Normalize()
    {
        Target ??= "";
        Preview = (Preview ?? new()).Normalize();
        CompactParts &= BatteryParts.All;
        KnownFreeBuds = (KnownFreeBuds ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
        Appearances = (Appearances ?? []).Where(x => x.Value is not null)
            .ToDictionary(x => x.Key, x => x.Value.Normalize());
    }
}

public sealed record EarbudCharge(int? Left = null, int? Right = null, int? Case = null, int? Overall = null,
    bool? Charging = null, DateTimeOffset? Observed = null, EarbudSample? LeftSample = null, EarbudSample? RightSample = null,
    EarbudSample? CaseSample = null, EarbudSample? OverallSample = null)
{
    public EarbudSample? Sample(BatteryParts part) => part switch
    {
        BatteryParts.Left => LeftSample, BatteryParts.Right => RightSample, BatteryParts.Case => CaseSample, _ => OverallSample
    };
    public IEnumerable<(BatteryParts Part, int Value)> Values(BatteryParts parts = BatteryParts.All)
    {
        if (parts.HasFlag(BatteryParts.Left) && Left is >= 0 and <= 100) yield return (BatteryParts.Left, Left.Value);
        if (parts.HasFlag(BatteryParts.Right) && Right is >= 0 and <= 100) yield return (BatteryParts.Right, Right.Value);
        if (parts.HasFlag(BatteryParts.Case) && Case is >= 0 and <= 100) yield return (BatteryParts.Case, Case.Value);
        if (parts.HasFlag(BatteryParts.Overall) && Overall is >= 0 and <= 100) yield return (BatteryParts.Overall, Overall.Value);
    }

    public static string Label(BatteryParts part) => part switch
    {
        BatteryParts.Left => "Левый", BatteryParts.Right => "Правый", BatteryParts.Case => "Кейс", _ => "Наушники"
    };
}

public sealed record EarbudSample(int Value, bool? Charging, DateTimeOffset Observed);
public sealed record EarbudDevice(string Id, string Name, bool Connected, bool AudioAvailable, bool FreeBuds, EarbudCharge Charge);
public sealed record EarbudCard(EarbudAppearance Appearance, EarbudCharge Charge, EarbudEvent Event, BatteryParts Parts = BatteryParts.All);

internal sealed class EarbudAlerts
{
    private record Level(DateTimeOffset Observed, HashSet<int> Sent);
    private readonly Dictionary<(string, BatteryParts), Level> levels = [];

    public IEnumerable<(BatteryParts Part, int Value)> Observe(EarbudDevice device, EarbudSettings settings)
    {
        if (!device.Connected || device.Charge.Observed is null) yield break;
        foreach (var (part, value) in device.Charge.Values())
        {
            if (part == BatteryParts.Overall && (device.Charge.Left.HasValue || device.Charge.Right.HasValue)) continue;
            var sample = device.Charge.Sample(part);
            var observed = sample?.Observed ?? device.Charge.Observed.Value;
            var key = (device.Id, part);
            var previous = levels.GetValueOrDefault(key);
            if (previous is not null && previous.Observed >= observed) continue;
            var sent = previous?.Sent ?? [];
            // Two percentage points of hysteresis keep a value oscillating at a threshold quiet.
            sent.RemoveWhere(threshold => value >= threshold + 2);
            levels[key] = new(observed, sent);
            if ((sample is null ? device.Charge.Charging : sample.Charging) == true) continue;
            var enabled = new[] { (5, settings.Warn5), (10, settings.Warn10), (20, settings.Warn20) };
            var reached = enabled.Where(t => t.Item2 && value <= t.Item1 && sent.Add(t.Item1)).ToArray();
            if (reached.Length > 0) yield return (part, value);
        }
    }
}
