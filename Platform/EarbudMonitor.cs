using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Island.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;
using Windows.Storage.Streams;

namespace Island.Platform;

internal sealed partial class EarbudMonitor : IDisposable
{
    private const string AepContainer = "System.Devices.Aep.ContainerId";
    private const string Container = "System.Devices.ContainerId";
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private const string Connected = "System.Devices.Aep.IsConnected";
    private const string Instance = "System.Devices.DeviceInstanceId";
    private const string ModelName = "System.Devices.ModelName";
    private const string Major = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string Minor = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string Appearance = "System.Devices.Aep.Bluetooth.Le.Appearance";
    private const string Category = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";
    private const string Subcategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";
    private const string FormFactor = "{1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E} 0";
    private const string WindowsBattery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private static readonly Guid BatteryStatus = new("00002bed-0000-1000-8000-00805f9b34fb");
    private static readonly DevPropKey BatteryProperty = new(new("104ea319-6ee2-4701-bd47-8ddbf425bbe5"), 2);
    private static readonly TimeSpan BatteryLifetime = TimeSpan.FromMinutes(12);
    private enum Source { Classic, LowEnergy, Render, Pnp }

    private sealed class Entry(DeviceInformation item, Source source)
    {
        public DeviceInformation Item { get; } = item;
        public Source Source { get; } = source;
        public DateTimeOffset? BatteryChanged { get; set; }
        public int? NativeBattery { get; set; }
        public bool PnpBatteryCandidate => Source == Source.Pnp &&
            (Item.Id.StartsWith(@"BTHHFENUM\", StringComparison.OrdinalIgnoreCase) ||
             Item.Id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) ||
             Item.Id.StartsWith(@"BTHENUM\{0000111E-", StringComparison.OrdinalIgnoreCase) ||
             Item.Id.StartsWith(@"BTHENUM\{0000111F-", StringComparison.OrdinalIgnoreCase) ||
             Item.Id.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase));
        public DateTimeOffset ConnectedSince { get; set; } = DateTimeOffset.UtcNow;
        public string? Address { get; set; }
        public IEnumerable<Guid> Containers => new[] { Property(Item, Container), Property(Item, AepContainer) }
            .OfType<Guid>().Where(id => id != Guid.Empty).Distinct();
        public bool Connected => Property(Item, EarbudMonitor.Connected) is true;
    }

    private sealed class Session(DateTimeOffset since)
    {
        public DateTimeOffset Since { get; } = since;
        public Dictionary<string, GattBattery> Batteries { get; } = [];
        public DateTimeOffset NextWindowsRead { get; set; }
    }

    private sealed class GattBattery(Entry entry)
    {
        public Entry Entry { get; } = entry;
        public EarbudSample? Sample { get; set; }
        public DateTimeOffset NextRead { get; set; }
    }

    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer settle, batteryTimer;
    private readonly Dictionary<Source, DeviceWatcher> watchers = [];
    private readonly Dictionary<Source, string> failures = [];
    private readonly HashSet<Source> enumerated = [];
    private readonly Dictionary<(Source, string), Entry> entries = [];
    private readonly Dictionary<string, Session> sessions = [];
    private readonly HashSet<string> knownHeadphones = [];
    private readonly HashSet<string> knownFreeBuds = [];
    private CancellationTokenSource lifetime = new();
    private EarbudAudio? audioState;
    private bool disposed, reading, baseline;
    private int generation;

    public EarbudMonitor(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        settle = new(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(700) };
        settle.Tick += (_, _) => { settle.Stop(); Reconcile(); };
        batteryTimer = new(DispatcherPriority.Background, dispatcher);
        batteryTimer.Tick += (_, _) => { batteryTimer.Stop(); Reconcile(); };
    }

    public bool Economical { get; set; }
    public bool IsReady => baseline;
    public int WatcherCount => watchers.Values.Count(w => w.Status == DeviceWatcherStatus.EnumerationCompleted);
    public string Diagnostics => string.Join(", ", Enum.GetValues<Source>().Select(s =>
        $"{s}={failures.GetValueOrDefault(s) ?? watchers.GetValueOrDefault(s)?.Status.ToString() ?? "Unavailable"}/{entries.Keys.Count(k => k.Item1 == s)}"));
    public IReadOnlyList<EarbudDevice> Devices { get; private set; } = [];
    public event Action<bool>? Changed;

    public void Start(IEnumerable<string> rememberedModels)
    {
        knownFreeBuds.UnionWith(rememberedModels);
        audioState = new(() =>
        {
            if (dispatcher.HasShutdownStarted) return;
            dispatcher.BeginInvoke(() => { if (!disposed && audioState is not null) Schedule(); });
        });
        Start(Source.Classic, BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            [AepContainer, Container, Address, Connected, Major, Minor, WindowsBattery, ModelName], DeviceInformationKind.AssociationEndpoint);
        Start(Source.LowEnergy, BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            [AepContainer, Container, Address, Connected, Appearance, Category, Subcategory, WindowsBattery], DeviceInformationKind.AssociationEndpoint);
        Start(Source.Render, MediaDevice.GetAudioRenderSelector(), [Container, Instance, FormFactor], DeviceInformationKind.DeviceInterface);
        Start(Source.Pnp, "System.Devices.DeviceInstanceId:~<\"BTHENUM\" OR System.Devices.DeviceInstanceId:~<\"BTHHFENUM\" OR System.Devices.DeviceInstanceId:~<\"BTHLEDEVICE\"",
            [Container, WindowsBattery, ModelName], DeviceInformationKind.Device);
        Schedule();
    }

    public void Resume(IEnumerable<string> rememberedModels)
    {
        Stop();
        Start(rememberedModels);
    }

    public void Suspend() => Stop();

    private void Start(Source source, string query, string[] properties, DeviceInformationKind kind)
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(query, properties, kind);
            watchers.Add(source, watcher);
            watcher.Added += Added;
            watcher.Updated += Updated;
            watcher.Removed += Removed;
            watcher.EnumerationCompleted += Ready;
            watcher.Stopped += Ready;
            watcher.Start();
        }
        catch (Exception error) when (IsDeviceError(error))
        {
            failures[source] = $"0x{error.HResult:X8}";
            enumerated.Add(source);
        }
    }

    private void Post(DeviceWatcher watcher, Action<Source> apply)
    {
        if (dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            if (disposed) return;
            foreach (var (source, current) in watchers)
            {
                if (current != watcher) continue;
                apply(source);
                Schedule();
                break;
            }
        });
    }

    private void Added(DeviceWatcher sender, DeviceInformation item) => Post(sender, source =>
    {
        var address = ParseAddress(Property(item, Address) as string)
            ?? InstanceAddress(Property(item, Instance) as string ?? item.Id, source == Source.Render);
        var entry = new Entry(item, source) { Address = address };
        if (entry.PnpBatteryCandidate) entry.NativeBattery = ReadWindowsBattery(item.Id);
        entries[(source, item.Id)] = entry;
    });

    private void Updated(DeviceWatcher sender, DeviceInformationUpdate update) => Post(sender, source =>
    {
        if (!entries.TryGetValue((source, update.Id), out var entry)) return;
        var wasConnected = entry.Connected;
        entry.Item.Update(update);
        entry.Address = ParseAddress(Property(entry.Item, Address) as string) ?? entry.Address;
        if (!wasConnected && entry.Connected) entry.ConnectedSince = DateTimeOffset.UtcNow;
        if (source is Source.Classic or Source.LowEnergy && wasConnected && !entry.Connected)
            entry.BatteryChanged = null;
        if (update.Properties.ContainsKey(WindowsBattery) && (source == Source.Pnp || entry.Connected))
            entry.BatteryChanged = DateTimeOffset.UtcNow;
        if (entry.PnpBatteryCandidate) RefreshWindowsBattery(entry, DateTimeOffset.UtcNow);
    });

    private void Removed(DeviceWatcher sender, DeviceInformationUpdate update) =>
        Post(sender, source => entries.Remove((source, update.Id)));

    private void Ready(DeviceWatcher sender, object _) => Post(sender, source => enumerated.Add(source));

    private void Schedule()
    {
        settle.Stop();
        settle.Start();
    }

    private void Reconcile()
    {
        if (enumerated.Count < 4 || disposed) return;
        var now = DateTimeOffset.UtcNow;
        var peers = entries.Values.Where(e => e.Source is Source.Classic or Source.LowEnergy).ToList();
        var endpoints = entries.Values.Where(e => e.Source == Source.Render).ToArray();
        var pnp = entries.Values.Where(e => e.Source == Source.Pnp).ToArray();
        var next = new List<EarbudDevice>();
        var connectedIds = new HashSet<string>();
        DateTimeOffset? deadline = null;
        void WakeAt(DateTimeOffset time) { if (deadline is null || time < deadline) deadline = time; }

        while (peers.Count > 0)
        {
            var group = new List<Entry> { peers[0] };
            peers.RemoveAt(0);
            var addresses = group[0].Address is { } address ? new HashSet<string> { address } : [];
            var containers = group[0].Containers.ToHashSet();
            bool Matches(Entry entry) => (entry.Address is { } mac && addresses.Contains(mac)) || entry.Containers.Any(containers.Contains);
            for (var index = 0; index < group.Count; index++)
            {
                foreach (var peer in peers.Where(Matches).ToArray())
                {
                    group.Add(peer);
                    peers.Remove(peer);
                    if (peer.Address is { } mac) addresses.Add(mac);
                    containers.UnionWith(peer.Containers);
                }
            }
            var primary = group.OrderBy(e => e.Source).ThenBy(e => LeAppearance(e) == 0x0788)
                .ThenBy(e => e.Item.Id, StringComparer.Ordinal).First();
            var id = primary.Address is { } stable ? "bt:" + stable :
                primary.Containers.FirstOrDefault() is var guid && guid != Guid.Empty ? "container:" + guid.ToString("D") : primary.Item.Id;
            var matchingEndpoints = endpoints.Where(Matches).ToArray();
            var matchingPnp = pnp.Where(Matches).ToArray();
            var freeBuds = knownFreeBuds.Contains(id) || group.Concat(matchingEndpoints).Concat(matchingPnp).Any(IsFreeBuds);
            if (!freeBuds && !knownHeadphones.Contains(id) && !group.Any(IsHeadphone) && !matchingEndpoints.Any(IsHeadphone)) continue;
            knownHeadphones.Add(id);
            if (freeBuds) knownFreeBuds.Add(id);
            // A companion LE link may remain up after classic audio disconnects.
            var audio = matchingEndpoints.Any(e => audioState?.IsActive(e.Item.Id) ?? e.Item.IsEnabled);
            var connected = group.Any(e => e.Source == Source.Classic && e.Connected) ||
                (primary.Source == Source.LowEnergy || audio) &&
                group.Any(e => e.Source == Source.LowEnergy && LeAppearance(e) != 0x0788 && e.Connected);
            var charge = new EarbudCharge();
            if (connected)
            {
                connectedIds.Add(id);
                var since = group.Where(e => e.Connected && LeAppearance(e) != 0x0788).Min(e => e.ConnectedSince);
                if (!sessions.TryGetValue(id, out var session) || session.Since < since) sessions[id] = session = new(since);
                var le = group.Where(e => e.Source == Source.LowEnergy && e.Connected).ToDictionary(e => e.Item.Id);
                foreach (var source in session.Batteries.Keys.Where(id => !le.ContainsKey(id)).ToArray()) session.Batteries.Remove(source);
                foreach (var (source, peer) in le)
                    if (!session.Batteries.ContainsKey(source)) session.Batteries.Add(source, new(peer));
                if (matchingPnp.Any(e => e.PnpBatteryCandidate))
                {
                    if (session.NextWindowsRead <= now)
                    {
                        foreach (var node in matchingPnp.Where(e => e.PnpBatteryCandidate)) RefreshWindowsBattery(node, now);
                        session.NextWindowsRead = now.AddMinutes(Economical ? 8 : 4);
                    }
                    WakeAt(session.NextWindowsRead);
                }
                // The OS property has no measurement timestamp. Accept an actual property update only.
                var reports = group.Where(e => PartFor(e) == BatteryParts.Overall).Concat(matchingPnp)
                    .Where(e => e.BatteryChanged is { } stamp && stamp >= session.Since && now - stamp < BatteryLifetime)
                    .OrderByDescending(e => e.BatteryChanged);
                var samples = new Dictionary<BatteryParts, EarbudSample>();
                foreach (var report in reports)
                {
                    var level = report.PnpBatteryCandidate ? report.NativeBattery ?? Number(Property(report.Item, WindowsBattery)) :
                        Number(Property(report.Item, WindowsBattery));
                    if (level is not (>= 0 and <= 100)) continue;
                    samples[BatteryParts.Overall] = new(level.Value, null, report.BatteryChanged!.Value);
                    break;
                }
                foreach (var battery in session.Batteries.Values)
                {
                    if (!reading) WakeAt(battery.NextRead);
                    if (battery.Sample is not { } sample || now - sample.Observed >= BatteryLifetime) continue;
                    var part = PartFor(battery.Entry);
                    if (!samples.TryGetValue(part, out var previous) || previous.Observed < sample.Observed) samples[part] = sample;
                }
                if (samples.Count > 0)
                {
                    var left = samples.GetValueOrDefault(BatteryParts.Left);
                    var right = samples.GetValueOrDefault(BatteryParts.Right);
                    var caseBattery = samples.GetValueOrDefault(BatteryParts.Case);
                    var overall = samples.GetValueOrDefault(BatteryParts.Overall);
                    var newest = samples.Values.Max(s => s.Observed);
                    bool? charging = samples.Values.Any(s => s.Charging == true) ? true :
                        samples.Values.All(s => s.Charging == false) ? false : null;
                    charge = new(left?.Value, right?.Value, caseBattery?.Value, overall?.Value, charging, newest, left, right, caseBattery, overall);
                    WakeAt(samples.Values.Min(s => s.Observed) + BatteryLifetime);
                }
            }
            var name = string.IsNullOrWhiteSpace(primary.Item.Name) ? "Bluetooth-наушники" : primary.Item.Name;
            next.Add(new(id, name, connected, connected && audio, freeBuds, charge));
        }

        foreach (var id in sessions.Keys.Where(id => !connectedIds.Contains(id)).ToArray()) sessions.Remove(id);
        var ordered = next.OrderByDescending(e => e.FreeBuds).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(e => e.Id, StringComparer.Ordinal).ToArray();
        var notify = baseline;
        baseline = true;
        if (!Devices.SequenceEqual(ordered))
        {
            Devices = ordered;
            Changed?.Invoke(notify);
        }
        if (deadline is { } due && due <= now && !reading)
        {
            var candidate = sessions.Values.SelectMany(s => s.Batteries.Values).FirstOrDefault(b => b.NextRead <= now);
            if (candidate is not null) { _ = Sample(candidate); return; }
        }
        if (deadline is { } wake)
        {
            batteryTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, (wake - now).TotalMilliseconds));
            batteryTimer.Start();
        }
        else batteryTimer.Stop();
    }

    private async Task Sample(GattBattery battery)
    {
        reading = true;
        var version = generation;
        var interval = TimeSpan.FromMinutes(Economical ? 8 : 4);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        cancellation.CancelAfter(TimeSpan.FromSeconds(12));
        var token = cancellation.Token;
        EarbudSample? sample = null;
        try { sample = await ReadBattery(battery.Entry.Item.Id, token); }
        catch (Exception error) when (IsDeviceError(error) || error is OperationCanceledException) { }
        finally
        {
            if (!disposed && version == generation)
            {
                reading = false;
                battery.NextRead = DateTimeOffset.UtcNow + (sample is null ? TimeSpan.FromMinutes(15) : interval);
                battery.Sample = sample;
                Schedule();
            }
        }
    }

    private static async Task<EarbudSample?> ReadBattery(string id, CancellationToken token)
    {
        using var device = await BluetoothLEDevice.FromIdAsync(id).AsTask(token);
        if (device?.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        // Ask only for services Windows already knows about, on an existing LE link.
        var selector = GattDeviceService.GetDeviceSelectorForBluetoothDeviceIdAndUuid(device.BluetoothDeviceId,
            GattServiceUuids.Battery, BluetoothCacheMode.Cached);
        var known = await DeviceInformation.FindAllAsync(selector).AsTask(token);
        if (known.Count != 1 || device.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        using var service = await GattDeviceService.FromIdAsync(known[0].Id, GattSharingMode.SharedReadAndWrite).AsTask(token);
        if (service is null || device.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        var result = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached).AsTask(token);
        if (result.Status != GattCommunicationStatus.Success || result.Characteristics.Count != 1 ||
            device.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        var value = await result.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
        if (value.Status != GattCommunicationStatus.Success || value.Value.Length != 1) return null;
        using var reader = DataReader.FromBuffer(value.Value);
        var percent = reader.ReadByte();
        if (percent > 100 || device.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        bool? charging = null;
        var status = await service.GetCharacteristicsForUuidAsync(BatteryStatus, BluetoothCacheMode.Cached).AsTask(token);
        if (status.Status == GattCommunicationStatus.Success && status.Characteristics.Count == 1 &&
            device.ConnectionStatus == BluetoothConnectionStatus.Connected &&
            status.Characteristics[0].CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read))
        {
            var state = await status.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
            if (state.Status == GattCommunicationStatus.Success && state.Value.Length >= 3)
            {
                using var data = DataReader.FromBuffer(state.Value);
                data.ReadByte();
                var power = data.ReadByte();
                if ((power & 1) == 0) return null;
                charging = ((power >> 5) & 3) switch { 1 => true, 2 or 3 => false, _ => null };
            }
        }
        return device.ConnectionStatus == BluetoothConnectionStatus.Connected
            ? new(percent, charging, DateTimeOffset.UtcNow) : null;
    }

    private static bool IsHeadphone(Entry entry)
    {
        var item = entry.Item;
        if (entry.Source == Source.Classic && Number(Property(item, Major)) is 4 or 0x400 &&
            Number(Property(item, Minor)) is 1 or 2 or 6 or 0x18) return true;
        if (entry.Source == Source.LowEnergy && LeAppearance(entry) is >= 0x0940 and <= 0x0946) return true;
        if (entry.Source != Source.Render) return false;
        return Number(Property(item, FormFactor)) is 3 or 5 || HeadphoneName().IsMatch(item.Name);
    }

    private static int LeAppearance(Entry entry) => Number(Property(entry.Item, Appearance)) ??
        ((Number(Property(entry.Item, Category)) ?? 0) << 6) + (Number(Property(entry.Item, Subcategory)) ?? 0);
    private static BatteryParts PartFor(Entry entry) => LeAppearance(entry) switch
    {
        0x0945 => BatteryParts.Left, 0x0946 => BatteryParts.Right, 0x0788 => BatteryParts.Case, _ => BatteryParts.Overall
    };

    private static bool IsFreeBuds(Entry entry) => entry.Item.Name.Contains("FreeBuds 7i", StringComparison.OrdinalIgnoreCase)
        || Property(entry.Item, ModelName) is string model && model.Contains("FreeBuds 7i", StringComparison.OrdinalIgnoreCase)
        // The Windows hardware ID observed on the reference FreeBuds 7i.
        || entry.Source == Source.Pnp && entry.Item.Id.Contains("_VID&0001027D_PID&4104", StringComparison.OrdinalIgnoreCase);
    private static object? Property(DeviceInformation item, string property) => item.Properties.GetValueOrDefault(property);
    private static int? Number(object? value) => value switch
    {
        byte n => n, ushort n => n, int n => n, uint n when n <= int.MaxValue => (int)n, _ => null
    };
    private static string? ParseAddress(string? address)
    {
        if (address is null) return null;
        var normalized = address.Replace(":", "").Replace("-", "");
        return normalized.Length == 12 && normalized.All(Uri.IsHexDigit) ? normalized.ToUpperInvariant() : null;
    }

    private static string? InstanceAddress(string instance, bool walk)
    {
        var match = AddressFromNode(instance);
        if (match.Success) return match.Groups[1].Value.ToUpperInvariant();
        if (!walk || CM_Locate_DevNode(out var node, instance, 0) != 0) return null;
        for (var depth = 0; depth < 8 && CM_Get_Parent(out node, node, 0) == 0; depth++)
        {
            var buffer = new System.Text.StringBuilder(256);
            if (CM_Get_Device_ID(node, buffer, buffer.Capacity, 0) != 0) break;
            match = AddressFromNode(buffer.ToString());
            if (match.Success) return match.Groups[1].Value.ToUpperInvariant();
        }
        return null;
    }

    private static Match AddressFromNode(string instance) => instance.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)
        ? BluetoothAddress().Match(instance) : Match.Empty;

    [GeneratedRegex(@"(?:DEV_|BLUETOOTHDEVICE_|&)([0-9A-F]{12})(?=_|\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BluetoothAddress();
    [GeneratedRegex(@"headphones|headset|earbuds|наушники|гарнитура|kopfhörer|écouteurs|auriculares", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeadphoneName();
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    private static extern int CM_Locate_DevNode(out uint node, string instance, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_IDW")]
    private static extern int CM_Get_Device_ID(uint node, System.Text.StringBuilder buffer, int length, uint flags);

    private static void RefreshWindowsBattery(Entry entry, DateTimeOffset now)
    {
        var value = ReadWindowsBattery(entry.Item.Id);
        if (entry.NativeBattery == value) return;
        entry.NativeBattery = value;
        entry.BatteryChanged = value.HasValue ? now : null;
    }

    private static int? ReadWindowsBattery(string instance)
    {
        if (CM_Locate_DevNode(out var node, instance, 0) != 0) return null;
        var bytes = new byte[1];
        uint size = 1;
        return CM_Get_DevNode_Property(node, BatteryProperty, out var type, bytes, ref size, 0) == 0 &&
            type == 3 && size == 1 && bytes[0] <= 100 ? bytes[0] : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct DevPropKey(Guid Format, uint Property);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern int CM_Get_DevNode_Property(uint node, in DevPropKey key, out uint type, [Out] byte[] data, ref uint size, uint flags);

    private static bool IsDeviceError(Exception e) => e is COMException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private void Stop()
    {
        generation++;
        reading = baseline = false;
        lifetime.Cancel();
        lifetime.Dispose();
        lifetime = new();
        settle.Stop();
        batteryTimer.Stop();
        foreach (var watcher in watchers.Values)
        {
            watcher.Added -= Added; watcher.Updated -= Updated; watcher.Removed -= Removed;
            watcher.EnumerationCompleted -= Ready; watcher.Stopped -= Ready;
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();
        }
        watchers.Clear();
        failures.Clear();
        audioState?.Dispose();
        audioState = null;
        enumerated.Clear();
        entries.Clear();
        sessions.Clear();
        Devices = [];
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Stop();
        lifetime.Dispose();
        Changed = null;
    }
}
