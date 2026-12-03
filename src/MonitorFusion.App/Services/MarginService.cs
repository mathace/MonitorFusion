using System.Runtime.InteropServices;
using System.Windows.Interop;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Keeps space free along monitor edges. Each margin is registered with Windows as an
/// application desktop toolbar (the mechanism the taskbar uses), so Windows itself shrinks
/// the work area: maximized windows, snapping, zones and split parts all stay clear of it
/// without any per-window tricks. The toolbar windows are invisible and never take input.
/// </summary>
internal sealed class MarginService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private readonly SettingsService _settingsService;
    private readonly List<AppBar> _bars = new();
    private string _applied = string.Empty;

    public MarginService(MonitorDetectionService monitorService, SettingsService settingsService)
    {
        _monitorService = monitorService;
        _settingsService = settingsService;
    }

    /// <summary>
    /// Registers the margins from the settings. Unchanged margins are left in place, so this can
    /// be called after every display change without making maximized windows jump.
    /// </summary>
    public void Apply()
    {
        var margins = _settingsService.Load().MonitorMargins;
        var wanted = new List<(ScreenRect Monitor, uint Edge, int Size)>();
        foreach (var monitor in _monitorService.GetAllMonitors())
        {
            if (!MonitorKey.TryGet(margins, monitor, out var m) || m.IsEmpty) continue;
            if (m.Left > 0)   wanted.Add((monitor.Bounds, ABE_LEFT, m.Left));
            if (m.Top > 0)    wanted.Add((monitor.Bounds, ABE_TOP, m.Top));
            if (m.Right > 0)  wanted.Add((monitor.Bounds, ABE_RIGHT, m.Right));
            if (m.Bottom > 0) wanted.Add((monitor.Bounds, ABE_BOTTOM, m.Bottom));
        }

        string signature = string.Join(";", wanted.Select(w => $"{w.Monitor}/{w.Edge}/{w.Size}"));
        if (signature == _applied) return;

        RemoveAll();
        foreach (var (monitor, edge, size) in wanted)
        {
            // A margin may not swallow the monitor: keep at least a third of it usable.
            int limit = (edge == ABE_LEFT || edge == ABE_RIGHT ? monitor.Width : monitor.Height) / 3;
            _bars.Add(new AppBar(monitor, edge, Math.Clamp(size, 1, Math.Max(1, limit))));
        }
        _applied = signature;
    }

    public void RemoveAll()
    {
        foreach (var bar in _bars) bar.Dispose();
        _bars.Clear();
        _applied = string.Empty;
    }

    public void Dispose() => RemoveAll();

    // ── One reserved edge ───────────────────────────────────────────────────

    private sealed class AppBar : IDisposable
    {
        private static readonly uint CallbackMessage = RegisterWindowMessage("MonitorFusion.MarginBar");

        private readonly HwndSource _window;
        private readonly ScreenRect _monitor;
        private readonly uint _edge;
        private readonly int _size;
        private bool _registered;

        public AppBar(ScreenRect monitor, uint edge, int size)
        {
            _monitor = monitor;
            _edge = edge;
            _size = size;

            // A hidden tool window: nothing to see or click, no taskbar button, never activated.
            var parameters = new HwndSourceParameters("MonitorFusion margin")
            {
                WindowStyle = unchecked((int)WS_POPUP),
                ExtendedWindowStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
                PositionX = monitor.Left,
                PositionY = monitor.Top,
                Width = 1,
                Height = 1,
            };
            _window = new HwndSource(parameters);
            _window.AddHook(WndProc);

            var data = NewData();
            data.uCallbackMessage = CallbackMessage;
            _registered = SHAppBarMessage(ABM_NEW, ref data) != 0;
            if (_registered) Reserve();
        }

        /// <summary>Asks for the edge strip; Windows moves it clear of the taskbar and other toolbars.</summary>
        private void Reserve()
        {
            var data = NewData();
            data.uEdge = _edge;
            data.rc = new RECT { Left = _monitor.Left, Top = _monitor.Top, Right = _monitor.Right, Bottom = _monitor.Bottom };
            Shape(ref data.rc);
            SHAppBarMessage(ABM_QUERYPOS, ref data);
            Shape(ref data.rc);   // keep the requested thickness from wherever Windows placed it
            SHAppBarMessage(ABM_SETPOS, ref data);
        }

        private void Shape(ref RECT rc)
        {
            switch (_edge)
            {
                case ABE_LEFT:   rc.Right = rc.Left + _size; break;
                case ABE_RIGHT:  rc.Left = rc.Right - _size; break;
                case ABE_TOP:    rc.Bottom = rc.Top + _size; break;
                default:         rc.Top = rc.Bottom - _size; break;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Another toolbar (e.g. the taskbar) moved or resized: claim the edge again.
            if (msg == CallbackMessage && wParam.ToInt32() == ABN_POSCHANGED && _registered)
            {
                Reserve();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private APPBARDATA NewData() => new()
        {
            cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
            hWnd = _window.Handle,
        };

        public void Dispose()
        {
            if (_registered)
            {
                var data = NewData();
                SHAppBarMessage(ABM_REMOVE, ref data);
                _registered = false;
            }
            _window.RemoveHook(WndProc);
            _window.Dispose();
        }
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);

    private const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    private const int ABN_POSCHANGED = 1;
    private const uint ABE_LEFT = 0, ABE_TOP = 1, ABE_RIGHT = 2, ABE_BOTTOM = 3;
    private const uint WS_POPUP = 0x80000000;
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20;
}
