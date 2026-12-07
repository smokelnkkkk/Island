namespace Island.Core;

internal enum PlaybackRequest { None, Play, Pause, Toggle }

internal static class PlaybackCommands
{
    public static PlaybackRequest Choose(bool playing, bool canPlay, bool canPause, bool canToggle, bool toggleOnly = false)
    {
        if (!toggleOnly && (playing ? canPause : canPlay)) return playing ? PlaybackRequest.Pause : PlaybackRequest.Play;
        return canToggle ? PlaybackRequest.Toggle : PlaybackRequest.None;
    }
}

internal readonly record struct MusicTimelineSample(TimeSpan Start, TimeSpan End, TimeSpan Position, DateTimeOffset Stamp);

internal sealed class MusicTimeline
{
    public MusicTimelineSample? Sample { get; private set; }
    public bool Playing { get; private set; }
    private double rate;

    public bool CrossedTrackBoundary(MusicTimelineSample next)
    {
        if (Sample is not { } previous || previous == next ||
            previous.Stamp != default && next.Stamp != default && next.Stamp < previous.Stamp) return false;
        if (previous.Start != next.Start || previous.End != next.End) return true;
        var offset = (next.Position - next.Start).TotalSeconds;
        return Playing && offset is >= 0 and <= 3 && PositionAt(next.Stamp) - offset >= 4;
    }

    public void Read(bool playing, double playbackRate, MusicTimelineSample? sample)
    {
        Playing = playing;
        rate = double.IsFinite(playbackRate) ? playbackRate : 1;
        if (sample is not { } latest) return;
        if (Sample is not { } previous || previous.Start != latest.Start || previous.End != latest.End ||
            previous.Stamp == default || latest.Stamp == default || latest.Stamp >= previous.Stamp) Sample = latest;
    }

    public double PositionAt(DateTimeOffset now)
    {
        if (Sample is not { } point || point.End <= point.Start) return 0;
        var elapsed = Playing && point.Stamp != default ? Math.Max(0, (now - point.Stamp).TotalSeconds) * rate : 0;
        return Math.Clamp((point.Position - point.Start).TotalSeconds + elapsed, 0, (point.End - point.Start).TotalSeconds);
    }

    public void Reset() { Sample = null; Playing = false; rate = 0; }
}
