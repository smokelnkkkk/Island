using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace Island.Core;

public sealed record MouseCharge(bool ReceiverPresent, int? Percent, DateTimeOffset? SampledAt,
    int RefreshMinutes = 5, bool ListenerUnavailable = false, bool AwaitingSample = false)
{
    public bool IsFresh(DateTimeOffset now) => ReceiverPresent && !ListenerUnavailable && !AwaitingSample && Percent is >= 0 and <= 100 &&
        SampledAt is { } sampled && now < sampled.AddMinutes(Math.Clamp(RefreshMinutes, 1, 60) * 2);

    public string ConnectionLabel(DateTimeOffset now) => !ReceiverPresent ? "Ресивер не подключён" :
        ListenerUnavailable ? "Чтение ресивера недоступно" : IsFresh(now) ? "Подключена по 2,4 ГГц" :
        Percent.HasValue ? "Свежих данных нет" : "Ожидание данных от мыши";

    public string DataLabel(DateTimeOffset now) => SampledAt is { } stamp ?
        $"{(IsFresh(now) ? "Обновлено" : "Последние данные")} · {stamp.ToLocalTime():g}" : "Данных о заряде пока нет";
}

public sealed record MouseAlert(Guid Id, int Percent, int Threshold, bool Demo = false)
{
    public string Caption => Threshold <= 5 ? "Критический заряд" : Threshold <= 10 ? "Предупреждение о заряде" : "Низкий заряд";
    public bool Valid => Id != Guid.Empty && Percent >= 0 && Percent <= Threshold && Threshold is >= 1 and <= 100;
}

public sealed record MouseRequest(string Operation, MouseAlert? Alert = null);
public sealed record MouseReply(bool Accepted, MouseCharge? Charge = null);

public static class MouseWire
{
    public const string DeviceName = "Attack Shark R1";
    public const string AppPipe = "Island.MouseBattery.App.v1";
    public const string IslandPipe = "Island.MouseBattery.Alerts.v1";
    private const int MaxBytes = 2048;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    public static async Task<MouseReply?> Call(string name, MouseRequest request, CancellationToken token = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(1300));
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, Options);
        try
        {
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            await Write(pipe, request, deadline.Token).ConfigureAwait(false);
            return await Read<MouseReply>(pipe, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (PipeError(e)) { return null; }
    }

    public static async Task Listen(string name, Func<MouseRequest, CancellationToken, Task<MouseReply>> handle,
        CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(2));
                var request = await Read<MouseRequest>(pipe, deadline.Token).ConfigureAwait(false);
                var response = request is null ? new MouseReply(false) : await handle(request, deadline.Token).ConfigureAwait(false);
                await Write(pipe, response, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (PipeError(e))
            {
                if (token.IsCancellationRequested) return;
                if (e is IOException or UnauthorizedAccessException)
                {
                    try { await Task.Delay(1000, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
            }
        }
    }

    private static bool PipeError(Exception e) =>
        e is IOException or UnauthorizedAccessException or OperationCanceledException or JsonException;

    private static async Task<T?> Read<T>(Stream pipe, CancellationToken token)
    {
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 1 or > MaxBytes) return default;
        var payload = new byte[length];
        await pipe.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(payload);
    }

    private static async Task Write<T>(Stream pipe, T message, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message);
        if (payload.Length > MaxBytes) throw new IOException("MouseBattery pipe message too long.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await pipe.WriteAsync(header, token).ConfigureAwait(false);
        await pipe.WriteAsync(payload, token).ConfigureAwait(false);
    }
}

public sealed class MouseAlertHistory
{
    private readonly Dictionary<Guid, DateTimeOffset> accepted = [];

    public bool First(Guid id, DateTimeOffset now)
    {
        foreach (var stale in accepted.Where(pair => now - pair.Value > TimeSpan.FromMinutes(10)).ToArray())
            accepted.Remove(stale.Key);
        if (accepted.ContainsKey(id)) return false;
        if (accepted.Count >= 256) accepted.Remove(accepted.Keys.First());
        accepted.Add(id, now);
        return true;
    }

    public void Remove(Guid id) => accepted.Remove(id);
}
