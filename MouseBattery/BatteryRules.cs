namespace MouseBattery;

internal static class BatteryRules
{
    // This verified wireless R1 report carries charge in steps of ten percent.
    public static int? Decode(ReadOnlySpan<byte> bytes) =>
        bytes.Length == 5 && bytes[0] == 3 && bytes[1] == 0x10 && bytes[2] == 0x40 &&
        bytes[3] is 1 or 2 or 3 or 0x80 && bytes[4] <= 10 ? bytes[4] * 10 : null;
}

internal sealed class BatteryThresholds
{
    private readonly HashSet<int> fired = [];
    private int? last;

    public void Rebase() => last = null;

    public int? Observe(int value, IEnumerable<int> thresholds)
    {
        int? selected = null;
        foreach (var threshold in thresholds.Distinct())
        {
            if (value >= Math.Min(100, threshold + 5) && value > threshold) fired.Remove(threshold);
            if (value > threshold || !fired.Add(threshold) || last is not { } previous || previous <= threshold) continue;
            selected = selected is null ? threshold : Math.Min(selected.Value, threshold);
        }
        last = value;
        return selected;
    }
}
