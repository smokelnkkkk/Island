namespace Island.Core;

internal static class HubGridLayout
{
    public static double Left(int index, int count, int columns, double slot)
    {
        var rowStart = index / columns * columns;
        var used = Math.Min(columns, count - rowStart);
        return (columns - used) * slot / 2 + (index - rowStart) * slot;
    }

    public static int Closest(double x, double y, int count, int columns, double slot, double height)
    {
        var row = Math.Clamp((int)Math.Floor(y / height), 0, (count - 1) / columns);
        var first = row * columns;
        var column = (int)Math.Floor((x - Left(first, count, columns, slot)) / slot);
        return first + Math.Clamp(column, 0, Math.Min(columns, count - first) - 1);
    }

    public static void MergeOrder(List<HubSection> saved, IReadOnlyList<HubSection> visible)
    {
        var included = visible.ToHashSet();
        var next = 0;
        for (var i = 0; i < saved.Count; i++)
            if (included.Contains(saved[i])) saved[i] = visible[next++];
    }
}
