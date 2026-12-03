using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Handles window movement, snapping, and position management across monitors.
/// This is the core of Phase 3 functionality.
/// </summary>
public class WindowManagementService
{
    private readonly MonitorDetectionService _monitorService;

    public WindowManagementService(MonitorDetectionService monitorService)
    {
        _monitorService = monitorService;
    }

    #region Win32 P/Invoke

    [DllImport("user32.dll")]
    private static extern void mouse_event(int dwFlags, int dx, int dy, int dwData, IntPtr dwExtraInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private static string GetExecutablePathRobust(uint processId)
    {
        IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (hProcess != IntPtr.Zero)
        {
            try
            {
                uint capacity = 1024;
                var sb = new StringBuilder((int)capacity);
                if (QueryFullProcessImageName(hProcess, 0, sb, ref capacity))
                {
                    return sb.ToString();
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }
        }
        return string.Empty;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    // Constants
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_VISIBLE = 0x10000000L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const int SW_MAXIMIZE = 3;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const uint MONITOR_DEFAULTTONEAREST  = 2;
    private const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A;
    private const uint EVENT_SYSTEM_MOVESIZEEND   = 0x000B;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_OUTOFCONTEXT = 0;
    private const int  VK_SHIFT     = 0x10;
    private const int  OBJID_WINDOW = 0;

    #endregion

    // Two hooks: MOVESIZESTART/END is always active; LOCATIONCHANGE is only
    // registered when StickySnapping is enabled (fires during-drag).
    private IntPtr _hookMoveSize  = IntPtr.Zero;
    private IntPtr _hookLocation  = IntPtr.Zero;
    private WinEventDelegate? _procMoveSize;
    private WinEventDelegate? _procLocation;
    private SnappingSettings _settings = new();

    // Drag-tracking state (shared between the two hook callbacks)
    private bool   _isDragging;
    private IntPtr _draggingHwnd;
    private volatile bool _applyingSnap; // prevent SetWindowPos re-entrancy

    // Monitors captured when a drag starts; sticky snapping runs on every pixel of
    // movement and enumerating monitors (registry reads) each time is too slow.
    private List<MonitorInfo> _dragMonitors = new();

    /// <summary>
    /// Starts snapping hooks. Always registers the MOVESIZESTART/END hook;
    /// also registers the LOCATIONCHANGE hook when StickySnapping is enabled.
    /// </summary>
    public void StartBackgroundServices(SnappingSettings settings)
    {
        ReloadSettings(settings);

        _procMoveSize = MoveSizeProc;
        _hookMoveSize = SetWinEventHook(
            EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND,
            IntPtr.Zero, _procMoveSize, 0, 0, WINEVENT_OUTOFCONTEXT);

        if (_settings.StickySnapping)
            RegisterLocationHook();
    }

    public void StopBackgroundServices()
    {
        if (_hookMoveSize != IntPtr.Zero) { UnhookWinEvent(_hookMoveSize); _hookMoveSize = IntPtr.Zero; }
        UnregisterLocationHook();
    }

    private void RegisterLocationHook()
    {
        if (_hookLocation != IntPtr.Zero) return;
        _procLocation ??= LocationChangeProc;
        _hookLocation = SetWinEventHook(
            EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, _procLocation, 0, 0, WINEVENT_OUTOFCONTEXT);
    }

    private void UnregisterLocationHook()
    {
        if (_hookLocation == IntPtr.Zero) return;
        UnhookWinEvent(_hookLocation);
        _hookLocation = IntPtr.Zero;
    }

    /// <summary>
    /// Validates an executable path before launching it.
    /// Must be an existing .exe file with no path traversal sequences.
    /// </summary>
    private static bool IsValidExecutablePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            // Reject anything with path traversal in the original string
            if (path.Contains("..")) return false;
            return File.Exists(full);
        }
        catch { return false; }
    }

    public void ReloadSettings(SnappingSettings settings)
    {
        if (settings != null) _settings = settings;
        if (_hookMoveSize == IntPtr.Zero) return; // not yet started

        if (_settings.StickySnapping)
            RegisterLocationHook();
        else
            UnregisterLocationHook();
    }

    // ── Hook callbacks ─────────────────────────────────────────────────────────

    /// <summary>
    /// Fires on EVENT_SYSTEM_MOVESIZESTART and EVENT_SYSTEM_MOVESIZEEND.
    /// Tracks whether a drag is in progress and applies a final snap on release.
    /// </summary>
    private void MoveSizeProc(IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;

        if (eventType == EVENT_SYSTEM_MOVESIZESTART)
        {
            _isDragging   = true;
            _draggingHwnd = hwnd;
            _dragMonitors = _monitorService.GetAllMonitors();
        }
        else if (eventType == EVENT_SYSTEM_MOVESIZEEND)
        {
            _isDragging   = false;
            _draggingHwnd = IntPtr.Zero;
            // Always run a final correction pass when the mouse button is released.
            TrySnap(hwnd);
            _dragMonitors = new();
        }
    }

    /// <summary>
    /// Fires on every pixel of movement — only registered when StickySnapping is on.
    /// Applies snap continuously during the drag so the user sees it happen live.
    /// </summary>
    private void LocationChangeProc(IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != OBJID_WINDOW) return;        // ignore non-window objects (controls, tooltips…)
        if (!_isDragging || hwnd != _draggingHwnd) return;
        if (_applyingSnap) return;                   // our own SetWindowPos would re-fire this
        TrySnap(hwnd);
    }

    // ── Core snap logic ────────────────────────────────────────────────────────

    /// <summary>
    /// Checks all snap targets (monitor edges + other windows) and repositions
    /// the window if any edge is within the configured snap distance.
    /// </summary>
    private void TrySnap(IntPtr hwnd)
    {
        if (!_settings.Enabled || hwnd == IntPtr.Zero || _applyingSnap) return;

        if (_settings.BypassWithShift && (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) return;

        if (_settings.IgnoredProcesses.Count > 0)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            try
            {
                var proc = Process.GetProcessById((int)pid);
                if (_settings.IgnoredProcesses.Contains(proc.ProcessName, StringComparer.OrdinalIgnoreCase))
                    return;
            }
            catch { /* process may have exited */ }
        }

        // Work with visible frames (DWM extended frame bounds), not raw window rects:
        // the raw rect includes an invisible resize border, so snapping raw edges
        // leaves visible gaps against monitor edges and neighbouring windows.
        if (!GetWindowRect(hwnd, out var raw)) return;
        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var rect)) return;

        var monitorAreas = !_settings.SnapToMonitorEdges ? new List<ScreenRect>()
            : (_dragMonitors.Count > 0 ? _dragMonitors : _monitorService.GetAllMonitors())
                .Select(m => m.WorkArea).ToList();
        var neighbours = new List<ScreenRect>();
        if (_settings.SnapToOtherWindows)
            foreach (var other in GetSnapCandidateWindows(hwnd))
                if (WindowPlacementHelper.TryGetVisibleRect(other, out var o))
                    neighbours.Add(o);

        var (newLeft, newTop, snapped) = ComputeSnap(rect, monitorAreas, neighbours, _settings.SnapDistance);

        if (!snapped || (newLeft == rect.Left && newTop == rect.Top)) return;

        // Shift the raw window by the same amount the visible frame has to move.
        int dx = newLeft - rect.Left;
        int dy = newTop  - rect.Top;

        _applyingSnap = true;
        try   { SetWindowPos(hwnd, IntPtr.Zero, raw.Left + dx, raw.Top + dy, 0, 0,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSIZE); }
        finally { _applyingSnap = false; }
    }

    /// <summary>
    /// Snap math on visible frames: returns where <paramref name="rect"/> should move so its
    /// edges line up with nearby monitor work-area edges and neighbouring windows.
    /// Window edges are checked after monitor edges and win when both are in range.
    /// </summary>
    internal static (int Left, int Top, bool Snapped) ComputeSnap(ScreenRect rect,
        IEnumerable<ScreenRect> monitorAreas, IEnumerable<ScreenRect> neighbours, int d)
    {
        int width  = rect.Width;
        int height = rect.Height;
        int newLeft = rect.Left;
        int newTop  = rect.Top;
        bool snapped = false;

        // ── Monitor edges (work area, so the taskbar edge counts as the bottom) ─
        foreach (var m in monitorAreas)
        {
            if      (Math.Abs(rect.Left   - m.Left)   < d) { newLeft = m.Left;            snapped = true; }
            else if (Math.Abs(rect.Right  - m.Left)   < d) { newLeft = m.Left   - width;  snapped = true; }
            if      (Math.Abs(rect.Right  - m.Right)  < d) { newLeft = m.Right  - width;  snapped = true; }
            else if (Math.Abs(rect.Left   - m.Right)  < d) { newLeft = m.Right;           snapped = true; }
            if      (Math.Abs(rect.Top    - m.Top)    < d) { newTop  = m.Top;             snapped = true; }
            else if (Math.Abs(rect.Bottom - m.Top)    < d) { newTop  = m.Top    - height; snapped = true; }
            if      (Math.Abs(rect.Bottom - m.Bottom) < d) { newTop  = m.Bottom - height; snapped = true; }
            else if (Math.Abs(rect.Top    - m.Bottom) < d) { newTop  = m.Bottom;          snapped = true; }
        }

        // ── Other window edges ─────────────────────────────────────────────────
        foreach (var o in neighbours)
        {
            // Align opposing edges (window tiles flush against neighbour)
            if      (Math.Abs(rect.Left   - o.Right)  < d) { newLeft = o.Right;          snapped = true; }
            else if (Math.Abs(rect.Right  - o.Left)   < d) { newLeft = o.Left   - width; snapped = true; }
            // Align same-side edges (window aligns to neighbour's left or right)
            else if (Math.Abs(rect.Left   - o.Left)   < d) { newLeft = o.Left;           snapped = true; }
            else if (Math.Abs(rect.Right  - o.Right)  < d) { newLeft = o.Right  - width; snapped = true; }

            if      (Math.Abs(rect.Top    - o.Bottom) < d) { newTop  = o.Bottom;         snapped = true; }
            else if (Math.Abs(rect.Bottom - o.Top)    < d) { newTop  = o.Top    - height; snapped = true; }
            else if (Math.Abs(rect.Top    - o.Top)    < d) { newTop  = o.Top;            snapped = true; }
            else if (Math.Abs(rect.Bottom - o.Bottom) < d) { newTop  = o.Bottom - height; snapped = true; }
        }

        return (newLeft, newTop, snapped);
    }

    /// <summary>
    /// Returns all visible top-level application windows except the one being dragged.
    /// Skips tool windows (palettes, dropdowns) and untitled windows.
    /// </summary>
    private List<IntPtr> GetSnapCandidateWindows(IntPtr excludeHwnd)
    {
        var result = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (h == excludeHwnd || !IsWindowVisible(h) || IsIconic(h)) return true;
            // Windows on other virtual desktops / suspended Store apps report as visible
            // but are not on screen — snapping to them looks like snapping to nothing.
            if (WindowPlacementHelper.IsCloaked(h)) return true;
            int exStyle = GetWindowLong(h, GWL_EXSTYLE);
            if ((exStyle & 0x00000080) != 0) return true; // WS_EX_TOOLWINDOW
            var sb = new StringBuilder(256);
            if (GetWindowText(h, sb, 256) == 0) return true;
            result.Add(h);
            return true;
        }, IntPtr.Zero);
        return result;
    }


    /// <summary>
    /// Moves the currently focused window to the next monitor.
    /// </summary>
    public void MoveActiveWindowToNextMonitor() => MoveActiveWindowByMonitorOffset(+1);

    /// <summary>
    /// Moves the currently focused window to the previous monitor.
    /// </summary>
    public void MoveActiveWindowToPreviousMonitor() => MoveActiveWindowByMonitorOffset(-1);

    private void MoveActiveWindowByMonitorOffset(int offset)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return;

        var monitors = _monitorService.GetAllMonitors();
        if (monitors.Count < 2) return;

        var currentMonitor = GetMonitorOfWindow(hwnd, monitors);
        if (currentMonitor == null) return;

        int index = monitors.FindIndex(m => m.DeviceId == currentMonitor.DeviceId);
        var target = monitors[((index + offset) % monitors.Count + monitors.Count) % monitors.Count];

        MoveWindowToMonitor(hwnd, currentMonitor, target);
    }

    /// <summary>The monitor holding the centre of the window's visible frame.</summary>
    private static MonitorInfo? GetMonitorOfWindow(IntPtr hwnd, List<MonitorInfo> monitors)
    {
        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var r)) return null;
        int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
        return monitors.FirstOrDefault(m => m.Bounds.Contains(cx, cy))
            ?? monitors.FirstOrDefault(m => m.IsPrimary);
    }

    /// <summary>
    /// Moves a window to another monitor, keeping its relative position inside the work
    /// area. The size is kept in DIPs (scaled by the DPI ratio, as Windows does when a
    /// window is dragged across) and shrunk if it does not fit the target work area —
    /// a half of a 7680 px super-ultrawide does not fit on a 2560 px monitor.
    /// A maximized window stays maximized on the target monitor.
    /// </summary>
    public void MoveWindowToMonitor(IntPtr hwnd, MonitorInfo toMonitor)
    {
        var monitors = _monitorService.GetAllMonitors();
        var from = GetMonitorOfWindow(hwnd, monitors);
        if (from != null && MonitorKey.For(from) != MonitorKey.For(toMonitor))
            MoveWindowToMonitor(hwnd, from, toMonitor);
    }

    private void MoveWindowToMonitor(IntPtr hwnd, MonitorInfo fromMonitor, MonitorInfo toMonitor)
    {
        bool wasMaximized = IsZoomed(hwnd);
        if (wasMaximized) ShowWindow(hwnd, SW_RESTORE);

        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var v)) return;
        var from = fromMonitor.WorkArea;
        var to   = toMonitor.WorkArea;

        double dpiRatio = fromMonitor.DpiScale > 0 && toMonitor.DpiScale > 0
            ? toMonitor.DpiScale / fromMonitor.DpiScale : 1.0;
        int width  = Math.Min((int)Math.Round(v.Width  * dpiRatio), to.Width);
        int height = Math.Min((int)Math.Round(v.Height * dpiRatio), to.Height);

        // Relative position of the window's free space on the source work area
        double relX = from.Width  > v.Width  ? (double)(v.Left - from.Left) / (from.Width  - v.Width)  : 0;
        double relY = from.Height > v.Height ? (double)(v.Top  - from.Top)  / (from.Height - v.Height) : 0;
        relX = Math.Clamp(relX, 0, 1);
        relY = Math.Clamp(relY, 0, 1);

        int x = to.Left + (int)Math.Round(relX * (to.Width  - width));
        int y = to.Top  + (int)Math.Round(relY * (to.Height - height));

        WindowPlacementHelper.MoveToVisibleRect(hwnd, x, y, width, height);
        if (wasMaximized) ShowWindow(hwnd, SW_MAXIMIZE);
        SetForegroundWindow(hwnd);
    }

    /// <summary>Maximizes the active window on the monitor it is on.</summary>
    public void MaximizeActiveWindow()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SW_MAXIMIZE);
    }

    /// <summary>Minimizes the active window.</summary>
    public void MinimizeActiveWindow()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SW_MINIMIZE);
    }

    /// <summary>
    /// Centers the active window on its current monitor's work area.
    /// </summary>
    public void CenterActiveWindow()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || IsZoomed(hwnd)) return;

        var monitor = GetMonitorOfWindow(hwnd, _monitorService.GetAllMonitors());
        if (monitor == null || !WindowPlacementHelper.TryGetVisibleRect(hwnd, out var v)) return;

        var wa = monitor.WorkArea;
        int width  = Math.Min(v.Width,  wa.Width);
        int height = Math.Min(v.Height, wa.Height);
        int x = wa.Left + (wa.Width  - width)  / 2;
        int y = wa.Top  + (wa.Height - height) / 2;

        WindowPlacementHelper.MoveToVisibleRect(hwnd, x, y, width, height);
    }

    /// <summary>
    /// Spans the active window across all monitors.
    /// </summary>
    public void SpanActiveWindowAcrossMonitors()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return;

        var monitors = _monitorService.GetAllMonitors();
        if (monitors.Count == 0) return;

        // Work areas, so the spanned window stays clear of the taskbar.
        int left = monitors.Min(m => m.WorkArea.Left);
        int top = monitors.Min(m => m.WorkArea.Top);
        int right = monitors.Max(m => m.WorkArea.Right);
        int bottom = monitors.Max(m => m.WorkArea.Bottom);

        // MoveToVisibleRect restores a maximized window first.
        WindowPlacementHelper.MoveToVisibleRect(hwnd, left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Gets all visible application windows (for taskbar display).
    /// </summary>
    public List<WindowInfo> GetAllVisibleWindows()
    {
        var windows = new List<WindowInfo>();

        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd)) return true;

            int style = GetWindowLong(hwnd, GWL_STYLE);
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);

            // Skip tool windows and windows without app window style
            bool isToolWindow = (exStyle & WS_EX_TOOLWINDOW) != 0;
            bool isAppWindow = (exStyle & WS_EX_APPWINDOW) != 0;

            if (isToolWindow && !isAppWindow) return true;

            var title = new StringBuilder(256);
            GetWindowText(hwnd, title, 256);
            if (string.IsNullOrWhiteSpace(title.ToString())) return true;

            var className = new StringBuilder(256);
            GetClassName(hwnd, className, 256);

            GetWindowThreadProcessId(hwnd, out uint processId);
            GetWindowRect(hwnd, out var rect);

            string processName = "";
            string executablePath = GetExecutablePathRobust(processId);
            try
            {
                var process = Process.GetProcessById((int)processId);
                processName = process.ProcessName;
                
                // Fallback if QueryFullProcessImageName failed
                if (string.IsNullOrEmpty(executablePath))
                {
                    try
                    {
                        executablePath = process.MainModule?.FileName ?? "";
                    }
                    catch { /* Some 64-bit or protected processes throw AccessDenied here */ }
                }
            }
            catch { /* Process vanished or access denied */ }

            // Skip common system processes that shouldn't be saved/relaunched
            if (processName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) ||
                processName.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase) ||
                processName.Equals("SystemSettings", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var monitor = _monitorService.GetMonitorAt(
                (rect.Left + rect.Right) / 2,
                (rect.Top + rect.Bottom) / 2);

            windows.Add(new WindowInfo
            {
                Handle = hwnd,
                Title = title.ToString(),
                ClassName = className.ToString(),
                ProcessName = processName,
                ExecutablePath = executablePath,
                ProcessId = processId,
                Bounds = new ScreenRect
                {
                    Left = rect.Left, Top = rect.Top,
                    Right = rect.Right, Bottom = rect.Bottom
                },
                MonitorDeviceId = monitor?.DeviceId ?? ""
            });

            return true;
        }, IntPtr.Zero);

        return windows;
    }

    /// <summary>
    /// Saves current positions of all visible windows.
    /// </summary>
    public WindowPositionProfile SaveCurrentPositions(string profileName)
    {
        var profile = new WindowPositionProfile { Name = profileName };
        var windows = GetAllVisibleWindows();

        foreach (var win in windows)
        {
            profile.Windows.Add(new SavedWindowPosition
            {
                ProcessName = win.ProcessName,
                ExecutablePath = win.ExecutablePath,
                WindowTitle = win.Title,
                ClassName = win.ClassName,
                Left = win.Bounds.Left,
                Top = win.Bounds.Top,
                Width = win.Bounds.Width,
                Height = win.Bounds.Height,
                MonitorDeviceId = win.MonitorDeviceId
            });
        }

        return profile;
    }

    /// <summary>
    /// Restores window positions from a saved profile, optionally launching missing applications.
    /// </summary>
    public async Task RestorePositionsAsync(WindowPositionProfile profile)
    {
        var currentWindows = GetAllVisibleWindows();
        bool anyLaunched = false;

        // Pass 1: Launch missing apps
        foreach (var saved in profile.Windows)
        {
            // Security: only launch paths that are confirmed .exe files on disk
            if (!IsValidExecutablePath(saved.ExecutablePath)) continue;

            // Check if it's already running (by exact exe path or process name)
            bool isRunning = currentWindows.Any(w => w.ExecutablePath.Equals(saved.ExecutablePath, StringComparison.OrdinalIgnoreCase) ||
                                                     w.ProcessName.Equals(saved.ProcessName, StringComparison.OrdinalIgnoreCase));

            if (!isRunning)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = saved.ExecutablePath,
                        UseShellExecute = true
                    });
                    anyLaunched = true;
                }
                catch { /* Access denied or file missing */ }
            }
        }

        // Wait for apps to launch
        if (anyLaunched)
        {
            await Task.Delay(3000);
            currentWindows = GetAllVisibleWindows(); // Refresh the list
        }

        // Pass 2: Position all apps
        foreach (var saved in profile.Windows)
        {
            // Find matching window by process name and class
            var match = currentWindows.FirstOrDefault(w =>
                w.ProcessName == saved.ProcessName &&
                w.ClassName == saved.ClassName);

            // Fallback to process name only if the main window class changed
            if (match == null)
            {
                match = currentWindows.FirstOrDefault(w => w.ProcessName == saved.ProcessName);
            }

            if (match != null)
            {
                // Unminimize if it was minimized by the system
                ShowWindow(match.Handle, SW_RESTORE);

                SetWindowPos(match.Handle, IntPtr.Zero,
                    saved.Left, saved.Top, saved.Width, saved.Height,
                    SWP_NOZORDER | SWP_NOACTIVATE);
            }
        }
    }
}

/// <summary>
/// Information about a visible window.
/// </summary>
public class WindowInfo
{
    public IntPtr Handle { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public uint ProcessId { get; set; }
    public ScreenRect Bounds { get; set; } = new();
    public string MonitorDeviceId { get; set; } = string.Empty;
}
