using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace MonitorFusion.App.Views;

public partial class ZoneLayoutEditorView : UserControl
{
    /// <summary>Templates offered in the picker, in display order.</summary>
    private static readonly (string Tag, string Label)[] Templates =
    {
        ("HalvesH",       Loc.T("Two columns")),
        ("ThirdsH",       Loc.T("Three columns")),
        ("FourCols",      Loc.T("Four columns")),
        ("Ultrawide",     Loc.T("Focus centre")),
        ("MainSide",      Loc.T("Main + side")),
        ("CenterStacked", Loc.T("Centre + stacked sides")),
        ("Grid3x2",       Loc.T("Grid 3 × 2")),
        ("Quadrants",     Loc.T("Grid 2 × 2")),
        ("HalvesV",       Loc.T("Two rows")),
        ("ThirdsV",       Loc.T("Three rows")),
    };

    /// <summary>The system accent colour (zones are drawn in it, like FancyZones).</summary>
    private static Color Accent =>
        (Application.Current.TryFindResource("AccentFillColorDefaultBrush") as SolidColorBrush)?.Color
        ?? Color.FromRgb(0x60, 0xCD, 0xFF);

    private ZoneSettings _settings = new();
    private MonitorInfo? _selectedMonitor;
    // The mutable zone list for the selected monitor (being edited)
    private List<ZoneDefinition> _currentZones = new();
    private bool _loading = true; // controls raise change events while the page is built

    public ZoneLayoutEditorView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadSettings();
        PopulateMonitorCombo();
    }

    // ── Data loading ───────────────────────────────────────────────────────────

    private void LoadSettings()
    {
        _loading = true;
        _settings = App.SettingsService.Load().Zones;

        EnabledCheck.IsChecked  = _settings.Enabled;
        OverlayCheck.IsChecked  = _settings.ShowOverlayOnDrag;
        TaskbarsCheck.IsChecked = _settings.ShowZoneTaskbars;
        GapSlider.Value         = _settings.ZoneGap;

        foreach (ComboBoxItem item in TriggerCombo.Items)
        {
            if ((string)item.Tag == _settings.TriggerModifier)
            {
                TriggerCombo.SelectedItem = item;
                break;
            }
        }
        if (TriggerCombo.SelectedIndex < 0) TriggerCombo.SelectedIndex = 0;
        UpdateSpanHint();

        _loading = false;
    }

    private List<MonitorInfo> ConnectedMonitors()
        => MonitorCombo.Items.OfType<ComboBoxItem>()
            .Select(i => i.Tag).OfType<MonitorInfo>().ToList();

    private void PopulateMonitorCombo()
    {
        _loading = true;
        var monitors = App.MonitorService.GetAllMonitors();
        MonitorCombo.Items.Clear();
        foreach (var m in monitors)
        {
            var item = new ComboBoxItem
            {
                Content = m.IsPrimary
                    ? Loc.F("{0}  {1}  ·  {2} × {3}  ·  primary", m.DisplayNumber, m.FriendlyName, m.Width, m.Height)
                    : $"{m.DisplayNumber}  {m.FriendlyName}  ·  {m.Width} × {m.Height}",
                Tag     = m
            };
            MonitorCombo.Items.Add(item);
        }
        if (MonitorCombo.Items.Count > 0)
            MonitorCombo.SelectedIndex = 0;
        _loading = false;

        // SelectionChanged was suppressed by _loading above, so set monitor manually
        _selectedMonitor = (MonitorCombo.SelectedItem as ComboBoxItem)?.Tag as MonitorInfo;
        LoadZonesForSelectedMonitor();
    }

    private void LoadZonesForSelectedMonitor()
    {
        if (_selectedMonitor == null) return;

        var layout = ZoneLayout.FindFor(_settings.Layouts, _selectedMonitor, ConnectedMonitors());

        _currentZones = layout?.Zones
            .Select(z => new ZoneDefinition
            {
                Id = z.Id, Name = z.Name,
                LeftPct = z.LeftPct, TopPct = z.TopPct,
                WidthPct = z.WidthPct, HeightPct = z.HeightPct
            })
            .ToList() ?? new List<ZoneDefinition>();

        RebuildZoneList();
        DrawPreview();
        BuildTemplatePicker();
    }

    /// <summary>Template buttons with a miniature of each layout at the selected monitor's aspect ratio.</summary>
    private void BuildTemplatePicker()
    {
        PresetPanel.Children.Clear();
        double aspect = _selectedMonitor is { Width: > 0, Height: > 0 } m ? (double)m.Width / m.Height : 16.0 / 9;
        const double thumbW = 128;
        double thumbH = Math.Clamp(thumbW / aspect, 28, 80);

        foreach (var (tag, label) in Templates)
        {
            var canvas = new Canvas { Width = thumbW, Height = thumbH };
            foreach (var z in BuildPreset(tag))
            {
                var r = new Rectangle
                {
                    Width = Math.Max(0, z.WidthPct * thumbW - 2), Height = Math.Max(0, z.HeightPct * thumbH - 2),
                    RadiusX = 2, RadiusY = 2, StrokeThickness = 1,
                    Stroke = new SolidColorBrush(Accent),
                    Fill = new SolidColorBrush(Color.FromArgb(0x30, Accent.R, Accent.G, Accent.B)),
                };
                Canvas.SetLeft(r, z.LeftPct * thumbW + 1);
                Canvas.SetTop(r, z.TopPct * thumbH + 1);
                canvas.Children.Add(r);
            }

            var caption = new TextBlock
            {
                Text = label, FontSize = 12, Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

            var button = new Button
            {
                Tag = tag,
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 8, 8),
                Content = new StackPanel { Children = { canvas, caption } },
                ToolTip = label,
            };
            button.Click += Preset_Click;
            PresetPanel.Children.Add(button);
        }
    }

    // ── Zone list UI ───────────────────────────────────────────────────────────

    private void RebuildZoneList()
    {
        ZoneList.Items.Clear();
        NoZonesLabel.Visibility = _currentZones.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;

        ZoneHeaderRow.Visibility = _currentZones.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < _currentZones.Count; i++)
            ZoneList.Items.Add(BuildZoneRow(_currentZones[i], i));
    }

    private UIElement BuildZoneRow(ZoneDefinition zone, int index)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        foreach (var w in new[] { 36.0, -1, 84, 84, 84, 84, 44 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });

        // Zone number, matching the label in the preview
        var numberText = new TextBlock
        {
            Text = (index + 1).ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        numberText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var number = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Accent),
            Background = new SolidColorBrush(Color.FromArgb(0x30, Accent.R, Accent.G, Accent.B)),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Child = numberText,
        };

        var nameBox = MakeTextBox(zone.Name);
        nameBox.TextChanged += (_, _) => { zone.Name = nameBox.Text; DrawPreview(); };

        var leftBox   = MakePctBox(zone.LeftPct   * 100);
        var topBox    = MakePctBox(zone.TopPct    * 100);
        var widthBox  = MakePctBox(zone.WidthPct  * 100);
        var heightBox = MakePctBox(zone.HeightPct * 100);
        leftBox.TextChanged   += (_, _) => { if (TryParsePct(leftBox.Text,   out var v)) { zone.LeftPct   = v; DrawPreview(); } };
        topBox.TextChanged    += (_, _) => { if (TryParsePct(topBox.Text,    out var v)) { zone.TopPct    = v; DrawPreview(); } };
        widthBox.TextChanged  += (_, _) => { if (TryParsePct(widthBox.Text,  out var v)) { zone.WidthPct  = v; DrawPreview(); } };
        heightBox.TextChanged += (_, _) => { if (TryParsePct(heightBox.Text, out var v)) { zone.HeightPct = v; DrawPreview(); } };

        var deleteBtn = new Wpf.Ui.Controls.Button
        {
            Appearance = ControlAppearance.Transparent,
            Icon = new SymbolIcon { Symbol = SymbolRegular.Delete24 },
            ToolTip = Loc.T("Remove zone"),
            Margin = new Thickness(4, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        deleteBtn.Click += (_, _) => { _currentZones.Remove(zone); RebuildZoneList(); DrawPreview(); };

        UIElement[] cells = { number, nameBox, leftBox, topBox, widthBox, heightBox, deleteBtn };
        for (int c = 0; c < cells.Length; c++) { Grid.SetColumn(cells[c], c); grid.Children.Add(cells[c]); }
        return grid;
    }

    private static TextBox MakeTextBox(string text) => new()
    {
        Text = text,
        Margin = new Thickness(0, 0, 6, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    private static TextBox MakePctBox(double value)
    {
        var box = MakeTextBox(Math.Round(value, 1).ToString());
        box.TextAlignment = TextAlignment.Right;
        return box;
    }

    private static bool TryParsePct(string text, out double value)
    {
        if (double.TryParse(text, out value))
        {
            value = Math.Clamp(value / 100.0, 0.0, 1.0);
            return true;
        }
        return false;
    }

    // ── Canvas preview ─────────────────────────────────────────────────────────

    private void DrawPreview()
    {
        PreviewCanvas.Children.Clear();
        if (_selectedMonitor == null) return;

        int monW = _selectedMonitor.Width;
        int monH = _selectedMonitor.Height;
        if (monW <= 0 || monH <= 0) return;   // guard against uninitialized bounds

        // Use a fixed preview height; derive width from the monitor's true aspect ratio
        const double previewH = 180.0;
        double previewW = previewH * ((double)monW / monH);

        PreviewBorder.Width  = previewW;
        PreviewCanvas.Width  = previewW;
        PreviewCanvas.Height = previewH;

        // Same spacing as the real snap (gap scaled down to the preview), at least a hairline.
        double gapPreview = ZoneGap.ToPixels(_settings.ZoneGap, _selectedMonitor) * previewW / monW;
        double pad = Math.Max(3, gapPreview / 2);

        if (_currentZones.Count == 0)
        {
            var hint = new TextBlock
            {
                Text = Loc.T("No zones yet. Pick a template below or add a zone."),
                Width = previewW, TextAlignment = TextAlignment.Center,
            };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            Canvas.SetTop(hint, previewH / 2 - 10);
            PreviewCanvas.Children.Add(hint);
            return;
        }

        var color = Accent;
        for (int i = 0; i < _currentZones.Count; i++)
        {
            var zone = _currentZones[i];

            // Snap to whole pixels so adjacent zones share a crisp pixel boundary
            double x = Math.Round(zone.LeftPct   * previewW);
            double y = Math.Round(zone.TopPct    * previewH);
            double w = Math.Round(zone.WidthPct  * previewW);
            double h = Math.Round(zone.HeightPct * previewH);

            // Coloured filled rectangle with border
            var rect = new Rectangle
            {
                Width           = Math.Max(0, w - pad * 2),
                Height          = Math.Max(0, h - pad * 2),
                Fill            = new SolidColorBrush(Color.FromArgb(0x38, color.R, color.G, color.B)),
                Stroke          = new SolidColorBrush(color),
                StrokeThickness = 1.5,
                RadiusX = 4, RadiusY = 4
            };
            Canvas.SetLeft(rect, x + pad);
            Canvas.SetTop(rect,  y + pad);
            PreviewCanvas.Children.Add(rect);

            // Zone number label — always a short number, centered inside the rect via a Border
            var labelBorder = new Border
            {
                Width  = Math.Max(0, w - pad * 2),
                Height = Math.Max(0, h - pad * 2),
                Child  = new TextBlock
                {
                    Text                = (i + 1).ToString(),
                    FontSize            = Math.Clamp(Math.Min(w, h) * 0.28, 10, 36),
                    FontWeight          = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment   = VerticalAlignment.Center,
                    TextAlignment       = TextAlignment.Center
                }
            };
            ((TextBlock)labelBorder.Child).SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            Canvas.SetLeft(labelBorder, x + pad);
            Canvas.SetTop(labelBorder,  y + pad);
            PreviewCanvas.Children.Add(labelBorder);
        }
    }

    // ── Preset factory ─────────────────────────────────────────────────────────

    private static List<ZoneDefinition> BuildPreset(string tag) => tag switch
    {
        "HalvesH" => new List<ZoneDefinition>
        {
            Z("Left",  0,   0, 0.5, 1),
            Z("Right", 0.5, 0, 0.5, 1),
        },
        "HalvesV" => new List<ZoneDefinition>
        {
            Z("Top",    0, 0,   1, 0.5),
            Z("Bottom", 0, 0.5, 1, 0.5),
        },
        "ThirdsH" => new List<ZoneDefinition>
        {
            Z("Left",   0,      0, 1.0/3, 1),
            Z("Center", 1.0/3,  0, 1.0/3, 1),
            Z("Right",  2.0/3,  0, 1.0/3, 1),
        },
        "ThirdsV" => new List<ZoneDefinition>
        {
            Z("Top",    0, 0,      1, 1.0/3),
            Z("Middle", 0, 1.0/3,  1, 1.0/3),
            Z("Bottom", 0, 2.0/3,  1, 1.0/3),
        },
        "Quadrants" => new List<ZoneDefinition>
        {
            Z("Top-Left",     0,   0,   0.5, 0.5),
            Z("Top-Right",    0.5, 0,   0.5, 0.5),
            Z("Bottom-Left",  0,   0.5, 0.5, 0.5),
            Z("Bottom-Right", 0.5, 0.5, 0.5, 0.5),
        },
        "Ultrawide" => new List<ZoneDefinition>
        {
            Z("Left",   0,      0, 0.25, 1),
            Z("Center", 0.25,   0, 0.5,  1),
            Z("Right",  0.75,   0, 0.25, 1),
        },
        // ── Super-ultrawide (32:9, e.g. 7680×2160) ────────────────────────────
        "FourCols" => new List<ZoneDefinition>
        {
            Z("1", 0,    0, 0.25, 1),
            Z("2", 0.25, 0, 0.25, 1),
            Z("3", 0.5,  0, 0.25, 1),
            Z("4", 0.75, 0, 0.25, 1),
        },
        "MainSide" => new List<ZoneDefinition>
        {
            Z("Main", 0,     0, 2.0/3, 1),
            Z("Side", 2.0/3, 0, 1.0/3, 1),
        },
        "Grid3x2" => new List<ZoneDefinition>
        {
            Z("Top-Left",      0,     0,   1.0/3, 0.5),
            Z("Top-Center",    1.0/3, 0,   1.0/3, 0.5),
            Z("Top-Right",     2.0/3, 0,   1.0/3, 0.5),
            Z("Bottom-Left",   0,     0.5, 1.0/3, 0.5),
            Z("Bottom-Center", 1.0/3, 0.5, 1.0/3, 0.5),
            Z("Bottom-Right",  2.0/3, 0.5, 1.0/3, 0.5),
        },
        "CenterStacked" => new List<ZoneDefinition>
        {
            Z("Left Top",     0,    0,   0.25, 0.5),
            Z("Left Bottom",  0,    0.5, 0.25, 0.5),
            Z("Center",       0.25, 0,   0.5,  1),
            Z("Right Top",    0.75, 0,   0.25, 0.5),
            Z("Right Bottom", 0.75, 0.5, 0.25, 0.5),
        },
        "FocusSides" => new List<ZoneDefinition>
        {
            Z("Left Side",  0,    0, 0.25, 1),
            Z("Focus",      0.25, 0, 0.5,  1),
            Z("Right Side", 0.75, 0, 0.25, 1),
        },
        _ => new List<ZoneDefinition>()
    };

    // New zones get their names in the interface language; they are the user's to rename.
    private static ZoneDefinition Z(string name, double l, double t, double w, double h) =>
        new() { Name = Loc.T(name), LeftPct = l, TopPct = t, WidthPct = w, HeightPct = h };

    // ── Event handlers ─────────────────────────────────────────────────────────

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _selectedMonitor = (MonitorCombo.SelectedItem as ComboBoxItem)?.Tag as MonitorInfo;
        LoadZonesForSelectedMonitor();
    }

    private void RefreshMonitors_Click(object sender, RoutedEventArgs e)
        => PopulateMonitorCombo();

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMonitor == null) return;
        var tag = (string)((Button)sender).Tag;
        _currentZones = BuildPreset(tag);
        RebuildZoneList();
        DrawPreview();
    }

    private void AddCustomZone_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMonitor == null) return;
        _currentZones.Add(new ZoneDefinition
        {
            Name = Loc.F("Zone {0}", _currentZones.Count + 1),
            LeftPct = 0, TopPct = 0, WidthPct = 0.5, HeightPct = 0.5
        });
        RebuildZoneList();
        DrawPreview();
    }

    private void ClearZones_Click(object sender, RoutedEventArgs e)
    {
        _currentZones.Clear();
        RebuildZoneList();
        DrawPreview();
    }

    private void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SaveGlobalSettings();
        App.ZoneService.ReloadSettings();
        UpdateSpanHint();
        DrawPreview();
    }

    private void UpdateSpanHint()
    {
        string trigger = (TriggerCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "None";
        SpanHintText.Text = Loc.F("While dragging, hold {0} and move across zones; the window fills all of them when you let go.",
                                  ZoneSettings.SpanKeyFor(trigger));
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMonitor == null) return;

        SaveGlobalSettings();
        SaveLayoutForCurrentMonitor();

        App.ZoneService.ReloadSettings();

        StatusBar.Title = Loc.T("Layout saved");
        StatusBar.Message = _currentZones.Count == 0
            ? Loc.F("{0} has no zones now.", _selectedMonitor.FriendlyName)
            : Loc.F("{0} zones on {1}. Drag a window to try them.", _currentZones.Count, _selectedMonitor.FriendlyName);
        StatusBar.IsOpen = true;
    }

    private void SaveGlobalSettings()
    {
        var appSettings = App.SettingsService.Load();
        appSettings.Zones.Enabled          = EnabledCheck.IsChecked == true;
        appSettings.Zones.ShowOverlayOnDrag = OverlayCheck.IsChecked == true;
        appSettings.Zones.ShowZoneTaskbars  = TaskbarsCheck.IsChecked == true;
        appSettings.Zones.ZoneGap           = (int)GapSlider.Value;
        appSettings.Zones.TriggerModifier   =
            (TriggerCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "None";
        App.SettingsService.Save(appSettings);
        _settings = appSettings.Zones;
    }

    private void SaveLayoutForCurrentMonitor()
    {
        if (_selectedMonitor == null) return;

        var appSettings = App.SettingsService.Load();

        // Remove existing layout for this monitor (however it was identified when saved)
        var connected = ConnectedMonitors();
        ZoneLayout? existing;
        while ((existing = ZoneLayout.FindFor(appSettings.Zones.Layouts, _selectedMonitor, connected)) != null)
            appSettings.Zones.Layouts.Remove(existing);

        if (_currentZones.Count > 0)
        {
            var layout = new ZoneLayout
            {
                Name  = $"{_selectedMonitor.FriendlyName} Layout",
                Zones = _currentZones.Select(z => new ZoneDefinition
                {
                    Id = z.Id, Name = z.Name,
                    LeftPct = z.LeftPct, TopPct = z.TopPct,
                    WidthPct = z.WidthPct, HeightPct = z.HeightPct
                }).ToList()
            };
            layout.AssignTo(_selectedMonitor);
            appSettings.Zones.Layouts.Add(layout);
        }

        App.SettingsService.Save(appSettings);
        _settings = appSettings.Zones;
    }
}
