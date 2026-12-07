using System.Globalization;

namespace Island.Core;

internal static class IdleClock
{
    public static string Time(DateTime local, IdleClockFormat format, bool seconds) =>
        local.ToString(format == IdleClockFormat.Hours12
            ? seconds ? "hh:mm:ss tt" : "hh:mm tt"
            : seconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);

    public static string Date(DateTime local, CultureInfo culture) => local.ToString("d MMM", culture);

    public static TimeSpan UntilNextTick(DateTime local, bool seconds)
    {
        var step = seconds ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute;
        return TimeSpan.FromTicks(step - local.Ticks % step);
    }
}
