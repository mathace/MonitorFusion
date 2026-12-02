using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using MonitorFusion.App.Services;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Views;

/// <summary>
/// A transparent, click-through overlay that covers one monitor and draws
/// zone highlight rectangles during a window drag operation.
/// </summary>
public partial class ZoneOverlayWindow : Window
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int nIndex, int dwNewLong);

    private const int GWL_EXSTYLE       = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    // ── Brushes: the system accent colour, like FancyZones ─────────────────────
    private SolidColorBrush _normalFill = null!, _normalBorder = null!, _hoverFill = null!, _hoverBorder = null!;
    private static readonly SolidColorBrush _labelBrush = Frozen(Colors.White);

    private static SolidColorBrush Frozen(Color c)
    { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Re-reads the accent colour (it can change while the app runs).</summary>
    private void UpdateBrushes()
    {
        var accent = (Application.Current.TryFindResource("AccentFillColorDefaultBrush") as SolidColorBrush)?.Color
                     ?? Color.FromRgb(0x60, 0xCD, 0xFF);
        _normalFill   = Frozen(Color.FromArgb(0x30, accent.R, accent.G, accent.B));
        _normalBorder = Frozen(Color.FromArgb(0xB0, accent.R, accent.G, accent.B));
        _hoverFill    = Frozen(Color.FromArgb(0x70, accent.R, accent.G, accent.B));
        _hoverBorder  = Frozen(Color.FromArgb(0xFF, accent.R, accent.G, accent.B));
    }

    // ── Instance state ─────────────────────────────────────────────────────────
    private MonitorInfo? _monitor;
    private List<ZoneDefinition> _zones = new();
    private int _gapPx;
    private readonly Dictionary<string, Border> _zoneBorders = new();

    public ZoneOverlayWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Make the window fully click-through so it doesn't interfere with dragging
        var hwnd = new WindowInteropHelper(this).Handle;
        int ext  = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ext | WS_EX_TRANSPARENT);
    }

    // ── Public API ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Positions this window over <paramref name="monitor"/> and draws all zone rectangles.
    /// </summary>
    public void ShowForMonitor(MonitorInfo monitor, List<ZoneDefinition> zones, int gapPx = 0)
    {
        _monitor = monitor;
        _zones   = zones;
        _gapPx   = gapPx;
        UpdateBrushes();

        // Bounds are physical pixels; WPF sizes are DIPs. Place via Win32, draw in DIPs.
        PhysicalPlacement.Place(this, monitor.Bounds);
        Show();
        PhysicalPlacement.Place(this, monitor.Bounds);

        DrawZones();
    }

    /// <summary>
    /// Highlights the zone with <paramref name="zoneId"/> and dims all others.
    /// Pass <c>null</c> to clear all highlights.
    /// </summary>
    public void HighlightZone(string? zoneId)
        => HighlightZones(zoneId == null ? new HashSet<string>() : new HashSet<string> { zoneId });

    /// <summary>Highlights every zone in <paramref name="zoneIds"/> (a multi-zone selection) and dims the rest.</summary>
    public void HighlightZones(ISet<string> zoneIds)
    {
        foreach (var (id, border) in _zoneBorders)
        {
            bool on = zoneIds.Contains(id);
            border.Background   = on ? _hoverFill   : _normalFill;
            border.BorderBrush  = on ? _hoverBorder : _normalBorder;
            border.BorderThickness = on ? new Thickness(3) : new Thickness(2);
        }
    }

    /// <summary>
    /// Returns the zone that contains the given physical screen coordinates, or <c>null</c>.
    /// </summary>
    public ZoneDefinition? HitTest(int screenX, int screenY)
    {
        if (_monitor == null) return null;
        foreach (var zone in _zones)
            if (zone.HitTest(screenX, screenY, _monitor.WorkArea))
                return zone;
        return null;
    }

    // ── Drawing ────────────────────────────────────────────────────────────────

    private void DrawZones()
    {
        ZoneCanvas.Children.Clear();
        _zoneBorders.Clear();

        if (_monitor == null) return;

        double scale = PhysicalPlacement.Scale(_monitor);

        for (int i = 0; i < _zones.Count; i++)
        {
            var zone = _zones[i];

            // Zone rect in physical pixels within the work area, relative to this window
            // (which covers the whole monitor), converted to DIPs.
            // Drawn where the window will actually go, gap included.
            var (pl, pt, pw, ph) = zone.ToPixels(_monitor.WorkArea);
            var r = ZoneGap.Apply(new ScreenRect { Left = pl, Top = pt, Right = pl + pw, Bottom = pt + ph },
                                  _monitor.WorkArea, _gapPx);
            double x = (r.Left - _monitor.Bounds.Left) / scale;
            double y = (r.Top  - _monitor.Bounds.Top)  / scale;
            double w = r.Width / scale;
            double h = r.Height / scale;

            // Without a gap the zones touch; a small inset keeps their outlines apart.
            double pad = _gapPx > 0 ? 0 : 4;

            var label = new TextBlock
            {
                Text       = string.IsNullOrEmpty(zone.Name) ? (i + 1).ToString() : zone.Name,
                Foreground = _labelBrush,
                FontSize   = Math.Min(w, h) * 0.18,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment   = VerticalAlignment.Center,
                Effect = new DropShadowEffect
                    { Color = Colors.Black, BlurRadius = 6, ShadowDepth = 0, Opacity = 0.8 }
            };

            var border = new Border
            {
                Width           = w - pad * 2,
                Height          = h - pad * 2,
                Background      = _normalFill,
                BorderBrush     = _normalBorder,
                BorderThickness = new Thickness(2),
                CornerRadius    = new CornerRadius(8),
                Child           = label
            };

            Canvas.SetLeft(border, x + pad);
            Canvas.SetTop(border,  y + pad);
            ZoneCanvas.Children.Add(border);
            _zoneBorders[zone.Id] = border;
        }
    }
}
