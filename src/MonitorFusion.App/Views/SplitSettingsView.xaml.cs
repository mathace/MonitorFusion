using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

/// <summary>
/// Settings page for splitting monitors into parts: one card per monitor with a choice of
/// split and a preview of the parts' widths.
/// </summary>
public partial class SplitSettingsView : UserControl
{
    private static readonly string[] TemplateNames =
    {
        Loc.T("Two halves"), Loc.T("Three equal parts"), Loc.T("Wide centre"), Loc.T("Wide left"), Loc.T("Wide right"), Loc.T("Four equal parts"),
    };

    private bool _loading = true;

    public SplitSettingsView()
    {
        InitializeComponent();
        var settings = App.SettingsService.Load().Split;
        EnabledSwitch.IsChecked = settings.Enabled;

        foreach (var monitor in App.MonitorService.GetAllMonitors())
            MonitorPanel.Children.Add(BuildMonitorCard(monitor, settings.For(monitor)));
        _loading = false;
    }

    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var all = App.SettingsService.Load();
        all.Split.Enabled = EnabledSwitch.IsChecked == true;
        App.SettingsService.Save(all);
        App.SplitService.Reload();
    }

    private FrameworkElement BuildMonitorCard(MonitorInfo monitor, MonitorSplit? current)
    {
        var card = new Border { Style = (Style)FindResource("SurfaceCard") };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        card.Child = grid;

        // Name and size
        var header = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(new TextBlock
        {
            Text = $"{monitor.DisplayNumber}  {monitor.FriendlyName}",
            Style = (Style)FindResource("BodyStrongTextBlockStyle"),
        });
        header.Children.Add(new TextBlock
        {
            Text = monitor.IsPrimary
                ? Loc.F("{0} × {1}  ·  Primary", monitor.Width, monitor.Height)
                : $"{monitor.Width} × {monitor.Height}",
            Style = (Style)FindResource("SecondaryText"),
            Margin = new Thickness(0, 2, 0, 0),
        });
        grid.Children.Add(header);

        // Choice of split
        var combo = new ComboBox { MinWidth = 240, VerticalAlignment = VerticalAlignment.Center };
        combo.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(EnabledSwitch.IsChecked)) { Source = EnabledSwitch });
        combo.Items.Add(new ComboBoxItem { Content = Loc.T("Not split"), Tag = null });
        for (int i = 0; i < MonitorSplit.Templates.Count; i++)
            combo.Items.Add(new ComboBoxItem
            {
                Content = $"{TemplateNames[i]}  ({MonitorSplit.Describe(MonitorSplit.Templates[i])})",
                Tag = MonitorSplit.Templates[i],
            });
        var customItem = new ComboBoxItem { Content = Loc.T("Custom…"), Tag = "custom" };
        combo.Items.Add(customItem);
        Grid.SetColumn(combo, 1);
        grid.Children.Add(combo);

        // Custom widths
        var customRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var customBox = new TextBox { Width = 160, VerticalAlignment = VerticalAlignment.Center };
        var customHint = new TextBlock
        {
            Style = (Style)FindResource("SecondaryText"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            Text = Loc.T("Relative widths from left to right, e.g. 1:3:1"),
        };
        customRow.Children.Add(customBox);
        customRow.Children.Add(customHint);
        Grid.SetRow(customRow, 1);
        Grid.SetColumnSpan(customRow, 2);
        grid.Children.Add(customRow);

        // Margins (physical pixels on each edge)
        var marginRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        marginRow.Children.Add(new TextBlock
        {
            Text = Loc.T("Margins (px)"),
            Style = (Style)FindResource("SecondaryText"),
            VerticalAlignment = VerticalAlignment.Center,
            Width = 92,
        });
        var margins = MonitorKey.TryGet(App.SettingsService.Load().MonitorMargins, monitor, out var savedMargins)
            ? savedMargins : new MonitorMargins();
        var marginBoxes = new Dictionary<string, TextBox>();
        foreach (var (label, value) in new[] { ("Left", margins.Left), ("Top", margins.Top), ("Right", margins.Right), ("Bottom", margins.Bottom) })
        {
            marginRow.Children.Add(new TextBlock
            {
                Text = Loc.T(label),
                Style = (Style)FindResource("SecondaryText"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 6, 0),
            });
            var box = new TextBox { Width = 64, Text = value.ToString(), VerticalAlignment = VerticalAlignment.Center };
            marginBoxes[label] = box;
            marginRow.Children.Add(box);
        }
        Grid.SetRow(marginRow, 3);
        Grid.SetColumnSpan(marginRow, 2);
        grid.Children.Add(marginRow);

        // Preview
        var preview = new Grid { Height = 72, Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(preview, 2);
        Grid.SetColumnSpan(preview, 2);
        grid.Children.Add(preview);

        void ShowPreview(IReadOnlyList<double>? columns)
        {
            preview.Children.Clear();
            preview.ColumnDefinitions.Clear();
            var split = new MonitorSplit { Columns = columns?.ToList() ?? new List<double>() };
            var parts = split.PartsIn(monitor.WorkArea);
            for (int i = 0; i < parts.Count; i++)
            {
                preview.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(parts[i].Width, GridUnitType.Star) });
                var cell = new Border
                {
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(i == 0 ? 0 : 2, 0, i == parts.Count - 1 ? 0 : 2, 0),
                };
                cell.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
                cell.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
                var label = new TextBlock
                {
                    Text = parts.Count == 1 ? Loc.T("Whole monitor") : $"{parts[i].Width} px",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Style = (Style)FindResource("SecondaryText"),
                };
                cell.Child = label;
                Grid.SetColumn(cell, i);
                preview.Children.Add(cell);
            }
        }

        void SaveMargins()
        {
            int Read(string key) => int.TryParse(marginBoxes[key].Text.Trim(), out int v) ? Math.Clamp(v, 0, 2000) : 0;
            var updated = new MonitorMargins { Left = Read("Left"), Top = Read("Top"), Right = Read("Right"), Bottom = Read("Bottom") };
            foreach (var (key, box) in marginBoxes)
                box.Text = (key switch { "Left" => updated.Left, "Top" => updated.Top, "Right" => updated.Right, _ => updated.Bottom }).ToString();

            var all = App.SettingsService.Load();
            if (updated.IsEmpty) MonitorKey.Remove(all.MonitorMargins, monitor);
            else MonitorKey.Set(all.MonitorMargins, monitor, updated);
            App.SettingsService.Save(all);
            App.MarginService.Apply();

            // The work area changes once Windows has moved things out of the way.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                monitor = App.MonitorService.GetAllMonitors().FirstOrDefault(m => MonitorKey.For(m) == MonitorKey.For(monitor)) ?? monitor;
                App.SplitService.Reload();
                ShowPreview(App.SettingsService.Load().Split.For(monitor)?.Columns);
            };
            timer.Start();
        }

        foreach (var box in marginBoxes.Values)
        {
            box.LostFocus += (_, _) => { if (!_loading) SaveMargins(); };
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) SaveMargins(); };
        }

        void Save(IReadOnlyList<double>? columns)
        {
            var all = App.SettingsService.Load();
            if (columns == null || columns.Count < 2)
                MonitorKey.Remove(all.Split.Monitors, monitor);
            else
                MonitorKey.Set(all.Split.Monitors, monitor, new MonitorSplit { Columns = columns.ToList() });
            App.SettingsService.Save(all);
            App.SplitService.Reload();
            ShowPreview(columns);
        }

        // Initial state
        var currentColumns = current?.Columns;
        ComboBoxItem selected = (ComboBoxItem)combo.Items[0];
        if (currentColumns != null)
        {
            selected = customItem;
            foreach (ComboBoxItem item in combo.Items)
                if (item.Tag is double[] t && t.SequenceEqual(currentColumns)) { selected = item; break; }
            customBox.Text = MonitorSplit.Describe(currentColumns).Replace(" ", "");
        }
        combo.SelectedItem = selected;
        customRow.Visibility = selected == customItem ? Visibility.Visible : Visibility.Collapsed;
        ShowPreview(currentColumns);

        combo.SelectionChanged += (_, _) =>
        {
            if (_loading || combo.SelectedItem is not ComboBoxItem item) return;
            bool custom = item == customItem;
            customRow.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (custom)
            {
                if (string.IsNullOrWhiteSpace(customBox.Text))
                    customBox.Text = "1:2:1";
                var parsed = MonitorSplit.Parse(customBox.Text);
                if (parsed != null) Save(parsed);
                customBox.Focus();
                return;
            }
            Save(item.Tag as double[]);
        };

        customBox.TextChanged += (_, _) =>
        {
            if (_loading || combo.SelectedItem != customItem) return;
            var parsed = MonitorSplit.Parse(customBox.Text);
            customHint.Text = parsed != null
                ? Loc.T("Relative widths from left to right, e.g. 1:3:1")
                : Loc.T("Enter 2 to 8 widths separated by colons, e.g. 1:3:1");
            if (parsed != null) Save(parsed);
        };
        customBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };

        return card;
    }
}
