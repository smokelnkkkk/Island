using System.Diagnostics;
using System.Windows.Threading;
using Island.Core;

namespace Island.Platform;

internal sealed record PcRequest(int Milliseconds, string GpuId, bool Gpu, bool Frequency, bool Vram, bool Temperature);

internal sealed class PcMonitor(Dispatcher dispatcher) : IDisposable
{
    private CancellationTokenSource? active;
    private Task worker = Task.CompletedTask;
    private PcRequest? request;
    private bool disposed;

    public PcHistory History { get; } = new();
    public bool Running => active is not null;
    public event Action<PcSample>? Sampled;

    public void Configure(PcRequest? next, bool reset = false)
    {
        if (disposed || !reset && request == next) return;
        request = next;
        if (active is { } old)
        {
            old.Cancel();
            _ = worker.ContinueWith(_ => old.Dispose(), TaskScheduler.Default);
        }
        active = null;
        if (next is null) return;
        var source = active = new();
        var previous = worker;
        worker = Task.Run(() => Run(previous, next, source));
    }

    private async Task Run(Task previous, PcRequest plan, CancellationTokenSource source)
    {
        var token = source.Token;
        var time = TimeProvider.System;
        try
        {
            await previous.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            using var reader = new PcWindowsReader(plan, time);
            long? lastTick = null;
            DateTimeOffset? lastUtc = null;
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(plan.Milliseconds));
            do
            {
                var tick = time.GetTimestamp();
                var utc = time.GetUtcNow();
                var tolerance = TimeSpan.FromMilliseconds(plan.Milliseconds * 2.5);
                var gap = lastTick is not long last || time.GetElapsedTime(last, tick) > tolerance ||
                    lastUtc is { } before && (utc < before || utc - before > tolerance);
                var sample = reader.Read(gap);
                lastTick = sample.Tick;
                lastUtc = sample.Time;
                await dispatcher.InvokeAsync(() =>
                {
                    if (active != source) return;
                    History.Add(sample);
                    Sampled?.Invoke(sample);
                }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
            } while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || dispatcher.HasShutdownStarted) { }
        catch (Exception error)
        {
            Trace.TraceError("PC monitoring: {0}", error);
            if (!dispatcher.HasShutdownStarted)
                _ = dispatcher.BeginInvoke(() =>
                {
                    if (active != source) return;
                    active = null;
                    source.Dispose();
                    var unavailable = new PcSample(time.GetUtcNow(), time.GetTimestamp(), true, null, null, null,
                        new(null, 0, 0, null), null, null, null, null, null, null, null);
                    History.Add(unavailable);
                    Sampled?.Invoke(unavailable);
                });
        }
    }

    public void Dispose()
    {
        Configure(null);
        disposed = true;
    }
}
