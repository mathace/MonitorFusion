using System.Runtime.InteropServices;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Moves other applications' windows so that their <em>visible</em> frame lands on a target
/// rectangle. On Windows 10/11 GetWindowRect includes an invisible resize border (about
/// 7 px at 100%, more at higher DPI) on the left, right and bottom, so placing the raw
/// window rect on a zone leaves visible gaps between neighbouring windows.
/// All coordinates are physical pixels (the app is Per-Monitor V2 DPI aware).
/// </summary>
public static class WindowPlacementHelper
{
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute,
        out RECT pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute,
        out int pvAttribute, int cbAttribute);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private const int  DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int  DWMWA_CLOAKED  = 14;
    private const int  SW_RESTORE     = 9;
    private const uint SWP_NOZORDER   = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    /// <summary>
    /// Places <paramref name="hwnd"/> so its visible frame covers exactly the given rectangle.
    /// </summary>
    public static void MoveToVisibleRect(IntPtr hwnd, int left, int top, int width, int height)
    {
        if (hwnd == IntPtr.Zero) return;

        // SetWindowPos on a maximized window only changes its restore position.
        if (IsZoomed(hwnd))
            ShowWindow(hwnd, SW_RESTORE);

        Apply(hwnd, left, top, width, height);

        // If the move crossed into a monitor with a different DPI, the target app gets
        // WM_DPICHANGED and may resize itself, and its invisible border width changes.
        // Measuring again and re-applying settles it on the requested rectangle.
        Apply(hwnd, left, top, width, height);
    }

    private static void Apply(IntPtr hwnd, int left, int top, int width, int height)
    {
        var (bl, bt, br, bb) = GetInvisibleBorders(hwnd);
        SetWindowPos(hwnd, IntPtr.Zero,
            left - bl, top - bt, width + bl + br, height + bt + bb,
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>
    /// The window's visible frame in physical pixels (falls back to the raw window rect).
    /// </summary>
    public static bool TryGetVisibleRect(IntPtr hwnd, out ScreenRect rect)
    {
        rect = new ScreenRect();
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS,
                out RECT fr, Marshal.SizeOf<RECT>()) != 0)
        {
            if (!GetWindowRect(hwnd, out fr)) return false;
        }
        rect = new ScreenRect { Left = fr.Left, Top = fr.Top, Right = fr.Right, Bottom = fr.Bottom };
        return true;
    }

    /// <summary>
    /// True for windows DWM keeps hidden although they report as visible: windows on other
    /// virtual desktops and suspended UWP/Store app frames.
    /// </summary>
    public static bool IsCloaked(IntPtr hwnd)
        => DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0
           && cloaked != 0;

    /// <summary>
    /// Returns the invisible border thickness on each side (window rect minus DWM frame).
    /// Zero on any side where it cannot be measured.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom) GetInvisibleBorders(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var wr)) return (0, 0, 0, 0);
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS,
                out RECT fr, Marshal.SizeOf<RECT>()) != 0)
            return (0, 0, 0, 0);

        return (Math.Max(0, fr.Left - wr.Left),
                Math.Max(0, fr.Top - wr.Top),
                Math.Max(0, wr.Right - fr.Right),
                Math.Max(0, wr.Bottom - fr.Bottom));
    }
}
