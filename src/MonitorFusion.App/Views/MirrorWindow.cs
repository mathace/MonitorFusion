using MonitorFusion.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Views;

/// <summary>
/// A live copy of another window, drawn by DWM (no screen capture, no CPU cost): put a chat,
/// a video or a game's minimap on the other monitor. The copy keeps the source's aspect
/// ratio, double-click brings the source to the front, and it closes with the source.
/// </summary>
public sealed class MirrorWindow : Window
{
    private readonly IntPtr _source;
    private IntPtr _thumbnail;
    private readonly DispatcherTimer _watch;

    public MirrorWindow(IntPtr source)
    {
        _source = source;
        Title = Loc.F("Mirror: {0}", WindowTools.Title(source));
        Width = 640;
        Height = 400;
        Background = Brushes.Black;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeChanged += (_, _) => UpdateThumbnail();
        MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) SetForegroundWindow(_source); };

        var menu = new System.Windows.Controls.ContextMenu();
        var top = new System.Windows.Controls.MenuItem { Header = Loc.T("Always on top"), IsCheckable = true };
        top.Click += (_, _) => Topmost = top.IsChecked;
        var close = new System.Windows.Controls.MenuItem { Header = Loc.T("Close mirror") };
        close.Click += (_, _) => Close();
        menu.Items.Add(top);
        menu.Items.Add(close);
        ContextMenu = menu;

        _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watch.Tick += (_, _) =>
        {
            if (!IsWindow(_source)) { Close(); return; }
            UpdateThumbnail();   // the source may have been resized
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (DwmRegisterThumbnail(hwnd, _source, out _thumbnail) != 0)
        {
            Close();
            return;
        }
        UpdateThumbnail();
        _watch.Start();
    }

    /// <summary>Opens a mirror of <paramref name="source"/> next to the mouse pointer.</summary>
    public static void Open(IntPtr source)
    {
        if (source == IntPtr.Zero) return;
        var window = new MirrorWindow(source);
        GetCursorPos(out var p);
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(hwnd, IntPtr.Zero, p.X + 20, p.Y + 20, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        window.Show();
    }

    private void UpdateThumbnail()
    {
        if (_thumbnail == IntPtr.Zero) return;
        if (DwmQueryThumbnailSourceSize(_thumbnail, out var size) != 0 || size.cx <= 0 || size.cy <= 0) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        GetClientRect(hwnd, out var client);
        int w = client.Right, h = client.Bottom;
        if (w <= 0 || h <= 0) return;

        // Fit the source into the window, keeping its proportions.
        double scale = Math.Min((double)w / size.cx, (double)h / size.cy);
        int dw = (int)(size.cx * scale), dh = (int)(size.cy * scale);
        int dx = (w - dw) / 2, dy = (h - dh) / 2;

        var props = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = new RECT { Left = dx, Top = dy, Right = dx + dw, Bottom = dy + dh },
            opacity = 255,
            fVisible = true,
            fSourceClientAreaOnly = false,
        };
        DwmUpdateThumbnailProperties(_thumbnail, ref props);
    }

    protected override void OnClosed(EventArgs e)
    {
        _watch.Stop();
        if (_thumbnail != IntPtr.Zero) DwmUnregisterThumbnail(_thumbnail);
        _thumbnail = IntPtr.Zero;
        base.OnClosed(e);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    private const int DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;
    private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
