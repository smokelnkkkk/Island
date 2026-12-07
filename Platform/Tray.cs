using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Island.Platform;

internal sealed class Tray : IDisposable
{
    private const int Message = Native.WmApp + 1;
    private const int IconId = 1;
    private readonly HwndSource source;
    private readonly uint explorerRestarted = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly IntPtr icon;
    private readonly bool ownsIcon;
    private bool disposed;
    private string? hotkey;
    private const int HubKey = 2;
    private bool hotkeyRegistered;
    private bool dragEscapeRegistered;

    public void SetHubDragEscape(bool active)
    {
        const int id = 4;
        if (active == dragEscapeRegistered) return;
        if (active) dragEscapeRegistered = RegisterHotKey(Handle, id, 0x4000, 0x1B);
        else { UnregisterHotKey(Handle, id); dragEscapeRegistered = false; }
    }

    public bool SetHubHotkey(string text)
    {
        text = text.Trim();
        if (hotkey == text) return hotkeyRegistered || text.Length == 0;
        uint modifiers = 0;
        int key = 0;
        if (text.Length != 0)
        {
            var parts = text.Split('+', StringSplitOptions.TrimEntries);
            if (parts.Length < 2) return false;
            foreach (var part in parts[..^1])
            {
                var flag = part.ToUpperInvariant() switch { "ALT" => 1u, "CTRL" => 2u, "SHIFT" => 4u, "WIN" => 8u, _ => 0u };
                if (flag == 0 || (modifiers & flag) != 0) return false;
                modifiers |= flag;
            }
            var end = parts[^1].ToUpperInvariant();
            if (end.Length == 1 && (char.IsAsciiLetterOrDigit(end[0]))) key = end[0];
            else if (end.StartsWith('F') && int.TryParse(end[1..], out var function) && function is >= 1 and <= 12) key = 0x6F + function;
            else return false;
        }
        if (text.Length == 0)
        {
            if (hotkeyRegistered) UnregisterHotKey(Handle, HubKey);
            hotkeyRegistered = false;
            hotkey = text;
            return true;
        }
        const int probe = 3;
        if (!RegisterHotKey(Handle, probe, modifiers | 0x4000, (uint)key)) return false;
        if (hotkeyRegistered) UnregisterHotKey(Handle, HubKey);
        UnregisterHotKey(Handle, probe);
        hotkeyRegistered = RegisterHotKey(Handle, HubKey, modifiers | 0x4000, (uint)key);
        hotkey = text;
        return hotkeyRegistered;
    }

    public Tray()
    {
        source = new HwndSource(new HwndSourceParameters("Island host")
        {
            WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = Native.ExToolWindow,
            Width = 1, Height = 1
        });
        source.AddHook(Receive);
        icon = ExtractApplicationIcon();
        ownsIcon = icon != IntPtr.Zero;
        if (!ownsIcon) icon = Native.LoadIcon(IntPtr.Zero, new IntPtr(32512));
        AddIcon();
    }

    public bool Paused { get; set; }
    public bool Registered { get; private set; }
    public IntPtr Handle => source.Handle;
    public event Action<int>? Command;
    public event Action? HubDragEscape;
    public event Action? DesktopChanged;
    public event Action<int>? PowerChanged;
    public event Action<int, IntPtr>? DeviceChanged;

    private static IntPtr ExtractApplicationIcon()
    {
        var path = Environment.ProcessPath;
        if (path is null) return IntPtr.Zero;
        var result = Native.ExtractIcon(IntPtr.Zero, path, 0);
        return result == new IntPtr(1) ? IntPtr.Zero : result;
    }

    private IconData Data() => new()
    {
        Size = Marshal.SizeOf<IconData>(), Window = source.Handle, Id = IconId, Flags = 7,
        Callback = Message, Icon = icon, Tip = "Island", Info = "", InfoTitle = ""
    };

    private void AddIcon()
    {
        var data = Data();
        data.Flags |= 0x80;
        Registered = Shell_NotifyIcon(0, ref data);
        if (Registered)
        {
            data.Version = 4;
            Shell_NotifyIcon(4, ref data);
        }
    }

    private IntPtr Receive(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt32() == HubKey) { handled = true; Command?.Invoke(7); return IntPtr.Zero; }
        if (message == 0x0312 && wParam.ToInt32() == 4)
        {
            handled = true;
            if (dragEscapeRegistered) HubDragEscape?.Invoke();
            return IntPtr.Zero;
        }
        if ((uint)message == explorerRestarted) AddIcon();
        if (message == Native.WmPowerBroadcast) PowerChanged?.Invoke(wParam.ToInt32());
        if (message == 0x219) DeviceChanged?.Invoke(wParam.ToInt32(), lParam);
        if (message is Native.WmDisplayChange or Native.WmSettingChange ||
            (message == Native.WmPowerBroadcast && wParam.ToInt32() is 0x7 or 0x12)) DesktopChanged?.Invoke();
        if (message != Message) return IntPtr.Zero;
        handled = true;
        var mouseMessage = (int)(lParam.ToInt64() & 0xffff);
        if (mouseMessage is 0x7b or 0x205) OpenMenu();
        else if (mouseMessage is 0x203 or 0x400 or 0x401) Command?.Invoke(1);
        return IntPtr.Zero;
    }

    private void OpenMenu()
    {
        if (!Native.GetCursorPos(out var cursor)) return;
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            AppendMenu(menu, 0, 1, "Настройки Island");
            AppendMenu(menu, 0, 2, "Режим разработчика");
            AppendMenu(menu, 0, 6, "Таймер и секундомер");
            AppendMenu(menu, 0, 7, "Открыть островок");
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, Paused ? 3u : 0u, 3, "Временно отключить островок");
            AppendMenu(menu, Paused ? 0u : 3u, 4, "Включить островок");
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, 0, 5, "Выйти из Island");
            Native.SetForegroundWindow(source.Handle);
            var command = TrackPopupMenu(menu, 0x102, cursor.X, cursor.Y, 0, source.Handle, IntPtr.Zero);
            PostMessage(source.Handle, 0, IntPtr.Zero, IntPtr.Zero);
            if (command != 0) source.Dispatcher.BeginInvoke(() => Command?.Invoke(command));
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        SetHubDragEscape(false);
        if (hotkeyRegistered) UnregisterHotKey(Handle, HubKey);
        var data = Data();
        Shell_NotifyIcon(2, ref data);
        source.Dispose();
        if (ownsIcon) Native.DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public IntPtr Window;
        public int Id, Flags, Callback;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int message, ref IconData data);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, uint id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr owner, IntPtr rect);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}

internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return StringComparer.OrdinalIgnoreCase.Equals(key?.GetValue("Island") as string, Command);
    }

    public static void Set(bool enabled)
    {
        using (var current = Registry.CurrentUser.OpenSubKey(RunKey))
        {
            var matches = StringComparer.OrdinalIgnoreCase.Equals(current?.GetValue("Island") as string, Command);
            if (enabled == matches) return;
        }
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue("Island", Command);
        else key.DeleteValue("Island", false);
    }

    private static string Command => $"\"{Environment.ProcessPath}\" --startup";
}
