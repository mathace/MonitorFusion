using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MonitorFusion.App.Services;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

/// <summary>
/// MonitorFusion's taskbar for one monitor: Start button, pinned programs and the windows on
/// that monitor (grouped by program if wanted, with live previews), a clock and a "show
/// desktop" strip that only affects this monitor. It reserves its edge like the Windows
/// taskbar (or hides itself until the pointer touches the edge) and never takes the keyboard
/// focus, so clicking a button switches straight to the window.
/// </summary>
public sealed class TaskbarWindow : Window
{
    public MonitorInfo Monitor { get; }

    private readonly TaskbarSettings _settings;
    private readonly bool _vertical;
    private readonly double _scale;
    private readonly StackPanel _buttons;
    private readonly TextBlock _time = new(), _date = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _autoHide = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private List<string> _pinned;
    private List<TaskbarItem> _items = new();
    private IntPtr _foreground;
    private PreviewPopup? _preview;
    private readonly List<IntPtr> _minimizedByShowDesktop = new();
    private bool _hidden;
    private DateTime _pointerLeft = DateTime.MaxValue;
    private uint _appBarMessage;
    private bool _appBarRegistered;

    private int Thickness => (int)Math.Round(Math.Clamp(_settings.Height, 28, 100) * _scale);

    public TaskbarWindow(MonitorInfo monitor, TaskbarSettings settings)
    {
        Monitor = monitor;
        _settings = settings;
        _pinned = settings.Pinned.ToList();
        _vertical = settings.Position is "Left" or "Right";
        _scale = PhysicalPlacement.Scale(monitor);

        Title = Loc.T("MonitorFusion taskbar");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

        _buttons = new StackPanel { Orientation = _vertical ? Orientation.Vertical : Orientation.Horizontal };
        Content = BuildLayout();

        _clock.Tick += (_, _) => UpdateClock();
        _autoHide.Tick += (_, _) => CheckAutoHide();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        };
        Loaded += (_, _) =>
        {
            if (settings.AutoHide) { Collapse(); _autoHide.Start(); }
            else RegisterAppBar();
            UpdateClock();
            _clock.Start();
        };
        Closed += (_, _) =>
        {
            _clock.Stop();
            _autoHide.Stop();
            _preview?.Close();
            UnregisterAppBar();
        };
    }

    // ── Layout ──────────────────────────────────────────────────────────────

    private FrameworkElement BuildLayout()
    {
        var dock = new DockPanel { LastChildFill = true };
        var line = new Border { BorderThickness = _vertical ? new Thickness(0) : new Thickness(0, 1, 0, 0) };
        line.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        line.Child = dock;

        if (_settings.ShowStartButton)
        {
            var start = MakeButton(StartGlyph(), Loc.T("Start"));
            start.Click += (_, _) => PressWinKey();
            DockPanel.SetDock(start, _vertical ? Dock.Top : Dock.Left);
            dock.Children.Add(start);
        }

        // Right / bottom end: clock and the show-desktop strip
        var end = new StackPanel { Orientation = _vertical ? Orientation.Vertical : Orientation.Horizontal };
        DockPanel.SetDock(end, _vertical ? Dock.Bottom : Dock.Right);
        if (_settings.ShowClock)
        {
            var clock = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            _time.HorizontalAlignment = _date.HorizontalAlignment = HorizontalAlignment.Right;
            _time.FontSize = 12;
            _date.FontSize = 12;
            _time.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            _date.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            clock.Children.Add(_time);
            if (!_vertical) clock.Children.Add(_date);
            end.Children.Add(clock);
        }
        if (_settings.ShowDesktopButton)
        {
            var strip = new Button
            {
                Width = _vertical ? double.NaN : 8, Height = _vertical ? 8 : double.NaN,
                Background = Brushes.Transparent, BorderThickness = new Thickness(1, 0, 0, 0), Focusable = false,
                ToolTip = Loc.T("Show the desktop on this monitor"), Cursor = Cursors.Hand,
            };
            strip.SetResourceReference(BorderBrushProperty, "CardStrokeColorDefaultBrush");
            strip.Click += (_, _) => ToggleShowDesktop();
            end.Children.Add(strip);
        }
        dock.Children.Add(end);

        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = _vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = _vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled,
            Content = _buttons,
            Focusable = false,
        };
        dock.Children.Add(scroll);
        return line;
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        _time.Text = now.ToString("t");
        _date.Text = now.ToString("d");
    }

    private static FrameworkElement StartGlyph()
    {
        var grid = new UniformGrid { Rows = 2, Columns = 2, Width = 16, Height = 16 };
        for (int i = 0; i < 4; i++)
        {
            var r = new Border { Margin = new Thickness(0.8), CornerRadius = new CornerRadius(1) };
            r.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
            grid.Children.Add(r);
        }
        return grid;
    }

    private Button MakeButton(object content, string tooltip)
    {
        var button = new Button
        {
            Content = content,
            ToolTip = tooltip,
            Focusable = false,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(2, 3, 2, 3),
            MinWidth = 40,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
        };
        return button;
    }

    // ── Buttons ─────────────────────────────────────────────────────────────

    private sealed record Group(string Program, List<TaskbarItem> Windows, bool Pinned);

    internal void UpdatePinned(List<string> pinned) => _pinned = pinned.ToList();

    /// <summary>Redraws the buttons for the windows on this monitor.</summary>
    internal void ShowWindows(List<TaskbarItem> items, IntPtr foreground)
    {
        _items = items;
        _foreground = foreground;
        _buttons.Children.Clear();

        IEnumerable<Group> groups;
        if (_settings.GroupButtons)
        {
            // Pinned programs first (in pin order, even without windows), then the others.
            var byProgram = items.GroupBy(i => string.IsNullOrEmpty(i.ProgramPath) ? i.Handle.ToString() : i.ProgramPath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var list = _pinned.Select(p => new Group(p, byProgram.GetValueOrDefault(p) ?? new List<TaskbarItem>(), true)).ToList();
            list.AddRange(byProgram.Where(kv => !_pinned.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                .Select(kv => new Group(kv.Key, kv.Value, false)));
            groups = list;
        }
        else
        {
            groups = _pinned.Select(p => new Group(p, new List<TaskbarItem>(), true))
                .Concat(items.Select(i => new Group(i.ProgramPath, new List<TaskbarItem> { i }, false)));
        }

        foreach (var g in groups) _buttons.Children.Add(BuildGroupButton(g));
    }

    private FrameworkElement BuildGroupButton(Group group)
    {
        var first = group.Windows.FirstOrDefault();
        bool active = group.Windows.Any(w => w.Handle == _foreground);
        var icon = new Image
        {
            Source = first != null ? WindowIcons.ForWindow(first.Handle, group.Program) : WindowIcons.ForFile(group.Program),
            Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(icon);
        if (!_settings.IconsOnly && !_vertical && first != null)
        {
            var title = new TextBlock
            {
                Text = first.Title, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12,
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, first.Minimized ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
            row.Children.Add(title);
        }
        if (group.Windows.Count > 1)
        {
            var count = new TextBlock { Text = group.Windows.Count.ToString(), FontSize = 10, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            count.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            row.Children.Add(count);
        }

        // Running indicator: a short line under (or beside) the button, longer for the active window.
        var indicator = new Border
        {
            Height = _vertical ? 14 : 3, Width = _vertical ? 3 : (active ? 18 : 8), CornerRadius = new CornerRadius(1.5),
            HorizontalAlignment = _vertical ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            VerticalAlignment = _vertical ? VerticalAlignment.Center : VerticalAlignment.Bottom,
            Visibility = group.Windows.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        indicator.SetResourceReference(Border.BackgroundProperty, active ? "AccentFillColorDefaultBrush" : "TextFillColorTertiaryBrush");

        var content = new Grid();
        content.Children.Add(row);
        content.Children.Add(indicator);

        var button = MakeButton(content, first?.Title ?? Path.GetFileNameWithoutExtension(group.Program));
        if (active) button.SetResourceReference(BackgroundProperty, "SubtleFillColorSecondaryBrush");
        button.Click += (_, _) => GroupClicked(group, button);
        button.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) Launch(group.Program); };
        button.MouseEnter += (_, _) => SchedulePreview(group, button);
        button.MouseLeave += (_, _) => _preview?.LeaveSoon();
        button.ContextMenu = BuildMenu(group);
        return button;
    }

    private void GroupClicked(Group group, Button button)
    {
        if (group.Windows.Count == 0) { Launch(group.Program); return; }
        if (group.Windows.Count == 1)
        {
            var w = group.Windows[0];
            if (w.Handle == _foreground && !w.Minimized) ShowWindow(w.Handle, SW_MINIMIZE);
            else Activate(w.Handle);
            return;
        }
        ShowPreview(group, button, force: true);   // pick one of several
    }

    private ContextMenu BuildMenu(Group group)
    {
        var menu = new ContextMenu();
        foreach (var w in group.Windows)
        {
            var item = new MenuItem { Header = w.Title.Length > 60 ? w.Title[..57] + "…" : w.Title };
            var h = w.Handle;
            item.Click += (_, _) => Activate(h);
            menu.Items.Add(item);
        }
        if (group.Windows.Count > 0) menu.Items.Add(new Separator());

        if (File.Exists(group.Program))
        {
            var open = new MenuItem { Header = Loc.T("New window") };
            open.Click += (_, _) => Launch(group.Program);
            menu.Items.Add(open);
            bool pinned = _pinned.Contains(group.Program, StringComparer.OrdinalIgnoreCase);
            var pin = new MenuItem { Header = pinned ? Loc.T("Unpin from MonitorFusion taskbars") : Loc.T("Pin to MonitorFusion taskbars") };
            pin.Click += (_, _) => App.TaskbarService.TogglePin(group.Program);
            menu.Items.Add(pin);
        }
        if (group.Windows.Count > 0)
        {
            var close = new MenuItem { Header = group.Windows.Count > 1 ? Loc.T("Close all windows") : Loc.T("Close window") };
            close.Click += (_, _) => { foreach (var w in group.Windows) PostMessage(w.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); };
            menu.Items.Add(close);
        }
        return menu;
    }

    private static void Launch(string program)
    {
        if (!File.Exists(program)) return;
        try { Process.Start(new ProcessStartInfo(program) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Brings a window to the front (restoring it if minimized). Allowed: the user just clicked our bar.</summary>
    internal static void Activate(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        if (!SetForegroundWindow(hwnd) || GetForegroundWindow() != hwnd) SwitchToThisWindow(hwnd, true);
    }

    private void ToggleShowDesktop()
    {
        if (_minimizedByShowDesktop.Count > 0)
        {
            foreach (var h in _minimizedByShowDesktop.AsEnumerable().Reverse())
                if (IsWindow(h) && IsIconic(h)) ShowWindow(h, SW_SHOWNOACTIVATE);
            _minimizedByShowDesktop.Clear();
            return;
        }
        foreach (var w in _items.Where(i => !i.Minimized))
        {
            ShowWindow(w.Handle, SW_MINIMIZE);
            _minimizedByShowDesktop.Add(w.Handle);
        }
    }

    private static void PressWinKey()
    {
        var inputs = new INPUT[2];
        inputs[0] = new INPUT { type = 1, ki = new KEYBDINPUT { wVk = 0x5B } };
        inputs[1] = new INPUT { type = 1, ki = new KEYBDINPUT { wVk = 0x5B, dwFlags = 2 } };
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    // ── Previews ────────────────────────────────────────────────────────────

    private DispatcherTimer? _previewDelay;

    private void SchedulePreview(Group group, Button button)
    {
        if (!_settings.ShowPreviews || group.Windows.Count == 0) return;
        _preview?.StayOpen();
        _previewDelay?.Stop();
        _previewDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_preview?.IsVisible == true ? 60 : 450) };
        _previewDelay.Tick += (_, _) =>
        {
            _previewDelay?.Stop();
            if (button.IsMouseOver) ShowPreview(group, button, force: false);
        };
        _previewDelay.Start();
    }

    private void ShowPreview(Group group, Button button, bool force)
    {
        if (group.Windows.Count == 0 || (!force && !_settings.ShowPreviews)) return;
        _preview?.Close();
        _preview = new PreviewPopup(group.Windows, Monitor);
        var p = button.PointToScreen(new Point(0, 0));   // physical pixels (the app is Per-Monitor aware)
        var size = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
        _preview.ShowNear(new ScreenRect { Left = (int)p.X, Top = (int)p.Y, Right = (int)size.X, Bottom = (int)size.Y }, _settings.Position);
    }

    // ── Auto-hide ───────────────────────────────────────────────────────────

    private void Collapse()
    {
        _hidden = true;
        Place(2);
        ((FrameworkElement)Content).Visibility = Visibility.Hidden;
    }

    private void Expand()
    {
        _hidden = false;
        ((FrameworkElement)Content).Visibility = Visibility.Visible;
        Place(Thickness);
    }

    private void CheckAutoHide()
    {
        GetCursorPos(out var c);
        var b = Monitor.Bounds;
        if (!b.Contains(c.X, c.Y)) { if (!_hidden) LeaveCheck(); return; }
        bool atEdge = _settings.Position switch
        {
            "Top" => c.Y <= b.Top + 1,
            "Left" => c.X <= b.Left + 1,
            "Right" => c.X >= b.Right - 2,
            _ => c.Y >= b.Bottom - 2,
        };
        if (_hidden && atEdge) Expand();
        else if (!_hidden) LeaveCheck();
    }

    private void LeaveCheck()
    {
        if (IsMouseOver || _preview?.IsMouseOver == true || ContextMenuOpen()) { _pointerLeft = DateTime.MaxValue; return; }
        if (_pointerLeft == DateTime.MaxValue) _pointerLeft = DateTime.UtcNow;
        else if ((DateTime.UtcNow - _pointerLeft).TotalMilliseconds > 700) { _pointerLeft = DateTime.MaxValue; Collapse(); }
    }

    private bool ContextMenuOpen() => _buttons.Children.OfType<Button>().Any(b => b.ContextMenu?.IsOpen == true);

    // ── Edge placement ──────────────────────────────────────────────────────

    private RECT EdgeRect(int thickness)
    {
        var b = Monitor.Bounds;
        return _settings.Position switch
        {
            "Top" => new RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Top + thickness },
            "Left" => new RECT { Left = b.Left, Top = b.Top, Right = b.Left + thickness, Bottom = b.Bottom },
            "Right" => new RECT { Left = b.Right - thickness, Top = b.Top, Right = b.Right, Bottom = b.Bottom },
            _ => new RECT { Left = b.Left, Top = b.Bottom - thickness, Right = b.Right, Bottom = b.Bottom },
        };
    }

    private void Place(int thickness)
    {
        var r = EdgeRect(thickness);
        PhysicalPlacement.Place(this, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    private uint Edge => _settings.Position switch { "Top" => 1u, "Left" => 0u, "Right" => 2u, _ => 3u };

    private void RegisterAppBar()
    {
        var data = NewData();
        if (!_appBarRegistered)
        {
            _appBarMessage = RegisterWindowMessage("MonitorFusion.TaskbarAppBar");
            data.uCallbackMessage = _appBarMessage;
            _appBarRegistered = SHAppBarMessage(ABM_NEW, ref data) != 0;
        }
        if (!_appBarRegistered) { Place(Thickness); return; }

        data.uEdge = Edge;
        data.rc = EdgeRect(Thickness);
        SHAppBarMessage(ABM_QUERYPOS, ref data);
        // Keep our thickness from wherever Windows put the bar (e.g. above a Windows taskbar).
        int t = Thickness;
        switch (Edge)
        {
            case 1: data.rc.Bottom = data.rc.Top + t; break;
            case 0: data.rc.Right = data.rc.Left + t; break;
            case 2: data.rc.Left = data.rc.Right - t; break;
            default: data.rc.Top = data.rc.Bottom - t; break;
        }
        SHAppBarMessage(ABM_SETPOS, ref data);
        PhysicalPlacement.Place(this, data.rc.Left, data.rc.Top, data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top);
    }

    private void UnregisterAppBar()
    {
        if (!_appBarRegistered) return;
        var data = NewData();
        SHAppBarMessage(ABM_REMOVE, ref data);
        _appBarRegistered = false;
    }

    private APPBARDATA NewData() => new() { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = new WindowInteropHelper(this).Handle };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_appBarRegistered && msg == _appBarMessage && wParam.ToInt32() == ABN_POSCHANGED) RegisterAppBar();
        return IntPtr.Zero;
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA { public uint cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public int type; public KEYBDINPUT ki; private readonly long _pad; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr hwnd, bool altTab);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    private const int ABN_POSCHANGED = 1;
    private const int SW_MINIMIZE = 6, SW_SHOWNOACTIVATE = 4, SW_RESTORE = 9;
    private const uint WM_CLOSE = 0x0010;
}

/// <summary>Live previews of one program's windows above (or beside) its taskbar button; click one to switch to it.</summary>
internal sealed class PreviewPopup : Window
{
    private const double ThumbWidth = 220, ThumbHeight = 130;
    private readonly List<TaskbarItem> _windows;
    private readonly MonitorInfo _monitor;
    private readonly List<(Border Slot, IntPtr Thumb)> _thumbs = new();
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(350) };

    public PreviewPopup(List<TaskbarItem> windows, MonitorInfo monitor)
    {
        _windows = windows.Take(6).ToList();
        _monitor = monitor;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        foreach (var w in _windows)
        {
            var slot = new Border { Width = ThumbWidth, Height = ThumbHeight };
            var title = new TextBlock { Text = w.Title, Width = ThumbWidth, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            var stack = new StackPanel();
            stack.Children.Add(title);
            stack.Children.Add(slot);
            var tile = new Border { Child = stack, Padding = new Thickness(8), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            var h = w.Handle;
            tile.MouseLeftButtonUp += (_, _) => { TaskbarWindow.Activate(h); Close(); };
            row.Children.Add(tile);
            _thumbs.Add((slot, IntPtr.Zero));
        }
        Content = row;
        SizeToContent = SizeToContent.WidthAndHeight;
        MouseEnter += (_, _) => StayOpen();
        MouseLeave += (_, _) => LeaveSoon();
        _leave.Tick += (_, _) => { _leave.Stop(); if (!IsMouseOver) Close(); };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(hwnd, -20).ToInt64();
            SetWindowLongPtr(hwnd, -20, new IntPtr(ex | 0x80 | 0x08000000));
            int corner = 2;
            DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
        };
        Closed += (_, _) => { foreach (var (_, t) in _thumbs) if (t != IntPtr.Zero) DwmUnregisterThumbnail(t); };
    }

    public void StayOpen() => _leave.Stop();
    public void LeaveSoon() { _leave.Stop(); _leave.Start(); }

    /// <summary>Opens next to the button rectangle (physical pixels), inside the monitor.</summary>
    public void ShowNear(ScreenRect button, string position)
    {
        Show();
        UpdateLayout();
        var hwnd = new WindowInteropHelper(this).Handle;
        GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top, gap = 6;
        int x = button.Left + button.Width / 2 - w / 2, y = button.Top - h - gap;
        if (position == "Top") y = button.Bottom + gap;
        if (position == "Left") { x = button.Right + gap; y = button.Top; }
        if (position == "Right") { x = button.Left - w - gap; y = button.Top; }
        var b = _monitor.Bounds;
        x = Math.Clamp(x, b.Left, Math.Max(b.Left, b.Right - w));
        y = Math.Clamp(y, b.Top, Math.Max(b.Top, b.Bottom - h));
        SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, 0x1 | 0x10 | 0x40);
        Dispatcher.BeginInvoke(PlaceThumbnails, DispatcherPriority.Loaded);
    }

    private void PlaceThumbnails()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        for (int i = 0; i < _windows.Count; i++)
        {
            if (_windows[i].Minimized) continue;
            if (DwmRegisterThumbnail(hwnd, _windows[i].Handle, out var thumb) != 0) continue;
            _thumbs[i] = (_thumbs[i].Slot, thumb);
            if (DwmQueryThumbnailSourceSize(thumb, out var size) != 0 || size.cx <= 0 || size.cy <= 0) continue;
            var slot = _thumbs[i].Slot;
            var p = slot.TransformToAncestor(this).Transform(new Point(0, 0));
            double sw = slot.ActualWidth * dpi, sh = slot.ActualHeight * dpi;
            double f = Math.Min(sw / size.cx, sh / size.cy);
            int dw = (int)(size.cx * f), dh = (int)(size.cy * f);
            int dx = (int)(p.X * dpi + (sw - dw) / 2), dy = (int)(p.Y * dpi + (sh - dh) / 2);
            var props = new DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x1 | 0x4 | 0x8, rcDestination = new RECT { Left = dx, Top = dy, Right = dx + dw, Bottom = dy + dh }, opacity = 255, fVisible = true };
            DwmUpdateThumbnailProperties(thumb, ref props);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination, rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
