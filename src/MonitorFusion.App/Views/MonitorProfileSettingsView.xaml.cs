using MonitorFusion.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MonitorFusion.App.Services;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace MonitorFusion.App.Views;

/// <summary>
/// Display arrangement, per-display mode settings and saved display profiles
/// (laid out like Windows Display settings).
/// </summary>
public partial class MonitorProfileSettingsView : UserControl
{
    private List<MonitorInfo> _monitors = new();
    private readonly MonitorArrangementCanvas _arrangementCanvas = new();

    public MonitorProfileSettingsView()
    {
        InitializeComponent();
        ArrangementBorder.Child = _arrangementCanvas;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    public void Refresh()
    {
        _monitors = App.MonitorService.GetAllMonitors();
        var settings = App.SettingsService.Load();

        int count = _monitors.Count;
        MonitorCountLabel.Text = count == 0
            ? Loc.T("No displays detected.")
            : count == 1
                ? Loc.F("{0} display connected. Changes here are applied through Windows, exactly like in Display settings.", count)
                : Loc.F("{0} displays connected. Changes here are applied through Windows, exactly like in Display settings.", count);

        BuildMonitorCards(_monitors, settings.MonitorNicknames);
        LoadProfiles();
        _arrangementCanvas.SetData(_monitors, settings.MonitorNicknames);
    }

    // ─── Status ───────────────────────────────────────────────────────────────

    private void ShowStatus(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }

    // ─── Per-display cards ────────────────────────────────────────────────────

    private void BuildMonitorCards(List<MonitorInfo> monitors, Dictionary<string, string> nicknames)
    {
        MonitorCardsPanel.Children.Clear();
        foreach (var monitor in monitors)
        {
            MonitorKey.TryGet(nicknames, monitor, out var customName);
            MonitorCardsPanel.Children.Add(CreateMonitorCard(monitor, customName ?? ""));
        }
    }

    private static string OrientationName(int o) => o switch
    {
        1 => Loc.T("Portrait"),
        2 => Loc.T("Landscape (flipped)"),
        3 => Loc.T("Portrait (flipped)"),
        _ => Loc.T("Landscape"),
    };

    private static TextBlock Themed(TextBlock tb, string brushKey)
    {
        tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return tb;
    }

    private UIElement CreateMonitorCard(MonitorInfo monitor, string customName)
    {
        // Header: "1  Odyssey G95NC  [Primary]" + one line of facts
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(Themed(new TextBlock
        {
            Text = $"{monitor.DisplayNumber}  {(string.IsNullOrEmpty(customName) ? monitor.FriendlyName : customName)}",
            FontWeight = FontWeights.SemiBold,
        }, "TextFillColorPrimaryBrush"));
        if (monitor.IsPrimary)
        {
            var badge = new Border
            {
                Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(6, 1, 6, 1),
                CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Themed(new TextBlock { Text = Loc.T("Primary"), FontSize = 12 }, "TextFillColorSecondaryBrush"),
            };
            badge.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            badge.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
            titleRow.Children.Add(badge);
        }

        string dpiText = monitor.DpiScale > 0 ? Loc.F("{0:0}% scale", monitor.DpiScale) : Loc.T("scale unknown");
        var header = new StackPanel
        {
            Children =
            {
                titleRow,
                Themed(new TextBlock
                {
                    Text = $"{monitor.Width} × {monitor.Height}  ·  {monitor.RefreshRate} Hz  ·  {dpiText}  ·  {OrientationName(monitor.Orientation)}",
                    FontSize = 12, Margin = new Thickness(0, 2, 0, 0),
                }, "TextFillColorSecondaryBrush"),
            }
        };

        var expander = new CardExpander
        {
            Header = header,
            Icon = new SymbolIcon { Symbol = SymbolRegular.Desktop24 },
            Margin = new Thickness(0, 0, 0, 4),
            Content = CreateConfigPanel(monitor, customName),
        };
        return expander;
    }

    /// <summary>One labelled row inside a display's expander: label on the left, control on the right.</summary>
    private static Grid SettingRow(string label, UIElement control, string? description = null)
    {
        var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Themed(new TextBlock { Text = Loc.T(label) }, "TextFillColorPrimaryBrush"));
        if (description != null)
            text.Children.Add(Themed(new TextBlock { Text = Loc.T(description), FontSize = 12, TextWrapping = TextWrapping.Wrap },
                "TextFillColorSecondaryBrush"));
        row.Children.Add(text);

        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        return row;
    }

    private StackPanel CreateConfigPanel(MonitorInfo monitor, string customName)
    {
        var panel = new StackPanel { Margin = new Thickness(40, 0, 0, 0) };

        // Label shown instead of the model name in this app
        var nicknameBox = new Wpf.Ui.Controls.TextBox
        {
            Text = customName, Width = 280, PlaceholderText = monitor.FriendlyName, Tag = monitor,
        };
        nicknameBox.LostFocus += Nickname_LostFocus;
        panel.Children.Add(SettingRow("Name in MonitorFusion", nicknameBox, "Leave empty to use the model name"));

        // Resolution & refresh rate
        var modes = App.MonitorService.GetAvailableModes(monitor.DeviceId);
        var modeCombo = new ComboBox { Width = 280 };
        int selectedModeIdx = -1;
        for (int mi = 0; mi < modes.Count; mi++)
        {
            var mode = modes[mi];
            modeCombo.Items.Add($"{mode.Width} × {mode.Height}  ·  {mode.RefreshRate} Hz");
            if (selectedModeIdx < 0 && mode.Width == monitor.Width && mode.Height == monitor.Height &&
                mode.RefreshRate == monitor.RefreshRate)
                selectedModeIdx = mi;
        }
        modeCombo.SelectedIndex = selectedModeIdx >= 0 ? selectedModeIdx : 0;
        panel.Children.Add(SettingRow("Resolution and refresh rate", modeCombo));

        // Orientation
        var orientCombo = new ComboBox { Width = 280 };
        foreach (var o in new[] { "Landscape", "Portrait", "Landscape (flipped)", "Portrait (flipped)" })
            orientCombo.Items.Add(Loc.T(o));
        orientCombo.SelectedIndex = Math.Clamp(monitor.Orientation, 0, 3);
        panel.Children.Add(SettingRow("Orientation", orientCombo));

        // Actions
        var identifyBtn = new Wpf.Ui.Controls.Button { Content = Loc.T("Identify"), Tag = monitor.Index, Margin = new Thickness(0, 0, 8, 0) };
        identifyBtn.Click += IdentifyMonitor_Click;

        var primaryBtn = new Wpf.Ui.Controls.Button
        {
            Content = monitor.IsPrimary ? Loc.T("Primary display") : Loc.T("Make primary"),
            IsEnabled = !monitor.IsPrimary,
            Margin = new Thickness(0, 0, 8, 0),
        };
        primaryBtn.Click += (_, _) =>
        {
            var (ok, msg) = App.MonitorProfileService.ApplyMonitorSettings(
                monitor.DeviceId, monitor.Width, monitor.Height, monitor.RefreshRate,
                monitor.Orientation, setPrimary: true);
            if (ok) { Refresh(); ShowStatus(Loc.T("Primary display changed"), Loc.F("{0} is now the primary display.", monitor.FriendlyName)); }
            else ShowStatus(Loc.T("Could not change the primary display"), msg, InfoBarSeverity.Error);
        };

        var applyBtn = new Wpf.Ui.Controls.Button { Content = Loc.T("Apply"), Appearance = ControlAppearance.Primary, MinWidth = 96 };
        applyBtn.Click += (_, _) =>
        {
            int modeIdx = modeCombo.SelectedIndex;
            if (modeIdx < 0 || modeIdx >= modes.Count) return;
            var mode = modes[modeIdx];

            var (ok, msg) = App.MonitorProfileService.ApplyMonitorSettings(
                monitor.DeviceId, mode.Width, mode.Height, mode.RefreshRate,
                orientCombo.SelectedIndex, setPrimary: false);
            if (ok) { ShowStatus(Loc.T("Display settings applied"), Loc.F("{0}: {1} × {2} at {3} Hz.", monitor.FriendlyName, mode.Width, mode.Height, mode.RefreshRate)); Refresh(); }
            else ShowStatus(Loc.T("Could not apply the display settings"), msg, InfoBarSeverity.Error);
        };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 4),
            Children = { identifyBtn, primaryBtn, applyBtn },
        };
        panel.Children.Add(actions);
        return panel;
    }

    private void Nickname_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox box || box.Tag is not MonitorInfo monitor) return;

        var settings = App.SettingsService.Load();
        var name = box.Text.Trim();
        if (string.IsNullOrEmpty(name))
            MonitorKey.Remove(settings.MonitorNicknames, monitor);
        else
            MonitorKey.Set(settings.MonitorNicknames, monitor, name);

        App.SettingsService.Save(settings);
        _arrangementCanvas.SetData(_monitors, settings.MonitorNicknames);
    }

    private void IdentifyMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int idx }) return;
        var monitor = _monitors.FirstOrDefault(m => m.Index == idx);
        if (monitor == null) return;

        var settings = App.SettingsService.Load();
        MonitorKey.TryGet(settings.MonitorNicknames, monitor, out var customName);
        IdentifyOverlay.Show(monitor, string.IsNullOrEmpty(customName) ? null : customName);
    }

    // ─── Profiles ─────────────────────────────────────────────────────────────

    private void LoadProfiles()
    {
        var profiles = App.SettingsService.Load().MonitorProfiles.ToList();
        ProfilesList.ItemsSource = profiles;
        NoProfilesLabel.Visibility = profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        string name = NewProfileNameBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            NewProfileNameBox.Focus();
            return;
        }

        try
        {
            App.MonitorProfileService.SaveCurrentProfile(name);
            NewProfileNameBox.Text = string.Empty;
            LoadProfiles();
            ShowStatus(Loc.T("Profile saved"), Loc.F("'{0}' remembers the current setup of {1} display(s).", name, _monitors.Count));
        }
        catch (Exception ex)
        {
            ShowStatus(Loc.T("Could not save the profile"), ex.Message, InfoBarSeverity.Error);
        }
    }

    private void ProfileLinks_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string name }) return;
        new ProfileLinksDialog(name) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void ApplyProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string profileName }) return;

        var (success, message) = App.MonitorProfileService.ApplyProfile(profileName);
        if (success) { ShowStatus(Loc.T("Profile applied"), Loc.F("'{0}' is active.", profileName)); Refresh(); }
        else ShowStatus(Loc.T("Could not apply the profile"), message, InfoBarSeverity.Error);
    }

    private async void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string profileName }) return;
        if (!await Dialogs.ConfirmAsync("Delete profile", Loc.F("Delete the display profile '{0}'?", profileName), "Delete")) return;

        App.MonitorProfileService.DeleteProfile(profileName);
        LoadProfiles();
    }

    private void ApplyLayout_Click(object sender, RoutedEventArgs e)
    {
        var positions = _arrangementCanvas.GetCurrentPositions();
        if (positions.Count == 0) return;

        var (ok, msg) = App.MonitorProfileService.ApplyMonitorPositions(positions);
        if (ok) { ShowStatus(Loc.T("Arrangement applied"), Loc.T("Windows now uses the new display positions.")); Refresh(); }
        else ShowStatus(Loc.T("Could not apply the arrangement"), msg, InfoBarSeverity.Error);
    }
}

/// <summary>
/// Draggable monitor arrangement. Uses FrameworkElement + DrawingVisual (proven WPF
/// pattern) so ArrangeOverride always provides the correct size. Monitors are hit-tested
/// manually and dragged by tracking their current canvas Rects.
/// </summary>
internal class MonitorArrangementCanvas : FrameworkElement
{
    private readonly DrawingVisual _dv = new();
    private readonly VisualCollection _visuals;

    private List<MonitorInfo> _monitors = [];
    private Dictionary<string, string> _nicknames = [];

    // Scale / origin — recomputed in ArrangeOverride
    private double _scale, _ox, _oy;
    private int _minLeft, _minTop;

    // Current canvas-space rects for each monitor (DeviceId → Rect)
    private readonly Dictionary<string, Rect> _rects = [];

    // Drag state
    private string? _dragId;
    private Point   _dragOffset;   // mouse position relative to rect top-left

    private static readonly Typeface _tf = new(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface _tfBold = new(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>Theme brush by key (follows light/dark mode and the accent colour).</summary>
    private Brush ThemeBrush(string key, Color fallback)
        => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
    private const double SnapThreshold = 40;

    public MonitorArrangementCanvas()
    {
        _visuals = new VisualCollection(this);
        _visuals.Add(_dv);
    }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    // Accept all hits so mouse events fire even over transparent areas
    protected override HitTestResult HitTestCore(PointHitTestParameters p)
        => new PointHitTestResult(this, p.HitPoint);

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 560 : available.Width;

        if (_monitors.Count > 0)
        {
            int totalVW = _monitors.Max(m => m.Bounds.Right) - _monitors.Min(m => m.Bounds.Left);
            if (totalVW <= 0) totalVW = _monitors.Sum(m => Math.Max(m.Width, 1));

            int totalVH = _monitors.Max(m => m.Bounds.Bottom) - _monitors.Min(m => m.Bounds.Top);

            // Sum of all monitor heights (worst-case: all stacked vertically)
            int totalStackH = _monitors.Sum(m => m.Height);

            const double pad = 12;
            double scaleW = (w - pad * 2) / totalVW;

            // Tall enough to show current layout AND to drag monitors into a full vertical stack
            double currentLayoutH = totalVH  * scaleW + pad * 2;
            double fullStackH     = totalStackH * scaleW + pad * 2;
            // Leave some room below the current layout for dragging a display underneath,
            // but not the full stacked height (very tall for a 32:9 monitor plus another).
            double ideal = Math.Min(fullStackH, currentLayoutH + 60);

            return new Size(w, Math.Clamp(ideal, 160, 480));
        }
        return new Size(w, 200);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        BuildRects(finalSize.Width, finalSize.Height);
        Redraw(finalSize.Width, finalSize.Height);
        return finalSize;
    }

    public void SetData(List<MonitorInfo> monitors, Dictionary<string, string> nicknames)
    {
        _monitors  = monitors;
        _nicknames = nicknames;
        _rects.Clear();
        _dragId = null;
        InvalidateMeasure();  // recalculates ideal height from new monitor layout
        InvalidateArrange();  // redraws with correct size
    }

    // ── Coordinate helpers ────────────────────────────────────────────────────

    private void BuildRects(double w, double h)
    {
        _rects.Clear();
        if (w < 10 || h < 10 || _monitors.Count == 0) return;

        _minLeft = _monitors.Min(m => m.Bounds.Left);
        _minTop  = _monitors.Min(m => m.Bounds.Top);
        int totalW = _monitors.Max(m => m.Bounds.Right)  - _minLeft;
        int totalH = _monitors.Max(m => m.Bounds.Bottom) - _minTop;

        if (totalW == 0) totalW = _monitors.Sum(m => Math.Max(m.Width,  1));
        if (totalH == 0) totalH = _monitors.Max(m => Math.Max(m.Height, 1));
        if (totalW == 0 || totalH == 0) return;

        const double pad = 12;
        // Scale width-limited so vertical space is available for stacking
        _scale = Math.Min((w - pad * 2) / totalW, (h - pad * 2) / totalH);
        _ox    = pad + (w - pad * 2 - totalW * _scale) / 2;
        _oy    = pad; // top-anchor: keep vertical space free for dragging downward

        double fallbackX = 0;
        foreach (var mon in _monitors)
        {
            int bLeft = mon.Bounds.Left == mon.Bounds.Right ? (int)fallbackX : mon.Bounds.Left;
            fallbackX += Math.Max(mon.Width, 1);

            double cx = _ox + (bLeft - _minLeft) * _scale;
            double cy = _oy + (mon.Bounds.Top - _minTop) * _scale;
            double cw = Math.Max(mon.Width  * _scale, 60);
            double ch = Math.Max(mon.Height * _scale, 40);

            _rects[mon.DeviceId] = new Rect(cx, cy, cw, ch);
        }
    }

    public List<(string DeviceId, int X, int Y)> GetCurrentPositions()
    {
        if (_rects.Count == 0 || _scale == 0) return [];

        var raw = _rects.Select(kv => (
            kv.Key,
            rx: (int)Math.Round((kv.Value.X - _ox) / _scale) + _minLeft,
            ry: (int)Math.Round((kv.Value.Y - _oy) / _scale) + _minTop
        )).ToList();

        int minX = raw.Min(p => p.rx);
        int minY = raw.Min(p => p.ry);
        return raw.Select(p => (p.Key, p.rx - minX, p.ry - minY)).ToList();
    }

    // ── Rendering ─────────────────────────────────────────────────────────────

    private void Redraw(double w = 0, double h = 0)
    {
        if (w == 0) w = ActualWidth;
        if (h == 0) h = ActualHeight;

        using var dc = _dv.RenderOpen();
        if (w < 10 || h < 10 || _rects.Count == 0) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (var mon in _monitors)
        {
            if (!_rects.TryGetValue(mon.DeviceId, out var r)) continue;

            bool dragging = mon.DeviceId == _dragId;
            var bg = dragging
                ? ThemeBrush("ControlFillColorSecondaryBrush", Color.FromRgb(0x3A, 0x3A, 0x3A))
                : ThemeBrush("ControlFillColorDefaultBrush", Color.FromRgb(0x2D, 0x2D, 0x2D));
            var border = mon.IsPrimary || dragging
                ? ThemeBrush("AccentFillColorDefaultBrush", Color.FromRgb(0x60, 0xCD, 0xFF))
                : ThemeBrush("ControlStrokeColorSecondaryBrush", Color.FromRgb(0x50, 0x50, 0x50));
            var pen = new Pen(border, mon.IsPrimary || dragging ? 2 : 1);
            pen.Freeze();

            // Inset by half the pen so touching displays keep a visible gap
            var box = new Rect(r.X + 1.5, r.Y + 1.5, Math.Max(0, r.Width - 3), Math.Max(0, r.Height - 3));
            dc.DrawRoundedRectangle(bg, pen, box, 4, 4);

            MonitorKey.TryGet(_nicknames, mon, out var nick);
            string label = !string.IsNullOrEmpty(nick) ? $"{mon.DisplayNumber}  {nick}" : mon.DisplayNumber.ToString();
            var primaryText = ThemeBrush("TextFillColorPrimaryBrush", Colors.White);
            var secondaryText = ThemeBrush("TextFillColorSecondaryBrush", Color.FromRgb(0xC8, 0xC8, 0xC8));
            double big = Math.Clamp(r.Height * 0.22, 12, 28);

            var ft = new FormattedText(label,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, _tfBold, big, primaryText, dpi)
            {
                MaxTextWidth = Math.Max(r.Width - 6, 1),
                Trimming     = TextTrimming.CharacterEllipsis
            };

            if (r.Height > 36)
            {
                var sub = new FormattedText($"{mon.Width} × {mon.Height}",
                    System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, _tf, Math.Clamp(big * 0.5, 11, 13),
                    secondaryText, dpi);
                double totalH2 = ft.Height + sub.Height + 2;
                double ly = r.Y + (r.Height - totalH2) / 2;
                dc.DrawText(ft,  new Point(r.X + (r.Width - ft.Width)  / 2, ly));
                dc.DrawText(sub, new Point(r.X + (r.Width - sub.Width) / 2, ly + ft.Height + 2));
            }
            else
            {
                dc.DrawText(ft, new Point(r.X + (r.Width - ft.Width) / 2,
                                          r.Y + (r.Height - ft.Height) / 2));
            }
        }
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // ── Mouse interaction ─────────────────────────────────────────────────────

    private string? HitTest(Point p)
    {
        // Draw-order: last drawn = topmost visually; check in reverse
        foreach (var mon in _monitors.AsEnumerable().Reverse())
            if (_rects.TryGetValue(mon.DeviceId, out var r) && r.Contains(p))
                return mon.DeviceId;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);

        if (_dragId != null && e.LeftButton == MouseButtonState.Pressed)
        {
            var r = _rects[_dragId];
            double nx = Math.Clamp(p.X - _dragOffset.X, 0, ActualWidth  - r.Width);
            double ny = Math.Clamp(p.Y - _dragOffset.Y, 0, ActualHeight - r.Height);
            _rects[_dragId] = new Rect(nx, ny, r.Width, r.Height);
            Cursor = Cursors.SizeAll;
            Redraw();
        }
        else
        {
            Cursor = HitTest(p) != null ? Cursors.SizeAll : Cursors.Arrow;
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        var p  = e.GetPosition(this);
        var id = HitTest(p);
        if (id == null) return;

        _dragId     = id;
        var r       = _rects[id];
        _dragOffset = new Point(p.X - r.X, p.Y - r.Y);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_dragId == null || e.ChangedButton != MouseButton.Left) return;
        Snap(_dragId);
        _dragId = null;
        ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
        Redraw();
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_dragId == null) Cursor = Cursors.Arrow;
    }

    private void Snap(string id)
    {
        var r = _rects[id];

        // Find the globally best X snap and best Y snap independently across all neighbors.
        double snapX = r.X, snapY = r.Y;
        double bestXDist = SnapThreshold, bestYDist = SnapThreshold;

        foreach (var (oid, o) in _rects)
        {
            if (oid == id) continue;

            // Candidate X positions: flush-right-of, flush-left-of, left-align, right-align
            foreach (double xc in new[] { o.Right, o.X - r.Width, o.X, o.Right - r.Width })
            {
                double d = Math.Abs(xc - r.X);
                if (d < bestXDist) { bestXDist = d; snapX = xc; }
            }

            // Candidate Y positions: flush-below, flush-above, top-align, bottom-align
            foreach (double yc in new[] { o.Bottom, o.Y - r.Height, o.Y, o.Bottom - r.Height })
            {
                double d = Math.Abs(yc - r.Y);
                if (d < bestYDist) { bestYDist = d; snapY = yc; }
            }
        }

        double dl = bestXDist < SnapThreshold ? snapX : r.X;
        double dt = bestYDist < SnapThreshold ? snapY : r.Y;

        // Clamp to canvas before overlap resolver so pushes don't escape bounds
        dl = Math.Clamp(dl, 0, ActualWidth  - r.Width);
        dt = Math.Clamp(dt, 0, ActualHeight - r.Height);

        // Resolve any remaining overlaps. Try all 4 push directions in penetration order
        // and use the first one that actually produces a non-overlapping position.
        // Using positive-area overlap (WPF IntersectsWith fires on shared edges too).
        bool changed = true;
        for (int pass = 0; pass < 8 && changed; pass++)
        {
            changed = false;
            foreach (var (oid, o) in _rects)
            {
                if (oid == id) continue;

                double overlapX = Math.Min(dl + r.Width, o.Right)  - Math.Max(dl, o.X);
                double overlapY = Math.Min(dt + r.Height, o.Bottom) - Math.Max(dt, o.Y);
                if (overlapX <= 0 || overlapY <= 0) continue;

                // Build candidate positions ordered by minimum penetration (try smallest push first)
                (double, double)[] candidates = overlapX <= overlapY
                    ? new[]
                    {
                        (dl < o.X ? o.X - r.Width : o.Right, dt),   // X push (min)
                        (dl, dt < o.Y ? o.Y - r.Height : o.Bottom),  // Y push (fallback)
                        (dl < o.X ? o.Right : o.X - r.Width, dt),    // X push opposite
                        (dl, dt < o.Y ? o.Bottom : o.Y - r.Height),  // Y push opposite
                    }
                    : new[]
                    {
                        (dl, dt < o.Y ? o.Y - r.Height : o.Bottom),  // Y push (min)
                        (dl < o.X ? o.X - r.Width : o.Right, dt),   // X push (fallback)
                        (dl, dt < o.Y ? o.Bottom : o.Y - r.Height),  // Y push opposite
                        (dl < o.X ? o.Right : o.X - r.Width, dt),    // X push opposite
                    };

                foreach (var (cdl, cdt) in candidates)
                {
                    double ndl = Math.Clamp(cdl, 0, ActualWidth  - r.Width);
                    double ndt = Math.Clamp(cdt, 0, ActualHeight - r.Height);
                    double ox = Math.Min(ndl + r.Width, o.Right)  - Math.Max(ndl, o.X);
                    double oy = Math.Min(ndt + r.Height, o.Bottom) - Math.Max(ndt, o.Y);
                    if (ox <= 0 || oy <= 0)
                    {
                        dl = ndl; dt = ndt;
                        changed = true;
                        break;
                    }
                }
            }
        }

        _rects[id] = new Rect(dl, dt, r.Width, r.Height);
    }
}
