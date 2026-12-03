using System.Windows;
using System.Windows.Controls;

namespace MonitorFusion.App.Views;

public partial class FadingSettingsView : UserControl
{
    private bool _isInitialized;

    public FadingSettingsView()
    {
        InitializeComponent();
        LoadSettings();
        _isInitialized = true;
    }

    private void LoadSettings()
    {
        var settings = App.SettingsService.Load().Fading;

        EnableFadingCheck.IsChecked = settings.Enabled;
        OpacitySlider.Value = settings.Opacity;
        OpacityValueText.Text = $"{(int)(settings.Opacity * 100)}%";

        ModeCombo.SelectedIndex = 0;
        foreach (ComboBoxItem item in ModeCombo.Items)
        {
            if (item.Tag.ToString() == settings.Mode)
            {
                ModeCombo.SelectedItem = item;
                break;
            }
        }

        ColorBox.Text = settings.Color;
        foreach (var hex in new[] { "#000000", "#1A1A1A", "#0B1A33", "#1F0A0A", "#0A1F12" })
        {
            var swatch = new System.Windows.Controls.Button
            {
                Width = 26, Height = 26, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(0),
                Background = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)),
                BorderBrush = System.Windows.Media.Brushes.Gray, BorderThickness = new Thickness(1), ToolTip = hex,
            };
            swatch.Click += (_, _) => { ColorBox.Text = hex; Setting_Changed(this, new RoutedEventArgs()); };
            SwatchPanel.Children.Add(swatch);
        }

        foreach (var monitor in App.MonitorService.GetAllMonitors())
        {
            var check = new CheckBox
            {
                Content = $"{monitor.DisplayNumber}  {monitor.FriendlyName}",
                Tag = MonitorFusion.Core.Models.MonitorKey.For(monitor),
                IsChecked = settings.Monitors.Contains(MonitorFusion.Core.Models.MonitorKey.For(monitor)),
                Margin = new Thickness(0, 2, 0, 2),
            };
            check.Checked += Setting_Changed;
            check.Unchecked += Setting_Changed;
            MonitorChecks.Children.Add(check);
        }
    }

    private void Color_Changed(object sender, RoutedEventArgs e) => Setting_Changed(sender, e);

    private void ColorBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) Setting_Changed(sender, e);
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;

        var fullSettings = App.SettingsService.Load();
        var settings = fullSettings.Fading;

        settings.Enabled = EnableFadingCheck.IsChecked ?? false;
        settings.Opacity = OpacitySlider.Value;
        
        if (ModeCombo.SelectedItem is ComboBoxItem selectedItem)
        {
            settings.Mode = selectedItem.Tag.ToString() ?? "InactiveMonitors";
        }

        OpacityValueText.Text = $"{(int)(settings.Opacity * 100)}%";

        string hex = ColorBox.Text.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        if (System.Text.RegularExpressions.Regex.IsMatch(hex, "^#[0-9A-Fa-f]{6}$")) settings.Color = hex.ToUpperInvariant();
        ColorBox.Text = settings.Color;
        settings.Monitors = MonitorChecks.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();

        App.SettingsService.Save(fullSettings);
        
        // Immediately reload the service so the user sees changes live
        App.FadingService.ReloadSettings();
    }
}
