using System.Runtime.InteropServices;
using System.Windows.Threading;
using Island.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Island.Platform;

internal sealed class MusicProvider : ActivityProvider
{
    private const int ArtworkLimit = 2 * 1024 * 1024;
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer pause, seek, rosterGrace, metadataFallback;
    private readonly PauseRetention retention = new(new BootTime());
    private readonly Func<TimeSpan?> pauseDelay;
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private readonly HashSet<Session> sessions = [];
    private readonly Dictionary<Session, Status> observed = [];
    private Session? chosen;
    private GlobalSystemMediaTransportControlsSessionPlaybackInfo? playback;
    private GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline;
    private readonly MusicTimeline position = new();
    private readonly Queue<(string Id, ActivityCommand Command, double Value)> commands = new();
    private TaskCompletionSource<bool>? playbackConfirmation;
    private bool confirmationTarget, executing, retainControlledSession;
    private CancellationTokenSource? metadataRequest, artworkRequest;
    private MusicTimelineSample? staleTimeline;
    private long? boundaryTime;
    private Track? track;
    private Activity? last;
    private bool published, played;
    private string? id;
    private bool disposed;
    private double targetSeek;

    public MusicProvider(Dispatcher dispatcher, Func<TimeSpan?> pauseDelay) : base(Module.Music)
    {
        this.dispatcher = dispatcher;
        this.pauseDelay = pauseDelay;
        metadataFallback = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        metadataFallback.Tick += (_, _) =>
        {
            metadataFallback.Interval = TimeSpan.FromSeconds(4);
            ReadMetadata();
        };
        pause = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        pause.Tick += (_, _) => { pause.Stop(); SelectSession(); };
        seek = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(125) };
        seek.Tick += (_, _) => { seek.Stop(); FlushSeek(); };
        rosterGrace = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        rosterGrace.Tick += (_, _) =>
        {
            rosterGrace.Stop();
            retainControlledSession = false;
            UpdateSessions();
        };
    }

    public string? ActiveTitle => last?.Title;
    public Activity? Snapshot => last;
    public string? Source { get; private set; }
    public event Action? SourceChanged;
    public event Action? SnapshotChanged;
    public void RefreshPolicy() => SelectSession();
    public void RefreshForHub()
    {
        UpdateSessions();
        if (metadataRequest is null) ReadMetadata();
    }

    public async Task Start()
    {
        try
        {
            var service = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (disposed || service is null) return;
            manager = service;
            manager.SessionsChanged += SessionsChanged;
            manager.CurrentSessionChanged += CurrentChanged;
            Available = true;
            UpdateSessions();
        }
        catch (Exception ex) when (Unavailable(ex)) { }
    }

    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) => Post(UpdateSessions);
    private void CurrentChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => Post(() =>
    {
        SelectSession();
        ReadMetadata();
    });
    private void PlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args) => Post(() =>
    {
        var previous = observed.GetValueOrDefault(sender);
        var latest = ReadPlayback(sender)?.PlaybackStatus;
        if (latest is { } known) observed[sender] = known;
        SelectSession(latest == Status.Playing && previous != Status.Playing && sender != chosen ? sender : null);
        if (chosen == sender && latest != previous) ReadMetadata();
    });
    private void MediaChanged(Session sender, MediaPropertiesChangedEventArgs args) => Post(() => { if (chosen == sender) ReadMetadata(mediaEvent: true); });
    private void TimelineChanged(Session sender, TimelinePropertiesChangedEventArgs args) => Post(() =>
    {
        if (chosen != sender) return;
        RefreshVisibleProgress();
    });

    private void Post(Action action) => dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (!disposed) action(); });

    private void UpdateSessions()
    {
        if (manager is null) return;
        try
        {
            var wasListening = sessions.Count > 0;
            Session? newPlayer = null;
            var current = manager.GetSessions().ToHashSet();
            foreach (var old in sessions.Except(current).ToArray())
            {
                old.PlaybackInfoChanged -= PlaybackChanged;
                sessions.Remove(old);
                observed.Remove(old);
            }
            foreach (var item in current)
            {
                if (!sessions.Add(item)) continue;
                item.PlaybackInfoChanged += PlaybackChanged;
                if (ReadPlayback(item)?.PlaybackStatus is not { } state) continue;
                observed[item] = state;
                if (wasListening && state == Status.Playing) newPlayer = item;
            }
            SelectSession(newPlayer);
        }
        catch (Exception ex) when (Unavailable(ex)) { }
    }

    private void SelectSession() => SelectSession(null);

    private void SelectSession(Session? newPlayer)
    {
        if (manager is null) return;
        Session? foreground = null;
        try { foreground = manager.GetCurrentSession(); }
        catch (Exception ex) when (Unavailable(ex)) { }
        var foregroundPlayback = ReadPlayback(foreground);
        var currentPlayback = ReadPlayback(chosen);
        var currentStatus = currentPlayback?.PlaybackStatus;
        // The WinRT session roster and its foreground projection can refresh before a local Pause settles.
        var heldAndResponsive = retainControlledSession && currentStatus is Status.Playing or Status.Paused or Status.Changing or Status.Opened;
        var listed = chosen is not null && (sessions.Contains(chosen) || chosen == foreground);
        if (heldAndResponsive && !listed)
        {
            if (!rosterGrace.IsEnabled) rosterGrace.Start();
        }
        else rosterGrace.Stop();
        var present = listed || heldAndResponsive;
        if (executing && chosen is not null && currentStatus != Status.Closed && (currentStatus is null || currentStatus == Status.Stopped)) return;
        var keep = present && IsUsable(currentPlayback) && currentStatus != Status.Stopped;
        Session? next = keep ? chosen :
            foregroundPlayback?.PlaybackStatus == Status.Playing ? foreground : null;
        var info = next is null ? null : next == chosen ? currentPlayback : foregroundPlayback;
        if (!executing && newPlayer is not null && ReadPlayback(newPlayer) is { PlaybackStatus: Status.Playing } newPlayback)
        {
            next = newPlayer;
            info = newPlayback;
        }
        if (next is null)
        {
            foreach (var candidate in sessions)
            {
                var state = ReadPlayback(candidate);
                if (state?.PlaybackStatus != Status.Playing) continue;
                next = candidate;
                info = state;
                break;
            }
        }
        if (next is null && present && IsUsable(currentPlayback)) { next = chosen; info = currentPlayback; }
        if (next is null && IsUsable(foregroundPlayback)) { next = foreground; info = foregroundPlayback; }
        if (next is null)
        {
            foreach (var candidate in sessions)
            {
                if (ReadPlayback(candidate) is not { } state || !IsUsable(state)) continue;
                next = candidate;
                info = state;
                break;
            }
        }
        var changed = next != chosen;
        if (changed)
        {
            Detach();
            chosen = next;
            Source = next?.SourceAppUserModelId;
            SourceChanged?.Invoke();
            if (next is not null)
            {
                id = $"gsm:{Guid.NewGuid():N}";
                next.MediaPropertiesChanged += MediaChanged;
                next.TimelinePropertiesChanged += TimelineChanged;
                ReadMetadata();
            }
        }
        ApplySample(info, ReadTimeline(next));
    }

    private static bool IsUsable(GlobalSystemMediaTransportControlsSessionPlaybackInfo? info) =>
        info is { PlaybackStatus: Status.Playing or Status.Paused or Status.Changing or Status.Opened } ||
        info is { PlaybackStatus: Status.Stopped } && Choose(info) != PlaybackRequest.None;

    private static GlobalSystemMediaTransportControlsSessionPlaybackInfo? ReadPlayback(Session? session)
    {
        try { return session?.GetPlaybackInfo(); }
        catch (Exception ex) when (Unavailable(ex)) { return null; }
    }

    private static GlobalSystemMediaTransportControlsSessionTimelineProperties? ReadTimeline(Session? session)
    {
        try { return session?.GetTimelineProperties(); }
        catch (Exception ex) when (Unavailable(ex)) { return null; }
    }

    private async void ReadMetadata(bool mediaEvent = false)
    {
        if (chosen is not { } session || metadataRequest is not null && !mediaEvent) return;
        if (mediaEvent)
        {
            metadataRequest?.Cancel();
            CancelArtwork();
        }
        var request = new CancellationTokenSource();
        metadataRequest = request;
        try
        {
            var data = await Task.Run<(Track Metadata, IRandomAccessStreamReference? Thumbnail)?>(async () =>
            {
                var media = await session.TryGetMediaPropertiesAsync().AsTask(request.Token)
                    .WaitAsync(TimeSpan.FromSeconds(3), request.Token);
                if (media is null) return null;
                var title = string.IsNullOrWhiteSpace(media.Title) ? "Воспроизведение" : media.Title;
                var artist = string.IsNullOrWhiteSpace(media.Artist) ? media.AlbumArtist : media.Artist;
                artist = string.IsNullOrWhiteSpace(artist) ? "Исполнитель не указан" : artist;
                return (Metadata: new Track(title, artist, media.AlbumTitle, media.TrackNumber, null), Thumbnail: media.Thumbnail);
            }, request.Token);
            if (disposed || chosen != session || metadataRequest != request || data is not { } result) return;
            var previous = track;
            var changed = previous is null || previous.Identity != result.Metadata.Identity;
            if (previous is not null && changed)
            {
                // GSMTC can announce metadata and the timeline in either order.
                if (boundaryTime is null || Environment.TickCount64 - boundaryTime > 1800)
                {
                    staleTimeline = position.Sample;
                    position.Reset();
                    timeline = null;
                }
                boundaryTime = null;
                metadataFallback.Interval = TimeSpan.FromSeconds(4);
            }
            if (changed) track = result.Metadata;
            // A source can update its timeline without raising a separate notification.
            RefreshVisibleProgress();
            if (chosen == session && metadataRequest == request && (changed || mediaEvent))
                LoadArtwork(session, result.Thumbnail, previous?.Artwork);
        }
        catch (TimeoutException) { request.Cancel(); }
        catch (Exception ex) when (Unavailable(ex) || ex is OperationCanceledException) { }
        finally
        {
            if (metadataRequest == request) metadataRequest = null;
            request.Dispose();
        }
    }

    private void CancelArtwork()
    {
        artworkRequest?.Cancel();
        artworkRequest = null;
    }

    private async void LoadArtwork(Session session, IRandomAccessStreamReference? thumbnail, byte[]? previous)
    {
        CancelArtwork();
        var request = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        artworkRequest = request;
        try
        {
            var artwork = await Task.Run(async () =>
            {
                var bytes = await ReadArtwork(thumbnail, request.Token);
                return bytes is not null && previous is not null && bytes.AsSpan().SequenceEqual(previous) ? previous : bytes;
            }, request.Token);
            if (disposed || chosen != session || artworkRequest != request || track is not { } current || current.Artwork == artwork) return;
            track = current with { Artwork = artwork };
            RefreshVisibleProgress();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (artworkRequest == request) artworkRequest = null;
            request.Dispose();
        }
    }

    private static async Task<byte[]?> ReadArtwork(IRandomAccessStreamReference? reference, CancellationToken token)
    {
        if (reference is null) return null;
        try
        {
            using var stream = await reference.OpenReadAsync().AsTask(token);
            if (stream.Size is 0 or > ArtworkLimit) return null;
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            var loaded = await reader.LoadAsync((uint)stream.Size).AsTask(token);
            if (loaded == 0) return null;
            var result = new byte[loaded];
            reader.ReadBytes(result);
            return result;
        }
        catch (Exception ex) when (Unavailable(ex)) { return null; }
    }

    public void RefreshVisibleProgress()
    {
        if (chosen is not { } session) return;
        var sample = ReadTimeline(session);
        var latest = ReadPlayback(session);
        if (latest?.PlaybackStatus != playback?.PlaybackStatus || latest is null) { SelectSession(); return; }
        ApplySample(latest, sample);
    }

    private void ApplySample(GlobalSystemMediaTransportControlsSessionPlaybackInfo? latest,
        GlobalSystemMediaTransportControlsSessionTimelineProperties? sample)
    {
        if (latest?.PlaybackStatus == Status.Playing &&
            (!executing && playback?.PlaybackStatus == Status.Paused || playbackConfirmation is not null && confirmationTarget))
            retainControlledSession = false;
        playback = latest;
        var isPlaying = latest?.PlaybackStatus == Status.Playing;
        if (isPlaying && !metadataFallback.IsEnabled) metadataFallback.Start();
        else if (!isPlaying) metadataFallback.Stop();
        MusicTimelineSample? anchorSample = sample is null ? null : new(sample.StartTime, sample.EndTime, sample.Position, sample.LastUpdatedTime);
        if (anchorSample is { } incoming)
        {
            if (staleTimeline is { } stale && (incoming == stale ||
                incoming.Start == stale.Start && incoming.End == stale.End && incoming.Stamp != default && incoming.Stamp < stale.Stamp))
                anchorSample = null;
            else
            {
                staleTimeline = null;
                if (position.CrossedTrackBoundary(incoming))
                {
                    boundaryTime = Environment.TickCount64;
                    ReadMetadata();
                    if (isPlaying) metadataFallback.Interval = TimeSpan.FromMilliseconds(300);
                }
            }
        }
        position.Read(isPlaying, latest?.PlaybackRate ?? 1, anchorSample);
        if (anchorSample.HasValue && position.Sample == anchorSample) timeline = sample;
        if (latest?.PlaybackStatus == (confirmationTarget ? Status.Playing : Status.Paused)) playbackConfirmation?.TrySetResult(true);
        if (id is null || playback is not { } info) return;
        var playing = position.Playing;
        var controls = ActivityControls.None;
        if (Choose(info) != PlaybackRequest.None) controls |= ActivityControls.Toggle;
        if (info.Controls.IsPreviousEnabled) controls |= ActivityControls.Previous;
        if (info.Controls.IsNextEnabled) controls |= ActivityControls.Next;
        double? progress = null;
        var detail = playing ? "Воспроизведение" : info.PlaybackStatus == Status.Stopped ? "Остановлено" : "На паузе";
        if (position.Sample is { } anchor && anchor.End > anchor.Start)
        {
            var duration = (anchor.End - anchor.Start).TotalSeconds;
            var elapsed = position.PositionAt(DateTimeOffset.UtcNow);
            progress = elapsed / duration;
            detail = $"{ClockProvider.Format(elapsed)} / {ClockProvider.Format(duration)}";
            if (info.Controls.IsPlaybackPositionEnabled && timeline is { } time && time.MaxSeekTime > time.MinSeekTime) controls |= ActivityControls.Seek;
        }
        var item = new Activity(Module, id, track?.Title ?? "Воспроизведение", track?.Artist ?? "Медиасессия Windows",
            detail, progress, playing, Policy: EventPolicy.Persistent, Artwork: track?.Artwork, Controls: controls);
        var changed = last != item;
        last = item;
        var visible = AutomaticVisibility(info.PlaybackStatus);
        if (visible)
        {
            if (!published || changed) Publish(item, start: !published);
        }
        else if (published) Remove(item.Id);
        published = visible;
        if (changed) SnapshotChanged?.Invoke();
    }

    private bool AutomaticVisibility(Status state)
    {
        pause.Stop();
        if (state == Status.Playing)
        {
            played = true;
            retention.Reset();
            return true;
        }
        if (state == Status.Stopped)
        {
            played = false;
            retention.Reset();
        }
        if (!played) return false;
        var remaining = retention.Remaining(pauseDelay());
        if (remaining is null) return true;
        if (remaining <= TimeSpan.Zero) return false;
        pause.Interval = TimeSpan.FromMilliseconds(Math.Max(10, remaining.Value.TotalMilliseconds));
        pause.Start();
        return true;
    }

    private static PlaybackRequest Choose(GlobalSystemMediaTransportControlsSessionPlaybackInfo info, bool fallback = false) =>
        PlaybackCommands.Choose(info.PlaybackStatus == Status.Playing, info.Controls.IsPlayEnabled,
            info.Controls.IsPauseEnabled, info.Controls.IsPlayPauseToggleEnabled, fallback);

    public override void Execute(ActivityCommand command, string activityId, double value = 0)
    {
        if (activityId != id || chosen is null || disposed) return;
        if (command == ActivityCommand.SetLevel)
        {
            if (!double.IsFinite(value)) return;
            targetSeek = Math.Clamp(value, 0, 1);
            seek.Stop();
            seek.Start();
            return;
        }
        Enqueue(activityId, command, value);
    }

    private void FlushSeek() { if (id is { } current) Enqueue(current, ActivityCommand.SetLevel, targetSeek); }

    private void Enqueue(string activityId, ActivityCommand command, double value)
    {
        if (commands.Count >= 16) return;
        commands.Enqueue((activityId, command, value));
        if (!executing) _ = RunCommands();
    }

    private async Task RunCommands()
    {
        executing = true;
        try
        {
            while (!disposed && commands.TryDequeue(out var request))
            {
                if (request.Id != id || chosen is not { } session || ReadPlayback(session) is not { } info) continue;
                try
                {
                    var accepted = request.Command switch
                    {
                        ActivityCommand.Toggle => await Toggle(session, info),
                        ActivityCommand.Previous when info.Controls.IsPreviousEnabled => await session.TrySkipPreviousAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)),
                        ActivityCommand.Next when info.Controls.IsNextEnabled => await session.TrySkipNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)),
                        ActivityCommand.SetLevel when info.Controls.IsPlaybackPositionEnabled => await Seek(session, request.Value),
                        _ => false
                    };
                    if (!accepted && request.Command == ActivityCommand.Toggle) commands.Clear();
                    if (accepted && request.Command is ActivityCommand.Next or ActivityCommand.Previous) ReadMetadata();
                }
                catch (Exception ex) when (Unavailable(ex) || ex is TimeoutException) { if (request.Command == ActivityCommand.Toggle) commands.Clear(); }
                if (!disposed && request.Id == id) RefreshVisibleProgress();
            }
        }
        finally
        {
            executing = false;
            if (!disposed) SelectSession();
        }
    }

    private async Task<bool> Toggle(Session session, GlobalSystemMediaTransportControlsSessionPlaybackInfo info)
    {
        var request = Choose(info);
        if (request == PlaybackRequest.None) return false;
        var originalState = info.PlaybackStatus;
        confirmationTarget = originalState != Status.Playing;
        var desired = confirmationTarget ? Status.Playing : Status.Paused;
        var signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        playbackConfirmation = signal;
        if (!confirmationTarget) retainControlledSession = true;
        try
        {
            var accepted = await Send(session, request);
            if (disposed || chosen != session) return false;
            if (!accepted && request != PlaybackRequest.Toggle && ReadPlayback(session) is { } current &&
                current.PlaybackStatus == originalState && Choose(current, fallback: true) == PlaybackRequest.Toggle)
                accepted = await Send(session, PlaybackRequest.Toggle);

            if (!disposed && chosen == session) RefreshVisibleProgress();
            if (ReadPlayback(session)?.PlaybackStatus == desired) return true;
            return accepted && await signal.Task.WaitAsync(TimeSpan.FromMilliseconds(1500));
        }
        finally { playbackConfirmation = null; }
    }

    private static async Task<bool> Send(Session session, PlaybackRequest request) => request switch
    {
        PlaybackRequest.Play => await session.TryPlayAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)),
        PlaybackRequest.Pause => await session.TryPauseAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)),
        _ => await session.TryTogglePlayPauseAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2))
    };

    private static async Task<bool> Seek(Session session, double fraction)
    {
        if (ReadTimeline(session) is not { } time || time.MaxSeekTime <= time.MinSeekTime) return false;
        var ticks = time.StartTime.Ticks + (long)((time.EndTime - time.StartTime).Ticks * fraction);
        return await session.TryChangePlaybackPositionAsync(Math.Clamp(ticks, time.MinSeekTime.Ticks, time.MaxSeekTime.Ticks))
            .AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    }

    private void Detach()
    {
        seek.Stop();
        pause.Stop();
        rosterGrace.Stop();
        metadataFallback.Stop();
        metadataFallback.Interval = TimeSpan.FromSeconds(4);
        metadataRequest?.Cancel();
        metadataRequest = null;
        CancelArtwork();
        if (chosen is not null)
        {
            chosen.MediaPropertiesChanged -= MediaChanged;
            chosen.TimelinePropertiesChanged -= TimelineChanged;
        }
        var previousId = id;
        chosen = null;
        playbackConfirmation?.TrySetResult(false);
        retainControlledSession = false;
        playback = null;
        timeline = null;
        staleTimeline = null;
        boundaryTime = null;
        position.Reset();
        last = null;
        var wasPublished = published;
        published = played = false;
        retention.Reset();
        track = null;
        id = null;
        if (!disposed && previousId is not null)
        {
            if (wasPublished) Remove(previousId);
            SnapshotChanged?.Invoke();
        }
    }

    public override void Dispose()
    {
        disposed = true;
        pause.Stop();
        Detach();
        if (manager is not null)
        {
            manager.CurrentSessionChanged -= CurrentChanged;
            manager.SessionsChanged -= SessionsChanged;
        }
        foreach (var item in sessions) item.PlaybackInfoChanged -= PlaybackChanged;
        sessions.Clear();
        observed.Clear();
        manager = null;
        SourceChanged = null;
        SnapshotChanged = null;
        base.Dispose();
    }

    private static bool Unavailable(Exception ex) => ex is COMException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException;
    private sealed record Track(string Title, string Artist, string Album, int Number, byte[]? Artwork)
    {
        public (string, string, string, int) Identity => (Title, Artist, Album, Number);
    }
}
