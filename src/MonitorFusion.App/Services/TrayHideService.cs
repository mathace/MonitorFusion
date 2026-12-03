using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using H.NotifyIcon;
using MonitorFusion.Core;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// "Minimize to tray": hides a window from the screen and the taskbar and shows its icon in
/// the notification area instead; clicking the icon brings the window back. Every hidden
/// window is shown again when MonitorFusion exits, so nothing is lost.
/// </summary>
internal sealed class TrayHideService : IDisposable
{
    private readonly Dictionary<IntPtr, TaskbarIcon> _hidden = new();
    private readonly DispatcherTimer _watch;

    public TrayHideService()
    {
        // A hidden window can still close itself (or its app can exit): drop its icon then.
        _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _watch.Tick += (_, _) =>
        {
            foreach (var hwnd in _hidden.Keys.Where(h => !IsWindow(h)).ToList())
                RemoveIcon(hwnd);
            if (_hidden.Count == 0) _watch.Stop();
        };
    }

    public int Count => _hidden.Count;

    /// <summary>Hides <paramref name="hwnd"/> into the notification area. Returns false for windows that cannot be hidden.</summary>
    public bool Hide(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _hidden.ContainsKey(hwnd) || !IsWindowVisible(hwnd)) return false;

        string title = WindowTools.Title(hwnd);
        var icon = new TaskbarIcon
        {
            Icon = IconOf(hwnd),
            ToolTipText = string.IsNullOrWhiteSpace(title) ? Loc.T("Hidden window") : Shorten(title),
            NoLeftClickDelay = true,
        };
        icon.TrayLeftMouseUp += (_, _) => Show(hwnd);

        var menu = new System.Windows.Controls.ContextMenu();
        var restore = new System.Windows.Controls.MenuItem { Header = Loc.T("Show window"), FontWeight = System.Windows.FontWeights.SemiBold };
        restore.Click += (_, _) => Show(hwnd);
        var showAll = new System.Windows.Controls.MenuItem { Header = Loc.T("Show all hidden windows") };
        showAll.Click += (_, _) => ShowAll();
        menu.Items.Add(restore);
        menu.Items.Add(showAll);
        icon.ContextMenu = menu;
        icon.CreateNow();

        ShowWindow(hwnd, SW_HIDE);
        _hidden[hwnd] = icon;
        _watch.Start();
        return true;
    }

    /// <summary>Brings a hidden window back and puts it in front.</summary>
    public void Show(IntPtr hwnd)
    {
        if (!_hidden.ContainsKey(hwnd)) return;
        RemoveIcon(hwnd);
        if (!IsWindow(hwnd)) return;
        ShowWindow(hwnd, IsIconic(hwnd) ? SW_RESTORE : SW_SHOW);
        SetForegroundWindow(hwnd);   // allowed: the user just clicked our icon
    }

    public void ShowAll()
    {
        foreach (var hwnd in _hidden.Keys.ToList())
        {
            RemoveIcon(hwnd);
            if (IsWindow(hwnd)) ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        }
    }

    /// <summary>Last resort when the app is going down hard: show the windows, leave the icons to Windows.</summary>
    public void EmergencyShowAll()
    {
        try { foreach (var hwnd in _hidden.Keys.ToArray()) ShowWindow(hwnd, SW_SHOWNOACTIVATE); }
        catch { }
    }

    private void RemoveIcon(IntPtr hwnd)
    {
        if (_hidden.Remove(hwnd, out var icon)) icon.Dispose();
    }

    public void Dispose()
    {
        ShowAll();
        _watch.Stop();
    }

    private static string Shorten(string s) => s.Length <= 60 ? s : s[..57] + "…";

    /// <summary>The window's own small icon, falling back to its class icon and then a generic one.</summary>
    private static Icon IconOf(IntPtr hwnd)
    {
        IntPtr h = SendMessageTimeout(hwnd, WM_GETICON, ICON_SMALL2);
        if (h == IntPtr.Zero) h = SendMessageTimeout(hwnd, WM_GETICON, ICON_SMALL);
        if (h == IntPtr.Zero) h = SendMessageTimeout(hwnd, WM_GETICON, ICON_BIG);
        if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICONSM);
        if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICON);
        try { return h != IntPtr.Zero ? (Icon)Icon.FromHandle(h).Clone() : SystemIcons.Application; }
        catch { return SystemIcons.Application; }
    }

    private static IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, int wParam)
        => SendMessageTimeout(hwnd, msg, new IntPtr(wParam), IntPtr.Zero, SMTO_ABORTIFHUNG, 200, out var result) == IntPtr.Zero
            ? IntPtr.Zero : result;

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);

    private const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, SW_SHOW = 5, SW_RESTORE = 9;
    private const uint WM_GETICON = 0x007F, SMTO_ABORTIFHUNG = 0x2;
    private const int ICON_SMALL = 0, ICON_BIG = 1, ICON_SMALL2 = 2;
    private const int GCLP_HICON = -14, GCLP_HICONSM = -34;
}
