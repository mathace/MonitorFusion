using MonitorFusion.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MonitorFusion.App.Services;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Views;

/// <summary>
/// The Alt+Tab panel: a tile per window with a live DWM preview and its title, centred on the
/// monitor (or split part) it belongs to. It never takes the keyboard: the keys arrive through
/// <see cref="AltTabService"/>'s hook while Alt is held.
/// </summary>
internal sealed class SwitcherWindow : Window
{
    private const double MaxThumbWidth = 300, MaxThumbHeight = 190, TitleHeight = 30, TilePadding = 8, TileGap = 6, TileBorder = 2;

    /// <summary>Space a tile takes besides its preview: padding, border and the gap to its neighbours.</summary>
    private const double TileChrome = 2 * TilePadding + 2 * TileBorder + TileGap;

    private readonly IReadOnlyList<SwitcherItem> _items;
    private readonly ScreenRect _area;
    private readonly MonitorInfo _monitor;
    private readonly List<Border> _tiles = new();
    private readonly List<Border> _thumbSlots = new();
    private readonly List<IntPtr> _thumbnails = new();
    private int _selected;

    /// <summary>Raised when a tile is clicked.</summary>
    public event Action<int>? TileClicked;

    public SwitcherWindow(IReadOnlyList<SwitcherItem> items, int selected, ScreenRect area, MonitorInfo monitor)
    {
        _items = items;
        _selected = selected;
        _area = area;
        _monitor = monitor;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        Content = BuildContent();
        SourceInitialized += (_, _) => OnHandle();
    }

    public int Selected => _selected;

    public void Select(int index)
    {
        if (_items.Count == 0) return;
        _selected = (index % _items.Count + _items.Count) % _items.Count;
        for (int i = 0; i < _tiles.Count; i++) Style(_tiles[i], i == _selected);
    }

    private FrameworkElement BuildContent()
    {
        var root = new Grid { Margin = new Thickness(14) };
        if (_items.Count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = Loc.T("No windows on this monitor"),
                Margin = new Thickness(24, 14, 24, 14),
                FontSize = 15,
                Foreground = Brush("TextFillColorSecondaryBrush"),
            });
            return root;
        }

        // Tile size: as large as fits, at most MaxThumb, in DIPs of the target monitor.
        double scale = PhysicalPlacement.Scale(_monitor);
        double areaW = _area.Width / scale * 0.88, areaH = _area.Height / scale * 0.8;
        double thumbW = MaxThumbWidth, thumbH = MaxThumbHeight;
        int columns = 1;
        for (double f = 1.0; f >= 0.35; f -= 0.05)
        {
            thumbW = MaxThumbWidth * f;
            thumbH = MaxThumbHeight * f;
            double tileW = thumbW + TileChrome, tileH = thumbH + TitleHeight + TileChrome;
            columns = Math.Max(1, Math.Min(_items.Count, (int)(areaW / tileW)));
            int rows = (int)Math.Ceiling(_items.Count / (double)columns);
            if (rows * tileH <= areaH) break;
        }

        var panel = new WrapPanel { Width = columns * (thumbW + TileChrome) };
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var slot = new Border { Width = thumbW, Height = thumbH };
            var title = new TextBlock
            {
                Text = item.Title,
                Width = thumbW,
                Height = TitleHeight,
                Padding = new Thickness(2, 7, 2, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 13,
                Foreground = Brush("TextFillColorPrimaryBrush"),
            };
            if (item.Minimized)
                slot.Child = new TextBlock
                {
                    Text = Loc.T("Minimized"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextFillColorTertiaryBrush"),
                };

            var stack = new StackPanel();
            stack.Children.Add(slot);
            stack.Children.Add(title);
            var tile = new Border
            {
                Child = stack,
                Padding = new Thickness(TilePadding),
                Margin = new Thickness(TileGap / 2),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(TileBorder),
                Cursor = Cursors.Hand,
            };
            int index = i;
            tile.MouseLeftButtonUp += (_, _) => TileClicked?.Invoke(index);
            tile.MouseEnter += (_, _) => Select(index);
            Style(tile, i == _selected);
            panel.Children.Add(tile);
            _tiles.Add(tile);
            _thumbSlots.Add(slot);
        }
        root.Children.Add(panel);
        return root;
    }

    private void Style(Border tile, bool selected)
    {
        if (selected)
        {
            tile.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
            tile.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        }
        else
        {
            tile.BorderBrush = Brushes.Transparent;
            tile.Background = Brushes.Transparent;
        }
    }

    private Brush Brush(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    /// <summary>Sizes the window to its content and centres it on the area, in physical pixels.</summary>
    public void ShowCentred()
    {
        double scale = PhysicalPlacement.Scale(_monitor);
        var content = (FrameworkElement)Content;
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        int w = (int)Math.Ceiling(content.DesiredSize.Width * scale);
        int h = (int)Math.Ceiling(content.DesiredSize.Height * scale);
        int x = _area.Left + (_area.Width - w) / 2, y = _area.Top + (_area.Height - h) / 2;

        Show();
        PhysicalPlacement.Place(this, x, y, w, h);
        Dispatcher.BeginInvoke(PlaceThumbnails, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnHandle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        int corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
    }

    /// <summary>Live previews, drawn by DWM into each tile's preview slot.</summary>
    private void PlaceThumbnails()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Minimized) continue;   // DWM has nothing to show for a minimized window
            if (DwmRegisterThumbnail(hwnd, _items[i].Handle, out var thumb) != 0) continue;
            _thumbnails.Add(thumb);
            if (DwmQueryThumbnailSourceSize(thumb, out var size) != 0 || size.cx <= 0 || size.cy <= 0) continue;

            var slot = _thumbSlots[i];
            var topLeft = slot.TransformToAncestor(this).Transform(new Point(0, 0));
            double sx = topLeft.X * dpi, sy = topLeft.Y * dpi, sw = slot.ActualWidth * dpi, sh = slot.ActualHeight * dpi;
            double fit = Math.Min(sw / size.cx, sh / size.cy);
            int dw = (int)(size.cx * fit), dh = (int)(size.cy * fit);
            int dx = (int)(sx + (sw - dw) / 2), dy = (int)(sy + (sh - dh) / 2);

            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY,
                rcDestination = new RECT { Left = dx, Top = dy, Right = dx + dw, Bottom = dy + dh },
                opacity = 255,
                fVisible = true,
            };
            DwmUpdateThumbnailProperties(thumb, ref props);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var t in _thumbnails) DwmUnregisterThumbnail(t);
        _thumbnails.Clear();
        base.OnClosed(e);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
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

    private const int DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
}
