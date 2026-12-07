using System.IO;
using System.Media;

namespace Island.Platform;

internal sealed class EventSound : IDisposable
{
    private SoundPlayer? player;
    private MemoryStream? wave;

    public void Play(double volume)
    {
        Dispose();
        if (volume <= 0) return;
        const int rate = 22050;
        const int count = 3307;
        wave = new MemoryStream();
        using (var output = new BinaryWriter(wave, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            output.Write("RIFF"u8);
            output.Write(36 + count * 2);
            output.Write("WAVEfmt "u8);
            output.Write(16);
            output.Write((short)1);
            output.Write((short)1);
            output.Write(rate);
            output.Write(rate * 2);
            output.Write((short)2);
            output.Write((short)16);
            output.Write("data"u8);
            output.Write(count * 2);
            for (var index = 0; index < count; index++)
            {
                var seconds = (double)index / rate;
                var tail = 1 - index / (double)count;
                var shape = Math.Min(1, seconds * 110) * tail * tail;
                var tone = .65 * Math.Sin(Math.Tau * 659.25 * seconds) + .35 * Math.Sin(Math.Tau * 880 * seconds);
                output.Write((short)(tone * shape * volume * 11_000));
            }
        }
        wave.Position = 0;
        player = new SoundPlayer(wave);
        try { player.Play(); }
        catch (InvalidOperationException) { Dispose(); }
    }

    public void Dispose()
    {
        player?.Stop();
        player?.Dispose();
        wave?.Dispose();
        player = null;
        wave = null;
    }
}
