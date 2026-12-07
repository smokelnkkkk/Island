using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Island.Platform;

internal static class Native
{
    public const int GwlExStyle = -20;
    public const int ExNoActivate = 0x08000000, ExToolWindow = 0x80, ExAppWindow = 0x40000;
    public const uint NoActivate = 0x10, NoOwnerZOrder = 0x200;
    public const int WmNcHitTest = 0x84, WmMouseActivate = 0x21, WmDisplayChange = 0x7e, WmSettingChange = 0x1a,
        WmPowerBroadcast = 0x218, WmContextMenu = 0x7b, WmApp = 0x8000;
    public const int HtTransparent = -1, MaNoActivate = 3;
    public static readonly IntPtr Topmost = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly bool Covers(Rect other, int tolerance = 0) => Left <= other.Left + tolerance &&
            Top <= other.Top + tolerance && Right >= other.Right - tolerance && Bottom >= other.Bottom - tolerance;
    }

    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MonitorInfo
    {
        public int Size;
        public Rect Bounds, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    public delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    public delegate void WinEventCallback(IntPtr hook, uint type, IntPtr hwnd, int objectId, int child, uint thread, uint ms);

    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int maximum);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module,
        WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern IntPtr LoadIcon(IntPtr instance, IntPtr resource);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadImage(IntPtr instance, IntPtr name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr ExtractIcon(IntPtr instance, string file, uint index);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
}

internal sealed record Display(IntPtr Handle, string Id, Native.Rect Bounds, double Scale, bool Primary)
{
    public string Label => $"{Id.Replace(@"\\.\DISPLAY", "Экран ")} · {Bounds.Width} × {Bounds.Height}" + (Primary ? " · основной" : "");
}

internal sealed class DesktopSignals : IDisposable
{
    private readonly System.Windows.Threading.Dispatcher dispatcher;
    private readonly Native.WinEventCallback callback;
    private readonly IntPtr foreground, location;
    private IntPtr foregroundWindow;
    private bool scheduled, disposed;

    public DesktopSignals(System.Windows.Threading.Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        callback = OnEvent;
        foregroundWindow = Native.GetForegroundWindow();
        foreground = Native.SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0x2);
        location = Native.SetWinEventHook(0x800b, 0x800b, IntPtr.Zero, callback, 0, 0, 0x2);
    }

    public event Action? Changed;

    private void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int objectId, int child, uint thread, uint ms)
    {
        if (type == 3) foregroundWindow = hwnd;
        if (hwnd != foregroundWindow || (type != 3 && (objectId != 0 || child != 0)) || scheduled || disposed) return;
        scheduled = true;
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            scheduled = false;
            if (!disposed) Changed?.Invoke();
        });
    }

    public static IReadOnlyList<Display> Displays()
    {
        var displays = new List<Display>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new Native.MonitorInfo { Size = Marshal.SizeOf<Native.MonitorInfo>(), Device = "" };
            if (!Native.GetMonitorInfo(handle, ref info)) return true;
            var dpi = Native.GetDpiForMonitor(handle, 0, out var x, out _) == 0 ? x : 96;
            displays.Add(new(handle, info.Device, info.Bounds, dpi / 96.0, (info.Flags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return displays.OrderByDescending(x => x.Primary).ThenBy(x => x.Id).ToArray();
    }

    public static bool IsFullscreen(Display display)
    {
        var window = Native.GetForegroundWindow();
        if (window == IntPtr.Zero || window == Native.GetShellWindow() || window == Native.GetDesktopWindow() ||
            Native.IsIconic(window) || !Native.IsWindowVisible(window) || Native.MonitorFromWindow(window, 0) != display.Handle) return false;
        Native.GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId) return false;
        if (Native.IsZoomed(window) && (Native.GetWindowLong(window, -16) & 0x00c00000) == 0x00c00000) return false;
        var cls = new System.Text.StringBuilder(80);
        Native.GetClassName(window, cls, cls.Capacity);
        if (cls.ToString() is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        return (Native.DwmGetWindowAttribute(window, 9, out var frame, Marshal.SizeOf<Native.Rect>()) == 0 ||
            Native.GetWindowRect(window, out frame)) && frame.Covers(display.Bounds, 2);
    }

    public void Dispose()
    {
        disposed = true;
        if (foreground != IntPtr.Zero) Native.UnhookWinEvent(foreground);
        if (location != IntPtr.Zero) Native.UnhookWinEvent(location);
    }
}
