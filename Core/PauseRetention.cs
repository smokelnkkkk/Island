namespace Island.Core;

internal sealed class PauseRetention(TimeProvider clock)
{
    private long? began;

    public TimeSpan? Remaining(TimeSpan? delay)
    {
        began ??= clock.GetTimestamp();
        return delay is { } span ? span - clock.GetElapsedTime(began.Value) : null;
    }

    public void Reset() => began = null;
}
