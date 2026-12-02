using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Services;

/// <summary>
/// Positions MonitorFusion's own WPF windows (overlays, faders, zone taskbars) in
/// physical pixels. WPF's Left/Top/Width/Height are DIPs, and with Per-Monitor V2
/// awareness one DIP means a different number of pixels on each monitor, so monitor
/// bounds (physical pixels) must not be assigned to them directly.
/// </summary>
internal static class PhysicalPlacement
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint uFlags);

    private const uint SWP_NOZORDER   = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    /// <summary>Moves and sizes <paramref name="window"/> to a rectangle in physical pixels.</summary>
    public static void Place(Window window, int left, int top, int width, int height)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, SWP_NOZORDER | SWP_NOACTIVATE);
        // Crossing to a monitor with another DPI makes WPF apply the WM_DPICHANGED
        // suggested size (same DIPs, different pixels); the second call undoes that.
        SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public static void Place(Window window, ScreenRect rect)
        => Place(window, rect.Left, rect.Top, rect.Width, rect.Height);

    /// <summary>Pixels per DIP on <paramref name="monitor"/> (1.5 at 150% scaling).</summary>
    public static double Scale(MonitorInfo monitor)
        => monitor.DpiScale > 0 ? monitor.DpiScale / 100.0 : 1.0;
}
