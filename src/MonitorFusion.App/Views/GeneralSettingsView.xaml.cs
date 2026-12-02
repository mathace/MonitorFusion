using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MonitorFusion.App.Views;

public partial class GeneralSettingsView : UserControl
{
    private bool _isInitializing = true;

    public GeneralSettingsView()
    {
        InitializeComponent();
        var version = typeof(App).Assembly.GetName().Version;
        VersionText.Text = version == null ? "" : $"Version {version.Major}.{version.Minor}.{version.Build}";
        LoadSettings();
    }

    private void LoadSettings()
    {
        _isInitializing = true;
        var settings = App.SettingsService.Load();

        StartWithWindowsCheck.IsChecked    = settings.General.StartWithWindows;
        StartMinimizedCheck.IsChecked      = settings.General.StartMinimized;
        ShowTrayIconCheck.IsChecked        = settings.General.ShowTrayIcon;
        DesktopContextMenuCheck.IsChecked  = settings.General.DesktopContextMenu;

        _isInitializing = false;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;

        var settings = App.SettingsService.Load();
        settings.General.StartWithWindows   = StartWithWindowsCheck.IsChecked   == true;
        settings.General.StartMinimized     = StartMinimizedCheck.IsChecked     == true;
        settings.General.ShowTrayIcon       = ShowTrayIconCheck.IsChecked       == true;
        settings.General.DesktopContextMenu = DesktopContextMenuCheck.IsChecked == true;
        App.SettingsService.Save(settings);

        ApplyStartWithWindows(settings.General.StartWithWindows);
        ApplyDesktopContextMenu(settings.General.DesktopContextMenu);
    }

    private static void ApplyStartWithWindows(bool enable)
    {
        const string keyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string valueName = "MonitorFusion";

        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            if (key == null) return;

            if (enable)
            {
                string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(valueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to update startup registry: {ex.Message}");
        }
    }

    /// <summary>
    /// Writes or removes the desktop right-click context menu entry.
    /// Uses HKCU\SOFTWARE\Classes so no admin rights are needed.
    /// The key merges into HKCR automatically, making the entry visible system-wide for this user.
    /// </summary>
    private static void ApplyDesktopContextMenu(bool enable)
    {
        const string subKey = @"SOFTWARE\Classes\DesktopBackground\Shell\MonitorFusion";
        try
        {
            if (enable)
            {
                string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";
                if (string.IsNullOrEmpty(exePath)) return;

                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(subKey);
                key.SetValue("", "Open MonitorFusion");
                key.SetValue("Icon", $"\"{exePath}\",0");

                using var cmd = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(subKey + @"\command");
                cmd.SetValue("", $"\"{exePath}\"");
            }
            else
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to update context menu registry: {ex.Message}");
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export MonitorFusion Settings",
            Filter = "JSON Settings|*.json",
            FileName = "monitorfusion-settings.json"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                App.SettingsService.Export(dialog.FileName);
                ShowStatus("Settings exported", dialog.FileName);
            }
            catch (Exception ex)
            {
                ShowStatus("Export failed", ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error);
            }
        }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import MonitorFusion Settings",
            Filter = "JSON Settings|*.json"
        };

        if (dialog.ShowDialog() == true)
        {
            if (!await Services.Dialogs.ConfirmAsync("Import settings",
                    "Importing replaces all of your current settings.", "Import"))
                return;

            try
            {
                App.SettingsService.Import(dialog.FileName);
                ShowStatus("Settings imported", "Some changes take effect the next time MonitorFusion starts.");
                LoadSettings(); // Refresh UI
            }
            catch (Exception ex)
            {
                ShowStatus("Import failed", ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error);
            }
        }
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!await Services.Dialogs.ConfirmAsync("Reset all settings",
                "All settings go back to their defaults. Wallpaper and display profiles, window layouts, zones and hotkeys are removed.",
                "Reset"))
            return;

        App.SettingsService.Reset();
        ShowStatus("Settings reset", "Everything is back to the defaults.");
        LoadSettings();
    }

    private void ShowStatus(string title, string message,
        Wpf.Ui.Controls.InfoBarSeverity severity = Wpf.Ui.Controls.InfoBarSeverity.Success)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }
}
