using MonitorFusion.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MonitorFusion.App.Services;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

/// <summary>
/// A live copy of a whole monitor or a part of the screen, for example the G9's left part on
/// the Dell. It is copied with GDI a few times a second at the window's own size, and the
/// window keeps itself out of the copy, so it never shows itself recursively.
/// </summary>
public sealed class ScreenMirrorWindow : Window
{
    private readonly ScreenRect _source;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly DispatcherTimer _timer;
    private WriteableBitmap? _bitmap;

    public ScreenMirrorWindow(ScreenRect source, string title)
    {
        _source = source;
        Title = Loc.F("Mirror: {0}", title);
        Background = Brushes.Black;
        ShowActivated = false;
        Content = _image;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        // Start at a quarter of the source, keeping its proportions.
        double aspect = (double)source.Width / Math.Max(1, source.Height);
        Width = Math.Clamp(source.Width / 4.0, 320, 1200);
        Height = Width / aspect + 32;

        var menu = new ContextMenu();
        var top = new MenuItem { Header = Loc.T("Always on top"), IsCheckable = true };
        top.Click += (_, _) => Topmost = top.IsChecked;
        var fps = new MenuItem { Header = Loc.T("Smoother (more CPU)"), IsCheckable = true };
        fps.Click += (_, _) => _timer!.Interval = TimeSpan.FromMilliseconds(fps.IsChecked ? 33 : 100);
        var close = new MenuItem { Header = Loc.T("Close mirror") };
        close.Click += (_, _) => Close();
        menu.Items.Add(top);
        menu.Items.Add(fps);
        menu.Items.Add(close);
        ContextMenu = menu;

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => Capture();
        SourceInitialized += (_, _) =>
        {
            // Leave this window out of every screen copy (Windows 10 2004 and later).
            SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WDA_EXCLUDEFROMCAPTURE);
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>Copies the source into a bitmap the size of the image area (physical pixels).</summary>
    private void Capture()
    {
        if (WindowState == WindowState.Minimized || !IsVisible) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = Math.Max(16, (int)Math.Min(_source.Width, ActualWidth * dpi));
        int h = Math.Max(16, (int)Math.Round(w * (double)_source.Height / _source.Width));

        if (_bitmap == null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
        {
            _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
            _image.Source = _bitmap;
        }

        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr memory = CreateCompatibleDC(screen);
        var info = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        IntPtr dib = CreateDIBSection(memory, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = SelectObject(memory, dib);
        try
        {
            SetStretchBltMode(memory, HALFTONE);
            StretchBlt(memory, 0, 0, w, h, screen, _source.Left, _source.Top, _source.Width, _source.Height, SRCCOPY);
            _bitmap.WritePixels(new Int32Rect(0, 0, w, h), bits, w * h * 4, w * 4);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(dib);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Opens a mirror of <paramref name="source"/> next to the mouse pointer.</summary>
    public static void Open(ScreenRect source, string title)
    {
        var window = new ScreenMirrorWindow(source, title);
        GetCursorPos(out var p);
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(hwnd, IntPtr.Zero, p.X + 20, p.Y + 20, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        window.Show();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        public int bmiColors;
    }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private const int HALFTONE = 4;
    private const uint SRCCOPY = 0x00CC0020, WDA_EXCLUDEFROMCAPTURE = 0x11;
    private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

/// <summary>
/// Picks a rectangle on one monitor: shows a still copy of that monitor full screen (an opaque
/// window, so it stays fast at 7680 px) and lets the user drag out the area. Esc cancels.
/// </summary>
public sealed class AreaPickerWindow : Window
{
    private readonly MonitorInfo _monitor;
    private readonly Canvas _canvas = new();
    private readonly System.Windows.Shapes.Rectangle _box = new() { Stroke = Brushes.White, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Visibility = Visibility.Collapsed };
    private Point _start;
    private bool _dragging;

    /// <summary>The chosen area in physical pixels, or null when cancelled.</summary>
    public ScreenRect? Result { get; private set; }

    public AreaPickerWindow(MonitorInfo monitor)
    {
        _monitor = monitor;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;

        var shot = CaptureMonitor(monitor.Bounds);
        _canvas.Background = new ImageBrush(shot) { Stretch = Stretch.Fill };
        var dim = new System.Windows.Shapes.Rectangle { Fill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), IsHitTestVisible = false };
        dim.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth)) { Source = _canvas });
        dim.SetBinding(HeightProperty, new System.Windows.Data.Binding(nameof(ActualHeight)) { Source = _canvas });
        var hint = new TextBlock
        {
            Text = Loc.T("Drag over the area to mirror · Esc to cancel"),
            Foreground = Brushes.White, FontSize = 18, Margin = new Thickness(24),
            Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), Padding = new Thickness(12, 6, 12, 8),
        };
        _canvas.Children.Add(dim);
        _canvas.Children.Add(_box);
        _canvas.Children.Add(hint);
        Content = _canvas;

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        MouseLeftButtonDown += (_, e) =>
        {
            _start = e.GetPosition(_canvas);
            _dragging = true;
            CaptureMouse();
            _box.Visibility = Visibility.Visible;
            Update(_start);
        };
        MouseMove += (_, e) => { if (_dragging) Update(e.GetPosition(_canvas)); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            var end = e.GetPosition(_canvas);
            double scaleX = _monitor.Bounds.Width / Math.Max(1, _canvas.ActualWidth), scaleY = _monitor.Bounds.Height / Math.Max(1, _canvas.ActualHeight);
            int x1 = (int)(Math.Min(_start.X, end.X) * scaleX), y1 = (int)(Math.Min(_start.Y, end.Y) * scaleY);
            int x2 = (int)(Math.Max(_start.X, end.X) * scaleX), y2 = (int)(Math.Max(_start.Y, end.Y) * scaleY);
            if (x2 - x1 >= 32 && y2 - y1 >= 32)
                Result = new ScreenRect { Left = _monitor.Bounds.Left + x1, Top = _monitor.Bounds.Top + y1, Right = _monitor.Bounds.Left + x2, Bottom = _monitor.Bounds.Top + y2 };
            Close();
        };
        Loaded += (_, _) => { PhysicalPlacement.Place(this, _monitor.Bounds); Activate(); Focus(); };
    }

    private void Update(Point now)
    {
        Canvas.SetLeft(_box, Math.Min(_start.X, now.X));
        Canvas.SetTop(_box, Math.Min(_start.Y, now.Y));
        _box.Width = Math.Abs(now.X - _start.X);
        _box.Height = Math.Abs(now.Y - _start.Y);
    }

    private static BitmapSource CaptureMonitor(ScreenRect r)
    {
        using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
            g.CopyFromScreen(r.Left, r.Top, 0, 0, bmp.Size);
        IntPtr h = bmp.GetHbitmap();
        try { return Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
        finally { DeleteObject(h); }
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}
