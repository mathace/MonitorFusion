using System.Windows;
using System.Windows.Controls;
using MonitorFusion.App.Services;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Views;

/// <summary>Secondary-monitor taskbar settings. Changes apply immediately (slider changes are debounced).</summary>
public partial class TaskbarSettingsView : UserControl
{
    private TaskbarSettings _settings = new();
    private bool _isInitializing = true;

    // Re-creating the taskbar windows on every slider tick would flicker; apply once the value rests.
    private readonly System.Windows.Threading.DispatcherTimer _applyTimer =
        new() { Interval = TimeSpan.FromMilliseconds(400) };

    public TaskbarSettingsView()
    {
        InitializeComponent();
        _applyTimer.Tick += (_, _) => { _applyTimer.Stop(); Apply(); };
        LoadSettings();
    }

    private void LoadSettings()
    {
        _isInitializing = true;
        
        var appSettings = App.SettingsService.Load();
        _settings = appSettings.Taskbar ?? new TaskbarSettings();

        EnabledCheck.IsChecked = _settings.Enabled;
        ShowAllMonitorsCheck.IsChecked = _settings.ShowOnAllMonitors;
        ShowClockCheck.IsChecked = _settings.ShowClock;
        OnlyThisMonitorCheck.IsChecked = _settings.ShowOnlyCurrentMonitorWindows;
        GroupCheck.IsChecked = _settings.GroupButtons;
        IconsOnlyCheck.IsChecked = _settings.IconsOnly;
        PreviewsCheck.IsChecked = _settings.ShowPreviews;
        StartButtonCheck.IsChecked = _settings.ShowStartButton;
        ShowDesktopCheck.IsChecked = _settings.ShowDesktopButton;
        AutoHideCheck.IsChecked = _settings.AutoHide;
        HeightSlider.Value = _settings.Height;

        foreach (ComboBoxItem item in PositionCombo.Items)
        {
            if (item.Content?.ToString() == _settings.Position)
            {
                PositionCombo.SelectedItem = item;
                break;
            }
        }

        if (PositionCombo.SelectedItem == null && PositionCombo.Items.Count > 0)
        {
            PositionCombo.SelectedIndex = 0;
        }

        _isInitializing = false;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void PositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void UpdateSettingsFromUI()
    {
        _settings.Enabled = EnabledCheck.IsChecked == true;
        _settings.ShowOnAllMonitors = ShowAllMonitorsCheck.IsChecked == true;
        _settings.ShowClock = ShowClockCheck.IsChecked == true;
        _settings.ShowOnlyCurrentMonitorWindows = OnlyThisMonitorCheck.IsChecked == true;
        _settings.GroupButtons = GroupCheck.IsChecked == true;
        _settings.IconsOnly = IconsOnlyCheck.IsChecked == true;
        _settings.ShowPreviews = PreviewsCheck.IsChecked == true;
        _settings.ShowStartButton = StartButtonCheck.IsChecked == true;
        _settings.ShowDesktopButton = ShowDesktopCheck.IsChecked == true;
        _settings.AutoHide = AutoHideCheck.IsChecked == true;
        _settings.Height = (int)HeightSlider.Value;

        if (PositionCombo.SelectedItem is ComboBoxItem item)
        {
            _settings.Position = item.Content?.ToString() ?? "Bottom";
        }
    }

    private void Apply()
    {
        UpdateSettingsFromUI();

        var appSettings = App.SettingsService.Load();
        _settings.Pinned = appSettings.Taskbar.Pinned;   // pins are changed on the taskbars themselves
        appSettings.Taskbar = _settings;
        App.SettingsService.Save(appSettings);
        
        // Notify TaskbarService to reload settings and instantly spawn/destroy taskbars
        App.TaskbarService.ReloadSettings();
    }
}
