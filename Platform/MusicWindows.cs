using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Island.Core;

namespace Island.Platform;

internal sealed class MusicWindows : IDisposable
{
    private static readonly string[] BrowserNames = ["chrome", "msedge", "microsoftedge", "firefox", "brave", "opera", "vivaldi", "chromium", "waterfox", "librewolf", "yandex", "arc.exe", "zen.exe", "torbrowser", "browser.exe", "thebrowsercompany", "duckduckgo", "floorp", "palemoon"];
    private readonly DispatcherTimer debounce;
    private readonly Native.WinEventCallback callback;
    private readonly List<IntPtr> hooks = [];
    private (string? Source, Display? Display, MusicWindowMode Mode) target;
    private bool hidden, busy, pending, disposed;

    public MusicWindows(Dispatcher dispatcher)
    {
        debounce = new(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(160) };
        debounce.Tick += (_, _) => { debounce.Stop(); _ = Evaluate(); };
        callback = OnEvent;
    }

    public event Action<bool>? Changed;

    public void SetTarget(string? source, Display? display, MusicWindowMode mode)
    {
        if (string.IsNullOrWhiteSpace(source) || Browser(source)) source = null;
        if (mode == MusicWindowMode.Off) { source = null; display = null; }
        if (target == (source, display, mode)) return;
        var sourceChanged = target.Source != source;
        target = (source, display, mode);
        if (source is null || display is null)
        {
            debounce.Stop();
            Unhook();
            Report(false);
            return;
        }
        if (hooks.Count == 0)
        {
            Hook(3, 3);                                    // Foreground
            Hook(0x16, 0x17);                              // Minimize and restore
            Hook(0x8001, 0x8004);                          // Destroy, show, hide and reorder
            Hook(0x800b, 0x800b);                          // Move and resize
            Hook(0x8017, 0x8018);                          // Cloak and uncloak
            Hook(0x20, 0x20);                              // Virtual desktop switch
        }
        if (sourceChanged) Report(false);
        debounce.Stop();
        Schedule();
    }

    private void Hook(uint first, uint last)
    {
        var hook = Native.SetWinEventHook(first, last, IntPtr.Zero, callback, 0, 0, 0);
        if (hook != IntPtr.Zero) hooks.Add(hook);
    }

    private void OnEvent(IntPtr hook, uint type, IntPtr window, int objectId, int child, uint thread, uint ms)
    {
        if (objectId != 0 || child != 0) return;
        if (type is not (3 or 0x20) && window != IntPtr.Zero && GetAncestor(window, 2) != window && type != 0x8001) return;
        Native.GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId && (Native.GetWindowLong(window, Native.GwlExStyle) & Native.ExNoActivate) != 0) return;
        debounce.Stop();
        Schedule();
    }

    private void Schedule()
    {
        if (!disposed && !debounce.IsEnabled) debounce.Start();
    }

    private async Task Evaluate()
    {
        if (disposed || target.Source is null || target.Display is null) return;
        if (busy) { pending = true; return; }
        var snapshot = target;
        busy = true;
        try
        {
            var answer = await Task.Run(() => IsVisible(snapshot.Source!, snapshot.Display!, snapshot.Mode));
            if (!disposed && target == snapshot) Report(answer);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException) { if (target == snapshot) Report(false); }
        finally
        {
            busy = false;
            if (pending) { pending = false; Schedule(); }
        }
    }

    internal static bool IsVisible(string source, Display display, MusicWindowMode mode)
    {
        if (Browser(source) || mode == MusicWindowMode.Off) return false;
        var foreground = GetAncestor(Native.GetForegroundWindow(), 2);
        if (mode == MusicWindowMode.Foreground)
            return VisibleRectangle(foreground, display.Bounds) is not null && Matches(foreground, source);

        var above = new List<Native.Rect>();
        var found = false;
        EnumWindows((window, _) =>
        {
            if (VisibleRectangle(window, display.Bounds) is not { } rect) return true;
            Native.GetWindowThreadProcessId(window, out var pid);
            if (pid == Environment.ProcessId && (Native.GetWindowLong(window, Native.GwlExStyle) & Native.ExNoActivate) != 0) return true;
            if (Matches(window, source) && HasVisibleArea(rect, above)) { found = true; return false; }
            above.Add(rect);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    internal static bool HasVisibleArea(Native.Rect rect, IEnumerable<Native.Rect> covers)
    {
        const int minimum = 24;
        var remaining = new List<Native.Rect> { rect };
        foreach (var cover in covers)
        {
            var pieces = new List<Native.Rect>();
            foreach (var part in remaining)
            {
                var cut = Intersect(part, cover);
                if (cut.Width <= 0 || cut.Height <= 0) { pieces.Add(part); continue; }
                Add(part.Left, part.Top, part.Right, cut.Top);
                Add(part.Left, cut.Bottom, part.Right, part.Bottom);
                Add(part.Left, cut.Top, cut.Left, cut.Bottom);
                Add(cut.Right, cut.Top, part.Right, cut.Bottom);
            }
            if (pieces.Count is 0 or > 256) return false;
            remaining = pieces;
            void Add(int l, int t, int r, int b) { if (r > l && b > t) pieces.Add(new() { Left = l, Top = t, Right = r, Bottom = b }); }
        }
        return remaining.Any(p => p.Width >= minimum && p.Height >= minimum);
    }

    private static Native.Rect? VisibleRectangle(IntPtr window, Native.Rect monitor)
    {
        if (window == IntPtr.Zero || !Native.IsWindowVisible(window) || Native.IsIconic(window) ||
            DwmGetWindowAttribute(window, 14, out var cloak, 4) != 0 || cloak != 0 ||
            window == Native.GetShellWindow() || window == Native.GetDesktopWindow()) return null;
        var cls = new StringBuilder(40);
        Native.GetClassName(window, cls, cls.Capacity);
        if (cls.ToString() is "WorkerW" or "Progman") return null;
        if (Native.DwmGetWindowAttribute(window, 9, out var frame, 16) != 0 && !Native.GetWindowRect(window, out frame)) return null;
        var visible = Intersect(frame, monitor);
        return visible.Width > 0 && visible.Height > 0 ? visible : null;
    }

    private static Native.Rect Intersect(Native.Rect a, Native.Rect b) => new()
    {
        Left = Math.Max(a.Left, b.Left), Top = Math.Max(a.Top, b.Top), Right = Math.Min(a.Right, b.Right), Bottom = Math.Min(a.Bottom, b.Bottom)
    };

    private static bool Matches(IntPtr window, string source)
    {
        Native.GetWindowThreadProcessId(window, out var pid);
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return false;
        try
        {
            var path = new StringBuilder(1024);
            var length = (uint)path.Capacity;
            if (!QueryFullProcessImageName(process, 0, path, ref length)) return false;
            var image = path.ToString();
            if (Browser(Path.GetFileName(image))) return false;
            if (Path.IsPathFullyQualified(source)) return string.Equals(source, image, StringComparison.OrdinalIgnoreCase);
            if (source.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return string.Equals(source, Path.GetFileName(image), StringComparison.OrdinalIgnoreCase);
            var size = 0u;
            if (GetApplicationUserModelId(process, ref size, null) == 122 && size < 1024)
            {
                var model = new StringBuilder((int)size);
                if (GetApplicationUserModelId(process, ref size, model) == 0 && string.Equals(source, model.ToString(), StringComparison.OrdinalIgnoreCase)) return true;
            }
            return WindowModelMatches(window, source);
        }
        finally { CloseHandle(process); }
    }

    internal static bool Browser(string id) => BrowserNames.Any(name => id.Contains(name, StringComparison.OrdinalIgnoreCase));

    private static readonly PropertyKey ModelId = new(new Guid("9f4c2855-9f79-4b39-a8d0-e1d42de1d5f3"), 5);
    private static bool WindowModelMatches(IntPtr window, string source)
    {
        if (SHGetPropertyStoreForWindow(window, typeof(IPropertyStore).GUID, out var store) < 0 || store is null) return false;
        try
        {
            if (store.GetValue(ModelId, out var value) < 0) return false;
            try { return value.Type == 31 && string.Equals(source, Marshal.PtrToStringUni(value.Text), StringComparison.OrdinalIgnoreCase); }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private void Report(bool value) { if (hidden != value) { hidden = value; Changed?.Invoke(value); } }
    private void Unhook() { foreach (var hook in hooks) Native.UnhookWinEvent(hook); hooks.Clear(); }
    public void Dispose() { disposed = true; debounce.Stop(); Unhook(); }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct PropertyKey(Guid Format, uint Id);
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Text; }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out Variant value);
    }
    private delegate bool EnumCallback(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out uint value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder? name);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr window, in Guid id, out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);
}
