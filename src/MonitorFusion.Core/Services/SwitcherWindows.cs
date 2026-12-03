using System.Runtime.InteropServices;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>Which windows MonitorFusion's Alt+Tab lists.</summary>
public enum AltTabMode
{
    /// <summary>Windows' own Alt+Tab.</summary>
    Off,
    /// <summary>Only windows on the monitor with the mouse pointer; the switcher appears there.</summary>
    MouseMonitor,
    /// <summary>Only windows on the active window's monitor; the switcher appears there.</summary>
    ActiveMonitor,
    /// <summary>All windows; the switcher appears on the monitor with the mouse pointer.</summary>
    AllWindows,
}

/// <summary>A window the switcher can offer.</summary>
public sealed record SwitcherItem(IntPtr Handle, string Title, ScreenRect Rect, bool Minimized);

/// <summary>
/// Lists the windows Alt+Tab would show, most recently used first, and filters them to an
/// area of the screen (a monitor, or one part of a split monitor).
/// </summary>
public static class SwitcherWindows
{
    /// <summary>Alt+Tab-able windows in Z order (front to back), the way Windows' own switcher picks them.</summary>
    public static List<SwitcherItem> List(IntPtr exclude)
    {
        var result = new List<SwitcherItem>();
        IntPtr shell = GetShellWindow();
        EnumWindows((hwnd, _) =>
        {
            if (hwnd == exclude || hwnd == shell || !IsWindowVisible(hwnd)) return true;
            if (WindowPlacementHelper.IsCloaked(hwnd)) return true;   // other virtual desktops, suspended Store apps

            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
            if ((ex & WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
            if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero && (ex & WS_EX_APPWINDOW) == 0) return true;

            string title = WindowTools.Title(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            bool minimized = IsIconic(hwnd);
            ScreenRect rect;
            if (minimized)
            {
                // A minimized window belongs to the monitor it comes back on.
                var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
                if (!GetWindowPlacement(hwnd, ref wp)) return true;
                rect = new ScreenRect { Left = wp.rcNormalPosition.Left, Top = wp.rcNormalPosition.Top,
                                        Right = wp.rcNormalPosition.Right, Bottom = wp.rcNormalPosition.Bottom };
            }
            else if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out rect)) return true;

            result.Add(new SwitcherItem(hwnd, title, rect, minimized));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>The windows whose centre lies in <paramref name="area"/> (the area is null for "all windows").</summary>
    public static List<SwitcherItem> In(IEnumerable<SwitcherItem> items, ScreenRect? area)
        => area == null ? items.ToList()
            : items.Where(i => area.Contains(i.Rect.Left + i.Rect.Width / 2, i.Rect.Top + i.Rect.Height / 2)).ToList();

    /// <summary>
    /// The area a point belongs to: the split part that contains it when parts count as monitors
    /// and the monitor is split, otherwise the whole monitor.
    /// </summary>
    public static ScreenRect? AreaAt(int x, int y, IReadOnlyList<MonitorInfo> monitors, MonitorSplitSettings? split)
    {
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(x, y));
        if (monitor == null) return null;
        var parts = split is { Enabled: true } ? split.For(monitor)?.PartsIn(monitor.WorkArea) : null;
        if (parts == null || parts.Count < 2) return monitor.Bounds;

        // Parts cover the work area; stretch them over the taskbar so nothing falls between them.
        int index = MonitorSplit.PartAt(parts, x, y);
        var p = parts[index];
        return new ScreenRect
        {
            Left = index == 0 ? monitor.Bounds.Left : p.Left,
            Right = index == parts.Count - 1 ? monitor.Bounds.Right : p.Right,
            Top = monitor.Bounds.Top,
            Bottom = monitor.Bounds.Bottom,
        };
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMin, ptMax; public RECT rcNormalPosition; }

    private const int GWL_EXSTYLE = -20;
    private const uint GW_OWNER = 4;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
}
