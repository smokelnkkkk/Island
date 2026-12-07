using System.Diagnostics;
using Island.Core;
using Island.Platform;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace Island;

public partial class App
{
    private async Task ProbeMinimizedSpotify(List<string> log)
    {
        if (musicInitialization is not null) await musicInitialization.WaitAsync(TimeSpan.FromSeconds(8));
        if (real.GetValueOrDefault(Module.Music) is not MusicProvider music ||
            !await WaitFor(() => music.Source?.Contains("Spotify", StringComparison.OrdinalIgnoreCase) == true &&
                                 music.Snapshot is { Title: not "Воспроизведение" } item && item.Controls.HasFlag(ActivityControls.Next)))
        {
            log.Add("INFO Spotify did not expose a selected GSMTC session with Next available.");
            return;
        }

        var before = music.Snapshot!;
        music.Execute(ActivityCommand.Next, before.Id);
        var timer = Stopwatch.StartNew();
        try
        {
            Check(log, await WaitFor(() => music.Source?.Contains("Spotify", StringComparison.OrdinalIgnoreCase) == true &&
                music.Snapshot is { } current && current.Title != before.Title && current.Title != "Воспроизведение"),
                $"minimized Spotify publishes a new track through Island after {timer.ElapsedMilliseconds} ms (100 ms test sampling)");
        }
        finally
        {
            if (!before.Running && music.Source?.Contains("Spotify", StringComparison.OrdinalIgnoreCase) == true &&
                music.Snapshot is { Running: true } started)
            {
                music.Execute(ActivityCommand.Toggle, started.Id);
                await WaitFor(() => music.Snapshot is { Running: false });
            }
        }
    }

    private async Task ProbeTrackChange(List<string> log)
    {
        if (musicInitialization is not null) await musicInitialization.WaitAsync(TimeSpan.FromSeconds(8));
        if (real.GetValueOrDefault(Module.Music) is not MusicProvider { Available: true } music)
            throw new InvalidOperationException("GSMTC is unavailable");
        settings.MusicWindow = MusicWindowMode.Off;
        UpdateDesktop();

        using var one = await TestTrack(4);
        using var two = await TestTrack(36);
        using var three = await TestTrack(42);
        using var four = await TestTrack(48);
        using var cover = await TestCover();
        using var player = new MediaPlayer { IsMuted = true };
        var list = new MediaPlaybackList();
        const string prefix = "Island playlist ";
        Add(list, one, "one");
        Add(list, two, "two");
        Add(list, three, "three");
        Add(list, four, "four");
        var naturalStart = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        list.CurrentItemChanged += (_, e) =>
        {
            if (e.NewItem == list.Items[1]) naturalStart.TrySetResult(Stopwatch.GetTimestamp());
        };

        player.Source = list;
        player.Play();
        Check(log, await WaitFor(() => music.Snapshot is { Title: prefix + "one", Running: true }),
            "Windows MediaPlaybackList starts the first track through GSMTC");
        var automatic = await naturalStart.Task.WaitAsync(TimeSpan.FromSeconds(8));
        var latency = await Observe("two", "00:36", automatic);
        Check(log, latency <= 500, $"natural transition: metadata appears after {latency:0} ms");
        Check(log, await WaitFor(() => music.Snapshot is { Title: prefix + "two", Subtitle: "Artist two", Artwork: not null }),
            "artist and cover follow the new track");

        var manual = Stopwatch.GetTimestamp();
        list.MoveTo(2);
        latency = await Observe("three", "00:42", manual);
        Check(log, latency <= 500, $"manual switch: metadata appears after {latency:0} ms");
        list.MoveTo(1);
        list.MoveTo(0);
        list.MoveTo(3);
        await Observe("four", "00:48", Stopwatch.GetTimestamp());
        await Task.Delay(650);
        Check(log, music.Snapshot is { Title: prefix + "four", Subtitle: "Artist four" }, "rapid switches keep the last title and artist");

        list.ShuffleEnabled = true;
        var beforeShuffle = list.CurrentItem;
        list.MoveNext();
        Check(log, await WaitFor(() => list.CurrentItem is { } item && item != beforeShuffle &&
            music.Snapshot?.Title == item.GetDisplayProperties().MusicProperties.Title), "shuffle selects the correct track");
        player.Pause();
        Check(log, await WaitFor(() => music.Snapshot is { Running: false }), "pause still reports the actual state");

        void Add(MediaPlaybackList target, IRandomAccessStream audio, string name) => target.Items.Add(Item(audio, name));

        MediaPlaybackItem Item(IRandomAccessStream audio, string name)
        {
            var item = new MediaPlaybackItem(MediaSource.CreateFromStream(audio, "audio/wav"));
            var display = item.GetDisplayProperties();
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = prefix + name;
            display.MusicProperties.Artist = "Artist " + name;
            display.Thumbnail = RandomAccessStreamReference.CreateFromStream(cover);
            item.ApplyDisplayProperties(display);
            return item;
        }

        async Task<double> Observe(string name, string duration, long began)
        {
            var started = Stopwatch.StartNew();
            double? seen = null;
            while (started.Elapsed < TimeSpan.FromSeconds(3))
            {
                if (music.Snapshot is { } snapshot && snapshot.Title == prefix + name && snapshot.Subtitle == "Artist " + name)
                {
                    seen ??= Math.Max(0, Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                    if (snapshot.Details.EndsWith(duration) && snapshot.Progress is >= 0 and < .25) return seen.Value;
                }
                await Task.Delay(20);
            }
            throw new InvalidOperationException($"No synchronized snapshot for {name}; current={music.Snapshot?.Title}, time={music.Snapshot?.Details}");
        }
    }
}
