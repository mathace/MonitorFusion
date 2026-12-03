using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// MonitorFusion's own screen saver, chosen per monitor: a clock (which moves a little every
/// minute, so nothing burns in), black, a picture slideshow or the dimmed desktop. It starts
/// after a set idle time, never while a full-screen program is in front, and ends at the
/// first key press or mouse movement. It runs inside MonitorFusion, independently of the
/// Windows screen saver setting.
/// </summary>
internal sealed class ScreenSaverService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private readonly DispatcherTimer _idlePoll;
    private readonly DispatcherTimer _inputPoll;
    private readonly List<Window> _windows = new();
    private uint _inputAtStart;
    private DateTime _startedAt;

    public bool IsRunning => _windows.Count > 0;

    public ScreenSaverService(MonitorDetectionService monitorService)
    {
        _monitorService = monitorService;
        _idlePoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _idlePoll.Tick += (_, _) => CheckIdle();
        _inputPoll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(150) };
        _inputPoll.Tick += (_, _) => CheckInput();
    }

    public void Configure(ScreenSaverSettings settings)
    {
        if (settings.Enabled) _idlePoll.Start();
        else _idlePoll.Stop();
    }

    public void Dispose()
    {
        _idlePoll.Stop();
        Stop(lockIfSet: false);
    }

    private void CheckIdle()
    {
        if (IsRunning) return;
        var settings = App.SettingsService.Load().ScreenSaver;
        if (!settings.Enabled || IdleMinutes() < settings.IdleMinutes) return;
        if (settings.SkipWhenFullScreen && FullScreenAppRunning()) return;
        Start();
    }

    /// <summary>Starts the screen saver now (also "Start screen saver" in the tray menu).</summary>
    public void Start()
    {
        if (IsRunning) return;
        var settings = App.SettingsService.Load().ScreenSaver;
        foreach (var monitor in _monitorService.GetAllMonitors())
        {
            var config = MonitorKey.TryGet(settings.Monitors, monitor, out var c) ? c : new ScreenSaverMonitor();
            if (config.Kind == ScreenSaverKind.Nothing) continue;
            var window = CreateWindow(monitor, config);
            window.Show();
            PhysicalPlacement.Place(window, monitor.Bounds);
            _windows.Add(window);
        }
        if (_windows.Count == 0) return;
        _startedAt = DateTime.UtcNow;
        _inputAtStart = LastInput();
        _inputPoll.Start();
    }

    private void CheckInput()
    {
        // The first second is ignored, so the click that started it does not end it again.
        if ((DateTime.UtcNow - _startedAt).TotalSeconds < 1) { _inputAtStart = LastInput(); return; }
        if (LastInput() != _inputAtStart) Stop(lockIfSet: true);
    }

    public void Stop(bool lockIfSet)
    {
        _inputPoll.Stop();
        if (_windows.Count == 0) return;
        foreach (var w in _windows) w.Close();
        _windows.Clear();
        if (lockIfSet && App.SettingsService.Load().ScreenSaver.LockWhenItEnds) LockWorkStation();
    }

    // ── Windows ─────────────────────────────────────────────────────────────

    private static Window CreateWindow(MonitorInfo monitor, ScreenSaverMonitor config)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            ShowActivated = false,
            Background = Brushes.Black,
            Cursor = Cursors.None,
        };
        var grid = new Grid();
        window.Content = grid;

        switch (config.Kind)
        {
            case ScreenSaverKind.Clock:
                AddClock(window, grid);
                break;
            case ScreenSaverKind.Slideshow:
                AddSlideshow(window, grid, config);
                break;
            case ScreenSaverKind.DimmedDesktop:
                grid.Children.Add(new Image { Source = Capture(monitor.Bounds), Stretch = Stretch.Fill, Opacity = 0.3 });
                break;
        }
        return window;
    }

    private static void AddClock(Window window, Grid grid)
    {
        var time = new TextBlock { FontSize = 120, FontWeight = FontWeights.Light, Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8)) };
        var date = new TextBlock { FontSize = 26, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)), Margin = new Thickness(6, 0, 0, 0) };
        var font = new FontFamily("Segoe UI Variable Display, Segoe UI");
        time.FontFamily = date.FontFamily = font;
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        stack.Children.Add(time);
        stack.Children.Add(date);
        grid.Children.Add(stack);

        var random = new Random();
        void Update(bool move)
        {
            var now = DateTime.Now;
            time.Text = now.ToString("t");
            date.Text = now.ToString("dddd, d MMMM");
            if (!move || grid.ActualWidth <= 0) return;
            // A new place every minute, anywhere on the monitor.
            stack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double maxX = Math.Max(0, grid.ActualWidth - stack.DesiredSize.Width), maxY = Math.Max(0, grid.ActualHeight - stack.DesiredSize.Height);
            stack.Margin = new Thickness(random.NextDouble() * maxX, random.NextDouble() * maxY, 0, 0);
        }
        int lastMinute = -1;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            int minute = DateTime.Now.Minute;
            Update(move: minute != lastMinute);
            lastMinute = minute;
        };
        window.Loaded += (_, _) => { Update(move: true); timer.Start(); };
        window.Closed += (_, _) => timer.Stop();
    }

    private static void AddSlideshow(Window window, Grid grid, ScreenSaverMonitor config)
    {
        var pictures = Directory.Exists(config.Folder)
            ? Directory.EnumerateFiles(config.Folder, "*.*", SearchOption.AllDirectories)
                .Where(f => new[] { ".jpg", ".jpeg", ".png", ".bmp", ".webp" }.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(_ => Guid.NewGuid()).ToList()
            : new List<string>();
        if (pictures.Count == 0)
        {
            grid.Children.Add(new TextBlock { Text = Loc.T("No pictures in the chosen folder"), Foreground = Brushes.Gray, FontSize = 22,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return;
        }

        var front = new Image { Stretch = Stretch.Uniform };
        var back = new Image { Stretch = Stretch.Uniform, Opacity = 0 };
        grid.Children.Add(front);
        grid.Children.Add(back);
        int index = 0;

        BitmapImage? Load(string path)
        {
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.UriSource = new Uri(path);
                b.DecodePixelWidth = 3840;
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        }

        void Next()
        {
            var picture = Load(pictures[index++ % pictures.Count]);
            if (picture == null) return;
            back.Source = picture;
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.2));
            fade.Completed += (_, _) => { front.Source = back.Source; back.BeginAnimation(UIElement.OpacityProperty, null); back.Opacity = 0; };
            back.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        front.Source = Load(pictures[index++ % pictures.Count]);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(config.SlideSeconds, 3, 600)) };
        timer.Tick += (_, _) => Next();
        window.Loaded += (_, _) => timer.Start();
        window.Closed += (_, _) => timer.Stop();
    }

    private static BitmapSource Capture(ScreenRect r)
    {
        using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, bmp.Size);
        IntPtr h = bmp.GetHbitmap();
        try { return Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
        finally { DeleteObject(h); }
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    private static uint LastInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.dwTime : 0;
    }

    private static double IdleMinutes() => unchecked((uint)Environment.TickCount - LastInput()) / 60000.0;

    /// <summary>A full-screen game, video or presentation is in front (what Windows uses to hold back notifications).</summary>
    private static bool FullScreenAppRunning()
        => SHQueryUserNotificationState(out int state) == 0 && state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;

    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    private const int QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;
}
