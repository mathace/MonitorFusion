using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Watches other applications' windows (an out-of-context WinEvent hook on the UI thread) for:
/// <list type="bullet">
/// <item>a coloured frame around the active window, so it is easy to find on a very wide screen;</item>
/// <item>a size and position readout while a window is moved or resized;</item>
/// <item>dialogs that open on another monitor than their parent window: they are moved onto the parent.</item>
/// </list>
/// </summary>
internal sealed class WindowWatcher : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private WindowToolsSettings _settings = new();
    private WinEventDelegate? _callback;
    private readonly List<IntPtr> _hooks = new();
    private readonly int _ownProcessId = Environment.ProcessId;

    private FrameOverlay? _highlight;
    private OverlayWindow? _readout;
    private IntPtr _active;        // window the frame follows
    private IntPtr _moving;        // window being moved/resized
    private readonly HashSet<IntPtr> _seenDialogs = new();

    public WindowWatcher(MonitorDetectionService monitorService) => _monitorService = monitorService;

    public void Configure(WindowToolsSettings settings)
    {
        _settings = settings;
        bool needed = settings.HighlightActiveWindow || settings.ShowMoveSizeReadout || settings.DialogsFollowParent;
        if (needed && _hooks.Count == 0) Hook();
        else if (!needed && _hooks.Count > 0) Unhook();

        if (!settings.HighlightActiveWindow) HideHighlight();
        else FollowActive(GetForegroundWindow());
        if (!settings.ShowMoveSizeReadout) { _readout?.Hide(); _moving = IntPtr.Zero; }
    }

    private void Hook()
    {
        _callback = OnEvent;
        void Add(uint min, uint max) => _hooks.Add(SetWinEventHook(min, max, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS));
        Add(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Add(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND);
        Add(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Add(EVENT_OBJECT_SHOW, EVENT_OBJECT_HIDE);
        Add(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE);
        Add(EVENT_OBJECT_DESTROY, EVENT_OBJECT_DESTROY);
    }

    private void Unhook()
    {
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }

    public void Dispose()
    {
        Unhook();
        _highlight?.Close();
        _readout?.Close();
        _highlight = null;
        _readout = null;
    }

    // ── Events ──────────────────────────────────────────────────────────────

    private void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero) return;
        try
        {
            switch (type)
            {
                case EVENT_SYSTEM_FOREGROUND:
                    FollowActive(hwnd);
                    break;
                case EVENT_SYSTEM_MINIMIZESTART:
                    if (hwnd == _active) HideHighlight();
                    break;
                case EVENT_SYSTEM_MINIMIZEEND:
                    FollowActive(GetForegroundWindow());
                    break;
                case EVENT_OBJECT_HIDE:
                case EVENT_OBJECT_DESTROY:
                    if (hwnd == _active) HideHighlight();
                    if (hwnd == _moving) EndMove();
                    _seenDialogs.Remove(hwnd);
                    break;
                case EVENT_SYSTEM_MOVESIZESTART:
                    if (_settings.ShowMoveSizeReadout) { _moving = hwnd; UpdateReadout(); }
                    break;
                case EVENT_SYSTEM_MOVESIZEEND:
                    EndMove();
                    break;
                case EVENT_OBJECT_LOCATIONCHANGE:
                    if (hwnd == _active) PlaceHighlight();
                    if (hwnd == _moving) UpdateReadout();
                    break;
                case EVENT_OBJECT_SHOW:
                    if (_settings.DialogsFollowParent) MoveDialogToParent(hwnd);
                    break;
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[WindowWatcher] {ex.Message}"); }
    }

    // ── Active window frame ─────────────────────────────────────────────────

    private void FollowActive(IntPtr hwnd)
    {
        if (!_settings.HighlightActiveWindow) return;
        if (hwnd == IntPtr.Zero || !IsFramable(hwnd)) { HideHighlight(); return; }
        _active = hwnd;
        PlaceHighlight();
    }

    private bool IsFramable(IntPtr hwnd)
    {
        if (GetAncestor(hwnd, GA_ROOT) != hwnd || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _ownProcessId) return false;
        string cls = WindowTools.ClassName(hwnd);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow"
            or "Windows.UI.Core.CoreWindow" or "ForegroundStaging" or "MultitaskingViewFrame" or "TaskListThumbnailWnd") return false;
        return !WindowPlacementHelper.IsCloaked(hwnd);
    }

    private void PlaceHighlight()
    {
        if (_active == IntPtr.Zero || !WindowPlacementHelper.TryGetVisibleRect(_active, out var r) || r.Width < 40 || r.Height < 30)
        {
            HideHighlight();
            return;
        }
        // Full-screen (games, video): no frame. Maximized windows get one along the work-area edge.
        var monitor = _monitorService.GetMonitorAt(r.Left + r.Width / 2, r.Top + r.Height / 2);
        if (monitor != null && r.Left <= monitor.Bounds.Left && r.Top <= monitor.Bounds.Top &&
            r.Right >= monitor.Bounds.Right && r.Bottom >= monitor.Bounds.Bottom)
        {
            HideHighlight();
            return;
        }

        _highlight ??= new FrameOverlay();
        int t = Math.Max(1, (int)Math.Round(_settings.HighlightThickness * (GetDpiForWindow(_active) / 96.0)));
        _highlight.Place(r, t);
    }

    private void HideHighlight()
    {
        _active = IntPtr.Zero;
        _highlight?.Hide();
    }

    // ── Move/size readout ───────────────────────────────────────────────────

    private void UpdateReadout()
    {
        if (_moving == IntPtr.Zero || !WindowPlacementHelper.TryGetVisibleRect(_moving, out var r)) return;
        _readout ??= OverlayWindow.CreateLabel();
        _readout.SetText($"{r.Width} × {r.Height}    {r.Left}, {r.Top}");
        _readout.PlaceLabelAt(r.Left + r.Width / 2, r.Top + r.Height / 2);
    }

    private void EndMove()
    {
        _moving = IntPtr.Zero;
        _readout?.Hide();
    }

    // ── Dialogs follow their parent ─────────────────────────────────────────

    /// <summary>
    /// A standard dialog that opens on a different monitor than its owner window is centred
    /// on the owner instead. Only dialogs (#32770 or modal-frame windows) are moved, and only
    /// when they first appear, so tool windows that an app places elsewhere on purpose stay put.
    /// </summary>
    private void MoveDialogToParent(IntPtr hwnd)
    {
        if (GetAncestor(hwnd, GA_ROOT) != hwnd || !_seenDialogs.Add(hwnd)) return;
        IntPtr owner = GetWindow(hwnd, GW_OWNER);
        if (owner == IntPtr.Zero || !IsWindowVisible(owner) || IsIconic(owner)) return;

        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if (WindowTools.ClassName(hwnd) != "#32770" && (ex & WS_EX_DLGMODALFRAME) == 0) return;

        IntPtr dialogMonitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        IntPtr ownerMonitor = MonitorFromWindow(owner, MONITOR_DEFAULTTONEAREST);
        if (dialogMonitor == ownerMonitor) return;

        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var d) || !WindowPlacementHelper.TryGetVisibleRect(owner, out var o)) return;
        var area = _monitorService.GetMonitorAt(o.Left + o.Width / 2, o.Top + o.Height / 2)?.WorkArea;
        int x = o.Left + (o.Width - d.Width) / 2, y = o.Top + (o.Height - d.Height) / 2;
        if (area != null)
        {
            x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - d.Width));
            y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - d.Height));
        }
        WindowPlacementHelper.MoveToVisibleRect(hwnd, x, y, d.Width, d.Height);
    }

    // ── Overlays ────────────────────────────────────────────────────────────

    /// <summary>
    /// The frame is four thin opaque strips around the window rather than one big transparent
    /// window: WPF draws transparent windows in software, which would be slow at 7680 px.
    /// </summary>
    private sealed class FrameOverlay
    {
        private readonly OverlayWindow[] _strips = Enumerable.Range(0, 4).Select(_ => OverlayWindow.CreateStrip()).ToArray();

        public void Place(ScreenRect r, int t)
        {
            _strips[0].Place(r.Left - t, r.Top - t, r.Width + 2 * t, t);   // top
            _strips[1].Place(r.Left - t, r.Bottom, r.Width + 2 * t, t);    // bottom
            _strips[2].Place(r.Left - t, r.Top, t, r.Height);              // left
            _strips[3].Place(r.Right, r.Top, t, r.Height);                 // right
        }

        public void Hide() { foreach (var s in _strips) s.Hide(); }
        public void Close() { foreach (var s in _strips) s.Close(); }
    }

    private sealed class OverlayWindow : Window
    {
        private readonly TextBlock? _text;

        private OverlayWindow(Border content, TextBlock? text, bool transparent = true)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = transparent;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Focusable = false;
            Content = content;
            _text = text;
            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            };
        }

        public static OverlayWindow CreateStrip()
        {
            var border = new Border();
            border.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
            return new OverlayWindow(border, null, transparent: false);
        }

        public static OverlayWindow CreateLabel()
        {
            var text = new TextBlock
            {
                FontSize = 15,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                Foreground = Brushes.White,
                Margin = new Thickness(14, 7, 14, 8),
            };
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x20, 0x20, 0x20)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Child = text,
            };
            var window = new OverlayWindow(border, text) { SizeToContent = SizeToContent.WidthAndHeight };
            return window;
        }

        public void SetText(string value) { if (_text != null) _text.Text = value; }

        /// <summary>Shows the window over a rectangle in physical pixels.</summary>
        public void Place(int left, int top, int width, int height)
        {
            if (!IsVisible) Show();
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, HWND_TOPMOST, left, top, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            SetWindowPos(hwnd, HWND_TOPMOST, left, top, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        /// <summary>Shows the label centred on a point in physical pixels.</summary>
        public void PlaceLabelAt(int x, int y)
        {
            if (!IsVisible) Show();
            UpdateLayout();
            var hwnd = new WindowInteropHelper(this).Handle;
            GetWindowRect(hwnd, out var r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            SetWindowPos(hwnd, HWND_TOPMOST, x - w / 2, y - h / 2, 0, 0, SWP_NOACTIVATE | SWP_NOSIZE | SWP_SHOWWINDOW);
        }
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    private delegate void WinEventDelegate(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventDelegate cb, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private const int OBJID_WINDOW = 0;
    private const uint GA_ROOT = 2, GW_OWNER = 4, MONITOR_DEFAULTTONEAREST = 2;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_DLGMODALFRAME = 0x1, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
}
