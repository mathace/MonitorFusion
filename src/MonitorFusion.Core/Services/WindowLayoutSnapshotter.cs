using System.Runtime.InteropServices;
using System.Text;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Where every top-level window was, for one display topology.
/// Window handles stay valid while the app runs, including while a monitor is asleep or
/// unplugged, so restoring by handle puts exactly the same windows back.
/// </summary>
public sealed class LayoutSnapshot
{
    public string Topology { get; init; } = string.Empty;
    public DateTime TakenAt { get; init; } = DateTime.Now;
    public List<WindowSnapshot> Windows { get; init; } = new();
}

public sealed class WindowSnapshot
{
    public IntPtr Handle { get; init; }
    public uint ProcessId { get; init; }
    public string Title { get; init; } = string.Empty;

    /// <summary>Visible frame in physical pixels (for normal windows).</summary>
    public ScreenRect Visible { get; init; } = new();

    /// <summary>SW_SHOWNORMAL / SW_SHOWMINIMIZED / SW_SHOWMAXIMIZED.</summary>
    public int ShowCmd { get; init; }

    /// <summary>Restore (normal) rectangle from GetWindowPlacement, workspace coordinates.</summary>
    public ScreenRect NormalPosition { get; init; } = new();

    internal WindowLayoutSnapshotter.WINDOWPLACEMENT Placement { get; init; }
}

public sealed record RestoreResult(int Restored, int Unchanged, int Gone);

/// <summary>
/// Captures and restores the positions of all normal application windows.
/// All coordinates are physical pixels (the app is Per-Monitor V2 DPI aware).
/// </summary>
public static class WindowLayoutSnapshotter
{
    #region Win32

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    private const uint GW_OWNER = 4;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    public const int SW_SHOWNORMAL = 1;
    public const int SW_SHOWMINIMIZED = 2;
    public const int SW_SHOWMAXIMIZED = 3;
    private const int SW_SHOWMINNOACTIVE = 7;
    private const int SW_RESTORE = 9;

    #endregion

    // Shell surfaces that must never be moved.
    private static readonly HashSet<string> ExcludedClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
    };

    /// <summary>
    /// Identifies a display arrangement: which monitors (by stable ID) at which bounds.
    /// The same physical setup in the same mode always yields the same string.
    /// </summary>
    public static string TopologyOf(IEnumerable<MonitorInfo> monitors)
        => string.Join(";", monitors
            .Select(m => $"{MonitorKey.For(m)}@{m.Bounds.Left},{m.Bounds.Top},{m.Bounds.Width}x{m.Bounds.Height}")
            .OrderBy(s => s, StringComparer.Ordinal));

    /// <summary>Captures all normal application windows. Windows of <paramref name="excludeProcessId"/> are skipped.</summary>
    public static LayoutSnapshot Capture(IEnumerable<MonitorInfo> monitors, uint excludeProcessId)
    {
        var windows = new List<WindowSnapshot>();
        EnumWindows((hwnd, _) =>
        {
            var snap = TryCaptureWindow(hwnd, excludeProcessId);
            if (snap != null) windows.Add(snap);
            return true;
        }, IntPtr.Zero);

        return new LayoutSnapshot { Topology = TopologyOf(monitors), Windows = windows };
    }

    private static WindowSnapshot? TryCaptureWindow(IntPtr hwnd, uint excludeProcessId)
    {
        if (!IsWindowVisible(hwnd) || WindowPlacementHelper.IsCloaked(hwnd)) return null;
        if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return null;   // dialogs, popups follow their owner app

        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return null;
        if ((ex & WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return null;

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == excludeProcessId) return null;

        var cls = new StringBuilder(256);
        GetClassName(hwnd, cls, cls.Capacity);
        if (ExcludedClasses.Contains(cls.ToString())) return null;

        var title = new StringBuilder(256);
        if (GetWindowText(hwnd, title, title.Capacity) == 0) return null;

        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp)) return null;
        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var visible)) return null;

        int showCmd = IsIconic(hwnd) ? SW_SHOWMINIMIZED : IsZoomed(hwnd) ? SW_SHOWMAXIMIZED : SW_SHOWNORMAL;

        return new WindowSnapshot
        {
            Handle = hwnd,
            ProcessId = pid,
            Title = title.ToString(),
            Visible = visible,
            ShowCmd = showCmd,
            NormalPosition = ToScreenRect(wp.rcNormalPosition),
            Placement = wp,
        };
    }

    /// <summary>
    /// Puts every window from <paramref name="snapshot"/> that still exists back where it was.
    /// Windows already in place are not touched; windows opened since are left alone.
    /// </summary>
    public static RestoreResult Restore(LayoutSnapshot snapshot, Action<string>? log = null)
    {
        int restored = 0, unchanged = 0, gone = 0;

        foreach (var saved in snapshot.Windows)
        {
            // Handles can be reused after a window closes, so the owning process must match too.
            if (!IsWindow(saved.Handle)) { gone++; continue; }
            GetWindowThreadProcessId(saved.Handle, out uint pid);
            if (pid != saved.ProcessId) { gone++; continue; }

            if (IsInPlace(saved)) { unchanged++; continue; }

            try
            {
                RestoreWindow(saved);
                restored++;
                log?.Invoke($"restored '{Shorten(saved.Title)}' to {Describe(saved)}");
            }
            catch (Exception ex)
            {
                log?.Invoke($"failed '{Shorten(saved.Title)}': {ex.Message}");
            }
        }

        return new RestoreResult(restored, unchanged, gone);
    }

    private static bool IsInPlace(WindowSnapshot saved)
    {
        int state = IsIconic(saved.Handle) ? SW_SHOWMINIMIZED : IsZoomed(saved.Handle) ? SW_SHOWMAXIMIZED : SW_SHOWNORMAL;
        if (state != saved.ShowCmd) return false;

        if (saved.ShowCmd == SW_SHOWNORMAL)
            return WindowPlacementHelper.TryGetVisibleRect(saved.Handle, out var now) && SameRect(now, saved.Visible);

        // Maximized / minimized: compare the restore rectangle.
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        return GetWindowPlacement(saved.Handle, ref wp) && SameRect(ToScreenRect(wp.rcNormalPosition), saved.NormalPosition);
    }

    private static void RestoreWindow(WindowSnapshot saved)
    {
        if (saved.ShowCmd == SW_SHOWNORMAL)
        {
            if (IsIconic(saved.Handle)) ShowWindow(saved.Handle, SW_RESTORE);
            // Restores a maximized window first and settles DPI changes between monitors.
            WindowPlacementHelper.MoveToVisibleRect(saved.Handle,
                saved.Visible.Left, saved.Visible.Top, saved.Visible.Width, saved.Visible.Height);
            return;
        }

        // Maximized or minimized: put the saved placement back. A maximized window is
        // maximized on the monitor that contains its restore rectangle. Applied twice
        // because moving to a monitor with another DPI makes the app resize itself.
        var wp = saved.Placement;
        wp.length = Marshal.SizeOf<WINDOWPLACEMENT>();
        wp.flags = 0;
        wp.showCmd = saved.ShowCmd == SW_SHOWMINIMIZED ? SW_SHOWMINNOACTIVE : SW_SHOWMAXIMIZED;
        if (IsZoomed(saved.Handle) && saved.ShowCmd == SW_SHOWMAXIMIZED)
        {
            // Maximized on the wrong monitor: un-maximize first, or the placement only
            // updates the restore rectangle and the window stays where it is.
            ShowWindow(saved.Handle, SW_RESTORE);
        }
        SetWindowPlacement(saved.Handle, ref wp);
        SetWindowPlacement(saved.Handle, ref wp);
    }

    private static bool SameRect(ScreenRect a, ScreenRect b, int tolerance = 2)
        => Math.Abs(a.Left - b.Left) <= tolerance && Math.Abs(a.Top - b.Top) <= tolerance
        && Math.Abs(a.Right - b.Right) <= tolerance && Math.Abs(a.Bottom - b.Bottom) <= tolerance;

    private static ScreenRect ToScreenRect(RECT r)
        => new() { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };

    private static string Describe(WindowSnapshot s) => s.ShowCmd switch
    {
        SW_SHOWMAXIMIZED => $"maximized (restore rect {s.NormalPosition})",
        SW_SHOWMINIMIZED => $"minimized (restore rect {s.NormalPosition})",
        _ => s.Visible.ToString(),
    };

    private static string Shorten(string s) => s.Length <= 60 ? s : s[..57] + "...";
}
