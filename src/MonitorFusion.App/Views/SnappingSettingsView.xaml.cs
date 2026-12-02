using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

/// <summary>Magnetic snapping settings. Changes apply immediately.</summary>
public partial class SnappingSettingsView : UserControl
{
    private SnappingSettings _settings = new();
    private bool _isInitializing = true;

    public SnappingSettingsView()
    {
        InitializeComponent();
        LoadSettings();
    }

    private void LoadSettings()
    {
        _isInitializing = true;

        _settings = App.SettingsService.Load().Snapping ?? new SnappingSettings();
        _settings.IgnoredProcesses ??= new List<string>();

        EnabledCheck.IsChecked = _settings.Enabled;
        SnapToEdgesCheck.IsChecked = _settings.SnapToMonitorEdges;
        SnapToWindowsCheck.IsChecked = _settings.SnapToOtherWindows;
        StickySnappingCheck.IsChecked = _settings.StickySnapping;
        BypassShiftCheck.IsChecked = _settings.BypassWithShift;
        DistanceSlider.Value = _settings.SnapDistance;
        ShowIgnored();

        _isInitializing = false;
    }

    private void ShowIgnored()
    {
        IgnoredList.ItemsSource = _settings.IgnoredProcesses.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        NoIgnoredText.Visibility = _settings.IgnoredProcesses.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        Apply();
    }

    private void AddProcess_Click(object sender, RoutedEventArgs e)
    {
        string process = ProcessInput.Text.Trim();
        if (process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) process = process[..^4];
        if (process.Length == 0 || _settings.IgnoredProcesses.Contains(process, StringComparer.OrdinalIgnoreCase)) return;

        _settings.IgnoredProcesses = new List<string>(_settings.IgnoredProcesses) { process };
        ProcessInput.Clear();
        ShowIgnored();
        Apply();
    }

    private void ProcessInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddProcess_Click(sender, e);
    }

    private void RemoveProcess_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string process) return;
        _settings.IgnoredProcesses = _settings.IgnoredProcesses
            .Where(p => !p.Equals(process, StringComparison.OrdinalIgnoreCase)).ToList();
        ShowIgnored();
        Apply();
    }

    /// <summary>Saves the settings and hands them to the running snapping hooks.</summary>
    private void Apply()
    {
        _settings.Enabled = EnabledCheck.IsChecked == true;
        _settings.SnapToMonitorEdges = SnapToEdgesCheck.IsChecked == true;
        _settings.SnapToOtherWindows = SnapToWindowsCheck.IsChecked == true;
        _settings.StickySnapping = StickySnappingCheck.IsChecked == true;
        _settings.BypassWithShift = BypassShiftCheck.IsChecked == true;
        _settings.SnapDistance = (int)DistanceSlider.Value;

        var appSettings = App.SettingsService.Load();
        appSettings.Snapping = _settings;
        App.SettingsService.Save(appSettings);
        App.WindowService.ReloadSettings(_settings);
    }
}
