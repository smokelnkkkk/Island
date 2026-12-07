using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Island.Platform;

namespace Island.UI;

internal sealed class ActivationWindow : Window
{
    private Display? placed;
    private readonly bool inspect;
    private double offset;
    private bool tracking;
    internal event Action? Entered, Departed, Invoked;
    internal void SignalEntry() => Entered?.Invoke();
    public ActivationWindow(bool inspect = false)
    {
        this.inspect = inspect;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(2, 0, 0, 0));
        ShowActivated = false;
        ShowInTaskbar = inspect;
        if (inspect) Title = "Island · Активация";
        Topmost = true;
        Width = 132;
        Height = 12;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var target = new WindowInteropHelper(this).Handle;
        var styles = Native.GetWindowLong(target, Native.GwlExStyle) | Native.ExNoActivate;
        Native.SetWindowLong(target, Native.GwlExStyle, inspect ? (styles | Native.ExAppWindow) & ~Native.ExToolWindow :
            (styles | Native.ExToolWindow) & ~Native.ExAppWindow);
        HwndSource.FromHwnd(target).AddHook(OnInput);
    }

    private IntPtr OnInput(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (message)
        {
            case Native.WmMouseActivate: handled = true; return new(Native.MaNoActivate);
            case 0x0200 when !tracking:
                var request = new MouseTrack { Size = Marshal.SizeOf<MouseTrack>(), Flags = 2, Window = hwnd };
                tracking = TrackMouseEvent(ref request);
                if (tracking) SignalEntry();
                break;
            case 0x02A3:
                tracking = false;
                Departed?.Invoke();
                break;
            case 0x0202:
                Invoked?.Invoke();
                break;
        }
        return IntPtr.Zero;
    }

    public void Place(Display? display, bool enabled, double topOffset = 0)
    {
        if (!enabled || display is null)
        {
            if (IsVisible) Hide();
            placed = null;
            tracking = false;
            return;
        }
        if (IsVisible && placed == display && offset == topOffset) return;
        placed = display;
        offset = topOffset;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var bounds = display.Bounds;
        var width = (int)Math.Round(132 * display.Scale);
        var height = (int)Math.Round(12 * display.Scale);
        void Move() => Native.SetWindowPos(hwnd, Native.Topmost, bounds.Left + (bounds.Width - width) / 2,
            bounds.Top + Math.Clamp((int)Math.Round((topOffset + 6) * display.Scale), 0, Math.Max(0, bounds.Height - height)),
            width, height, Native.NoActivate | Native.NoOwnerZOrder);
        if (!IsVisible) { Move(); Show(); }
        Move();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTrack { public int Size; public uint Flags; public IntPtr Window; public uint HoverTime; }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref MouseTrack request);
}
