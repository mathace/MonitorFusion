using System.Diagnostics;
using System.Runtime.InteropServices;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Makes the parts of a split monitor behave like separate screens: when a window is
/// maximized on a split monitor (maximize button, title-bar double-click, Win+Up, or an app
/// that opens maximized), it is moved into the part it is in instead of covering the whole
/// monitor. Maximizing it again puts it back where it was before; holding Shift while
/// maximizing fills the whole monitor as usual.
///
/// Works from outside other processes (an out-of-context WinEvent hook, no DLL injection),
/// so the full-size maximized window can be visible for a frame before it moves. Windows
/// without a caption or sizing border (borderless games and full-screen video) are left
/// alone, as are windows of elevated apps, which Windows does not let a normal app move.
///
/// Start it on a thread with a message loop (the WPF UI thread): hook callbacks arrive there.
/// </summary>
public sealed class SplitMaximizeService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private readonly Func<MonitorSplitSettings> _loadSettings;
    private readonly int _ownProcessId = Environment.ProcessId;

    private WinEventDelegate? _callback;   // kept alive while the hooks exist
    private IntPtr _locationHook, _destroyHook;

    private List<(MonitorInfo Monitor, List<ScreenRect> Parts)> _monitors = new();
    private bool _enabled;
    private long _lastReload;

    /// <summary>Maximized windows that are deliberately left full size, with the monitor (<see cref="MonitorKey.For"/>) they are on.</summary>
    private readonly Dictionary<IntPtr, string> _leftMaximized = new();

    /// <summary>Windows this service has put into a part.</summary>
    private readonly Dictionary<IntPtr, PartState> _inPart = new();

    private sealed record PartState(WINDOWPLACEMENT Before, ScreenRect Part, long PlacedAt);

    public SplitMaximizeService(MonitorDetectionService monitorService, Func<MonitorSplitSettings> loadSettings)
    {
        _monitorService = monitorService;
        _loadSettings = loadSettings;
    }

    public bool IsRunning => _locationHook != IntPtr.Zero;

    /// <summary>Optional: only windows it returns true for are handled (used by tests to leave other windows alone).</summary>
    public Func<IntPtr, bool>? WindowFilter { get; set; }

    /// <summary>Hooks window moves and remembers which windows are already maximized (those keep their size).</summary>
    public void Start()
    {
        if (IsRunning) return;
        Reload();

        _callback = OnWinEvent;
        _locationHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _destroyHook = SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_DESTROY,
            IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        // Windows that were maximized before the split was turned on keep filling their monitor
        // until they are maximized again.
        EnumWindows((hwnd, lParam) =>
        {
            if (IsWindowVisible(hwnd) && IsZoomed(hwnd) && TryGetMonitorOf(hwnd, out var m, out _))
                _leftMaximized[hwnd] = MonitorKey.For(m);
            return true;
        }, IntPtr.Zero);
    }

    public void Stop()
    {
        if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
        if (_destroyHook != IntPtr.Zero) UnhookWinEvent(_destroyHook);
        _locationHook = _destroyHook = IntPtr.Zero;
        _leftMaximized.Clear();
        _inPart.Clear();
    }

    public void Dispose() => Stop();

    /// <summary>Re-reads the splits and the monitor layout (call after a settings or display change).</summary>
    public void Reload()
    {
        _lastReload = Environment.TickCount64;
        var settings = _loadSettings();
        _enabled = settings.Enabled;
        var list = new List<(MonitorInfo, List<ScreenRect>)>();
        foreach (var monitor in _monitorService.GetAllMonitors())
        {
            var split = settings.For(monitor);
            list.Add((monitor, split?.PartsIn(monitor.WorkArea) ?? new List<ScreenRect>()));
        }
        _monitors = list;
    }

    // ── Event handling ──────────────────────────────────────────────────────

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild,
        uint eventThread, uint eventTime)
    {
        if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0) return;

        if (eventType == EVENT_OBJECT_DESTROY)
        {
            _leftMaximized.Remove(hwnd);
            _inPart.Remove(hwnd);
            return;
        }

        try { OnLocationChanged(hwnd); }
        catch (Exception ex) { Debug.WriteLine($"[Split] {ex.Message}"); }
    }

    private void OnLocationChanged(IntPtr hwnd)
    {
        if (!IsZoomed(hwnd))
        {
            _leftMaximized.Remove(hwnd);
            ForgetIfMovedOutOfPart(hwnd);
            return;
        }

        if (GetAncestor(hwnd, GA_ROOT) != hwnd || !IsWindowVisible(hwnd)) return;
        if (WindowFilter != null && !WindowFilter(hwnd)) return;
        if (!TryGetMonitorOf(hwnd, out var monitor, out var parts)) return;
        string monitorKey = MonitorKey.For(monitor);

        // Still maximized on the monitor where it was left full size: nothing to do. A window
        // that was moved to another monitor while maximized is looked at again.
        if (_leftMaximized.TryGetValue(hwnd, out var leftOn) && leftOn == monitorKey) return;
        _leftMaximized.Remove(hwnd);

        if (!_enabled)
        {
            _inPart.Remove(hwnd);
            _leftMaximized[hwnd] = monitorKey;
            return;
        }

        // Maximizing a window that sits in a part toggles it back to where it was before.
        if (_inPart.Remove(hwnd, out var state))
        {
            if (!SameRect(ToScreen(state.Before.rcNormalPosition, hwnd), state.Part, 8) &&
                RestorePlacement(hwnd, state.Before))
                return;
            // It was already exactly in the part before, so this time it really maximizes.
        }
        else if (parts.Count >= 2 && !IsShiftDown() && IsOrdinaryWindow(hwnd) && MoveIntoPart(hwnd, parts))
        {
            return;
        }

        _leftMaximized[hwnd] = monitorKey;
    }

    /// <summary>Restores <paramref name="hwnd"/> straight into the part it belongs to.</summary>
    private bool MoveIntoPart(IntPtr hwnd, List<ScreenRect> parts)
    {
        var before = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref before)) return false;

        // The part the window was in before it was maximized; the nearest one if it came from
        // another monitor.
        var normal = ToScreen(before.rcNormalPosition, hwnd);
        int index = MonitorSplit.PartAt(parts,
            normal.Left + normal.Width / 2, normal.Top + Math.Min(normal.Height / 2, 40));
        var part = parts[index];

        // Leave the maximized state for the part directly, without first animating back to
        // the old restore size, then line the visible frame up with the part.
        var target = before;
        target.flags = 0;
        target.showCmd = SW_SHOWNOACTIVATE;
        target.rcNormalPosition = ToWorkspace(part, hwnd);
        if (!SetWindowPlacement(hwnd, ref target) || IsZoomed(hwnd))
            return false;   // e.g. an elevated window

        WindowPlacementHelper.MoveToVisibleRect(hwnd, part.Left, part.Top, part.Width, part.Height);
        _inPart[hwnd] = new PartState(before, part, Environment.TickCount64);
        return true;
    }

    private static bool RestorePlacement(IntPtr hwnd, WINDOWPLACEMENT before)
    {
        before.flags = 0;
        before.showCmd = SW_SHOWNOACTIVATE;
        return SetWindowPlacement(hwnd, ref before) && !IsZoomed(hwnd);
    }

    /// <summary>A window in a part that the user has moved or resized is an ordinary window again.</summary>
    private void ForgetIfMovedOutOfPart(IntPtr hwnd)
    {
        if (!_inPart.TryGetValue(hwnd, out var state)) return;
        if (IsIconic(hwnd)) return;                                       // minimized: still belongs to the part
        if (Environment.TickCount64 - state.PlacedAt < 750) return;       // our own move is still settling
        if (WindowPlacementHelper.TryGetVisibleRect(hwnd, out var now) && !SameRect(now, state.Part, 4))
            _inPart.Remove(hwnd);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// The monitor a maximized window fills. Its visible frame matches that monitor's work
    /// area; when it does not, the monitor layout has changed (a resolution switch, a monitor
    /// waking up) and is read again before giving up.
    /// </summary>
    private bool TryGetMonitorOf(IntPtr hwnd, out MonitorInfo monitor, out List<ScreenRect> parts)
    {
        monitor = null!;
        parts = null!;
        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var r)) return false;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            int cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2;
            foreach (var (m, p) in _monitors)
            {
                if (!m.Bounds.Contains(cx, cy)) continue;
                if (!IsZoomed(hwnd) || SameRect(r, m.WorkArea, 16))
                {
                    monitor = m;
                    parts = p;
                    return true;
                }
                break;
            }
            // Re-read at most every two seconds, so one odd window cannot keep the app busy.
            if (attempt > 0 || Environment.TickCount64 - _lastReload < 2000) break;
            Reload();
        }
        return false;
    }

    /// <summary>
    /// Normal application windows only: they need a title bar or a sizing border, so borderless
    /// full-screen games and video players are never squeezed into a part.
    /// </summary>
    private bool IsOrdinaryWindow(IntPtr hwnd)
    {
        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if ((exStyle & WS_EX_TOOLWINDOW) != 0) return false;
        if ((style & WS_CAPTION) != WS_CAPTION && (style & WS_THICKFRAME) == 0) return false;
        if (WindowPlacementHelper.IsCloaked(hwnd)) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid != _ownProcessId;
    }

    private static bool IsShiftDown() => (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

    private static bool SameRect(ScreenRect a, ScreenRect b, int tolerance = 0)
        => Math.Abs(a.Left - b.Left) <= tolerance && Math.Abs(a.Top - b.Top) <= tolerance &&
           Math.Abs(a.Right - b.Right) <= tolerance && Math.Abs(a.Bottom - b.Bottom) <= tolerance;

    /// <summary>
    /// GetWindowPlacement uses workspace coordinates (relative to the primary monitor's work
    /// area) for windows without WS_EX_TOOLWINDOW; these convert to and from screen coordinates.
    /// </summary>
    private ScreenRect ToScreen(RECT r, IntPtr hwnd)
    {
        var (dx, dy) = WorkspaceOffset(hwnd);
        return new ScreenRect { Left = r.Left + dx, Top = r.Top + dy, Right = r.Right + dx, Bottom = r.Bottom + dy };
    }

    private RECT ToWorkspace(ScreenRect r, IntPtr hwnd)
    {
        var (dx, dy) = WorkspaceOffset(hwnd);
        return new RECT { Left = r.Left - dx, Top = r.Top - dy, Right = r.Right - dx, Bottom = r.Bottom - dy };
    }

    private (int, int) WorkspaceOffset(IntPtr hwnd)
    {
        if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return (0, 0);
        var primary = _monitors.Select(m => m.Monitor).FirstOrDefault(m => m.IsPrimary);
        return primary == null ? (0, 0)
            : (primary.WorkArea.Left - primary.Bounds.Left, primary.WorkArea.Top - primary.Bounds.Top);
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod,
        WinEventDelegate callback, uint idProcess, uint idThread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT wp);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    private const uint EVENT_OBJECT_DESTROY = 0x8001;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int OBJID_WINDOW = 0;
    private const uint GA_ROOT = 2;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000;
    private const long WS_THICKFRAME = 0x00040000;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const int SW_SHOWNOACTIVATE = 4;
    private const int VK_SHIFT = 0x10;
}
