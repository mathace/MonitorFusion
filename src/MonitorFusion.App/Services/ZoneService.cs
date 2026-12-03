using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using MonitorFusion.App.Views;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Manages zone-based window snapping. Hooks window drag events, shows an overlay
/// highlighting available zones, and snaps the released window into the hovered zone.
/// Also manages optional per-zone taskbar windows.
/// </summary>
public class ZoneService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private readonly SettingsService _settingsService;
    private ZoneSettings _settings = new();

    // ── Win32 hooks ────────────────────────────────────────────────────────────
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax,
        IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc,
        uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

    private const uint GA_ROOT = 2;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType,
        IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A;
    private const uint EVENT_SYSTEM_MOVESIZEEND   = 0x000B;
    private const uint WINEVENT_OUTOFCONTEXT       = 0;
    private const int  VK_SHIFT = 0x10;
    private const int  VK_CONTROL = 0x11;

    // ── State ──────────────────────────────────────────────────────────────────
    private IntPtr _hookMoveSize = IntPtr.Zero;
    private WinEventDelegate? _procMoveSize;
    private IntPtr _draggingHwnd;
    // Drag selection: the zones (on one monitor) the window will fill when released.
    private MonitorInfo? _selectionMonitor;
    private List<ScreenRect> _selectionMonitorZones = new();
    private List<ZoneDefinition> _selectionMonitorDefs = new();
    private int _anchorIndex = -1;          // where a multi-zone selection started
    private List<int> _selection = new();   // indexes into _selectionMonitorZones
    private string _selectionKey = "";      // change detection for the overlay

    // Monitor list captured when a drag starts. Enumerating monitors touches the registry,
    // so it must not run on every 16 ms tick of the cursor timer.
    private List<MonitorInfo> _dragMonitors = new();

    // ── Overlay & taskbar windows ──────────────────────────────────────────────
    private readonly Dictionary<string, ZoneOverlayWindow>  _overlays  = new();
    private readonly Dictionary<string, ZoneTaskbarWindow>  _taskbars  = new();
    private DispatcherTimer? _cursorTimer;

    public ZoneService(MonitorDetectionService monitorService, SettingsService settingsService)
    {
        _monitorService  = monitorService;
        _settingsService = settingsService;
    }

    // ── Lifecycle ──────────────────────────────────────────────────────────────

    public void Start()
    {
        ReloadSettings();
        _procMoveSize = MoveSizeProc;
        _hookMoveSize = SetWinEventHook(
            EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND,
            IntPtr.Zero, _procMoveSize, 0, 0, WINEVENT_OUTOFCONTEXT);

        if (_settings.ShowZoneTaskbars)
            RefreshTaskbars();
    }

    public void Stop()
    {
        if (_hookMoveSize != IntPtr.Zero)
        {
            UnhookWinEvent(_hookMoveSize);
            _hookMoveSize = IntPtr.Zero;
        }
        HideAllOverlays();
        foreach (var ov in _overlays.Values) ov.Close();
        _overlays.Clear();
        CloseAllTaskbars();
    }

    public void ReloadSettings()
    {
        _settings = _settingsService.Load().Zones;

        if (_hookMoveSize == IntPtr.Zero) return; // not yet started

        if (_settings.ShowZoneTaskbars)
            RefreshTaskbars();
        else
            CloseAllTaskbars();
    }

    public void Dispose() => Stop();

    // ── Hook callback ──────────────────────────────────────────────────────────

    private void MoveSizeProc(IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || !_settings.Enabled) return;

        if (eventType == EVENT_SYSTEM_MOVESIZESTART)
        {
            _draggingHwnd = hwnd;

            // Track the cursor on every drag (snapping needs it even when the overlay is off).
            if (HasAnyLayout())
                Application.Current?.Dispatcher.BeginInvoke(StartTracking);
        }
        else if (eventType == EVENT_SYSTEM_MOVESIZEEND)
        {
            // Snap into the selected zone(s) if the trigger modifier is satisfied
            if (_selection.Count > 0 && _selectionMonitor != null && IsTriggerActive())
            {
                var target = ZoneGap.Apply(ZoneSpan.Bounds(_selection, _selectionMonitorZones),
                    _selectionMonitor.WorkArea, ZoneGap.ToPixels(_settings.ZoneGap, _selectionMonitor));
                WindowPlacementHelper.MoveToVisibleRect(hwnd, target.Left, target.Top, target.Width, target.Height);
                SetForegroundWindow(hwnd);
            }

            _draggingHwnd = IntPtr.Zero;
            ClearSelection();

            Application.Current?.Dispatcher.BeginInvoke(HideAllOverlays);
        }
    }

    private void ClearSelection()
    {
        _selectionMonitor = null;
        _selectionMonitorZones = new();
        _selectionMonitorDefs = new();
        _anchorIndex = -1;
        _selection = new();
        _selectionKey = "";
    }

    // ── Overlay management ─────────────────────────────────────────────────────

    private void StartTracking()
    {
        _cursorTimer?.Stop();
        _cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _cursorTimer.Tick += UpdateCursorHighlight;
        _cursorTimer.Start();

        _dragMonitors = _monitorService.GetAllMonitors();
        ClearSelection();
        if (_settings.ShowOverlayOnDrag) ShowOverlays();
    }

    private void ShowOverlays()
    {
        foreach (var monitor in _dragMonitors)
        {
            var layout = GetLayoutForMonitor(monitor, _dragMonitors);
            if (layout == null || layout.Zones.Count == 0) continue;

            if (!_overlays.TryGetValue(monitor.DeviceId, out var overlay))
            {
                overlay = new ZoneOverlayWindow();
                _overlays[monitor.DeviceId] = overlay;
            }
            overlay.ShowForMonitor(monitor, layout.Zones, ZoneGap.ToPixels(_settings.ZoneGap, monitor));
        }
    }

    private void HideAllOverlays()
    {
        _cursorTimer?.Stop();
        foreach (var ov in _overlays.Values) ov.Hide();
    }

    private void UpdateCursorHighlight(object? sender, EventArgs e)
    {
        if (!GetCursorPos(out var pt)) return;

        // Which monitor and zone is the cursor over?
        MonitorInfo? hoverMonitor = null;
        List<ZoneDefinition>? hoverDefs = null;
        int hoverIndex = -1;
        foreach (var monitor in _dragMonitors)
        {
            var layout = GetLayoutForMonitor(monitor, _dragMonitors);
            if (layout == null) continue;
            for (int i = 0; i < layout.Zones.Count; i++)
            {
                if (!layout.Zones[i].HitTest(pt.X, pt.Y, monitor.WorkArea)) continue;
                hoverMonitor = monitor; hoverDefs = layout.Zones; hoverIndex = i;
                break;
            }
            if (hoverMonitor != null) break;
        }

        if (hoverMonitor == null || hoverDefs == null)
        {
            // Outside every zone: nothing to snap into (but keep the anchor while spanning).
            if (!IsSpanKeyDown()) { _anchorIndex = -1; _selectionMonitor = null; }
            SetSelection(null, new());
            return;
        }

        // A new monitor starts a fresh selection
        if (_selectionMonitor?.DeviceId != hoverMonitor.DeviceId)
        {
            _selectionMonitor = hoverMonitor;
            _selectionMonitorDefs = hoverDefs;
            _selectionMonitorZones = hoverDefs.Select(z =>
            {
                var (l, t, w, h) = z.ToPixels(hoverMonitor.WorkArea);
                return new ScreenRect { Left = l, Top = t, Right = l + w, Bottom = t + h };
            }).ToList();
            _anchorIndex = hoverIndex;
        }

        // Without the span key the anchor follows the cursor; holding it freezes the anchor
        // and the selection grows to every zone between the anchor and the cursor.
        if (!IsSpanKeyDown() || _anchorIndex < 0) _anchorIndex = hoverIndex;
        SetSelection(hoverMonitor, ZoneSpan.Select(_anchorIndex, hoverIndex, _selectionMonitorZones));
    }

    private void SetSelection(MonitorInfo? monitor, List<int> selection)
    {
        _selection = selection;
        string key = monitor == null ? "" : monitor.DeviceId + ":" + string.Join(",", selection);
        if (key == _selectionKey) return;
        _selectionKey = key;

        var ids = new HashSet<string>(selection.Select(i => _selectionMonitorDefs[i].Id));
        foreach (var ov in _overlays.Values)
            ov.HighlightZones(ids);
    }

    /// <summary>
    /// Key that stretches a drag over several zones: Ctrl, or Shift when Ctrl is already the
    /// activation key.
    /// </summary>
    private bool IsSpanKeyDown()
        => (GetAsyncKeyState(ZoneSettings.SpanKeyFor(_settings.TriggerModifier) == "Shift" ? VK_SHIFT : VK_CONTROL) & 0x8000) != 0;

    // ── Snap logic ─────────────────────────────────────────────────────────────

    private bool IsTriggerActive()
    {
        return _settings.TriggerModifier switch
        {
            "Shift" => (GetAsyncKeyState(VK_SHIFT)   & 0x8000) != 0,
            "Ctrl"  => (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0,
            _       => true // "None" — always snap
        };
    }

    // ── Keyboard: move the active window between zones ───────────────────────

    /// <summary>
    /// Moves the foreground window to the neighbouring zone in <paramref name="direction"/>.
    /// A window that is not in a zone yet snaps into the zone under it. Monitors without a
    /// layout count as one zone (their whole work area), so a window can hop onto them.
    /// </summary>
    public void MoveActiveWindow(ZoneDirection direction)
    {
        if (!_settings.Enabled) return;

        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return;
        hwnd = GetAncestor(hwnd, GA_ROOT);

        // Never move the desktop, the taskbar or this app's own windows.
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == (uint)Environment.ProcessId) return;
        var cls = new System.Text.StringBuilder(64);
        GetClassName(hwnd, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return;

        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var visible)) return;

        var monitors = _monitorService.GetAllMonitors();
        var zones = GetAllZoneRects(monitors, out var owners);
        int target = ZoneNavigator.FindTarget(visible, zones, direction);
        if (target < 0) return;

        var owner = owners[target];
        var z = ZoneGap.Apply(zones[target], owner.WorkArea, ZoneGap.ToPixels(_settings.ZoneGap, owner));
        WindowPlacementHelper.MoveToVisibleRect(hwnd, z.Left, z.Top, z.Width, z.Height);
    }

    /// <summary>
    /// Every zone of every monitor in physical pixels. A monitor without zones contributes the
    /// parts it is split into, or its whole work area when it is not split either.
    /// </summary>
    internal List<ScreenRect> GetAllZoneRects(List<MonitorInfo> monitors, out List<MonitorInfo> owners)
    {
        var result = new List<ScreenRect>();
        owners = new List<MonitorInfo>();
        var split = _settingsService.Load().Split;
        foreach (var monitor in monitors)
        {
            var layout = GetLayoutForMonitor(monitor, monitors);
            if (layout == null || layout.Zones.Count == 0)
            {
                var parts = split.Enabled ? split.For(monitor)?.PartsIn(monitor.WorkArea) : null;
                foreach (var part in parts ?? new List<ScreenRect> { monitor.WorkArea })
                {
                    result.Add(part);
                    owners.Add(monitor);
                }
                continue;
            }
            foreach (var zone in layout.Zones)
            {
                var (l, t, w, h) = zone.ToPixels(monitor.WorkArea);
                result.Add(new ScreenRect { Left = l, Top = t, Right = l + w, Bottom = t + h });
                owners.Add(monitor);
            }
        }
        return result;
    }

    // ── Zone taskbar management ────────────────────────────────────────────────

    private void RefreshTaskbars()
    {
        CloseAllTaskbars();
        var monitors = _monitorService.GetAllMonitors();
        foreach (var monitor in monitors)
        {
            var layout = GetLayoutForMonitor(monitor, monitors);
            if (layout == null || layout.Zones.Count == 0) continue;

            foreach (var zone in layout.Zones)
            {
                var taskbar = new ZoneTaskbarWindow(zone, monitor);
                _taskbars[$"{monitor.DeviceId}:{zone.Id}"] = taskbar;
                taskbar.Show();
            }
        }
    }

    private void CloseAllTaskbars()
    {
        foreach (var tb in _taskbars.Values) tb.Close();
        _taskbars.Clear();
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    internal ZoneLayout? GetLayoutForMonitor(MonitorInfo monitor, IReadOnlyCollection<MonitorInfo> connected)
        => ZoneLayout.FindFor(_settings.Layouts, monitor, connected);

    private bool HasAnyLayout()
        => _settings.Layouts.Any(l => l.Zones.Count > 0);
}
