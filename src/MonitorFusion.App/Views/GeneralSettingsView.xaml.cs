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
        CheckForUpdatesCheck.IsChecked     = settings.General.CheckForUpdates;
        ClassicMenuSwitch.IsChecked        = Services.WindowsTweaks.ClassicContextMenu;
        NoLockScreenSwitch.IsChecked       = Services.WindowsTweaks.LockScreenDisabled;
        if (MainWindow.AvailableUpdate is { } pending) ShowUpdate(pending);

        _isInitializing = false;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;

        var settings = App.SettingsService.Load();
        settings.General.StartWithWindows   = StartWithWindowsCheck.IsChecked   == true;
        settings.General.StartMinimized     = StartMinimizedCheck.IsChecked     == true;
        settings.General.ShowTrayIcon       = ShowTrayIconCheck.IsChecked       == true;
        settings.General.CheckForUpdates    = CheckForUpdatesCheck.IsChecked    == true;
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
                LoadSettings(); // Refresh UI
                if (await Services.Dialogs.ConfirmAsync("Settings imported",
                        "MonitorFusion restarts so that every imported setting takes effect.", "Restart now", "Later"))
                    Services.UpdateService.RestartApp();
                else
                    ShowStatus("Settings imported", "Some changes take effect the next time MonitorFusion starts.");
            }
            catch (Exception ex)
            {
                ShowStatus("Import failed", ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error);
            }
        }
    }

    // ── Updates ─────────────────────────────────────────────────────────────

    private Services.UpdateInfo? _update;

    private void ShowUpdate(Services.UpdateInfo update)
    {
        _update = update;
        UpdateStatusText.Text = $"Version {update.Version} is available (this is {Services.UpdateService.CurrentVersion}).";
        InstallUpdateButton.Content = $"Install {update.Version}";
        InstallUpdateButton.Visibility = Visibility.Visible;
    }

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        CheckNowButton.IsEnabled = false;
        UpdateStatusText.Text = "Checking…";
        try
        {
            var update = await Services.UpdateService.CheckAsync();
            var settings = App.SettingsService.Load();
            settings.General.LastUpdateCheck = DateTime.Now;
            App.SettingsService.Save(settings);
            if (update != null) { MainWindow.AvailableUpdate = update; ShowUpdate(update); }
            else UpdateStatusText.Text = $"You have the latest version ({Services.UpdateService.CurrentVersion}).";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Could not reach GitHub: " + ex.Message;
        }
        finally { CheckNowButton.IsEnabled = true; }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null) return;
        if (!await Services.Dialogs.ConfirmAsync($"Install MonitorFusion {_update.Version}",
                "The installer is downloaded from GitHub and started. MonitorFusion closes while it installs.", "Install"))
            return;
        InstallUpdateButton.IsEnabled = CheckNowButton.IsEnabled = false;
        try
        {
            await Services.UpdateService.InstallAsync(_update,
                new Progress<double>(p => UpdateStatusText.Text = $"Downloading… {p:P0}"));
        }
        catch (Exception ex)
        {
            ShowStatus("Update failed", ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error);
            InstallUpdateButton.IsEnabled = CheckNowButton.IsEnabled = true;
        }
    }

    // ── Windows tweaks ──────────────────────────────────────────────────────

    private async void ClassicMenu_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        try { Services.WindowsTweaks.ClassicContextMenu = ClassicMenuSwitch.IsChecked == true; }
        catch (Exception ex) { ShowStatus("Could not change the menu", ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error); return; }

        if (await Services.Dialogs.ConfirmAsync("Restart Explorer?",
                "The new right-click menu appears after Explorer (the taskbar and desktop) restarts. Open File Explorer windows will close.",
                "Restart Explorer", "Later"))
            Services.WindowsTweaks.RestartExplorer();
        else
            ShowStatus("Right-click menu changed", "It takes effect after you sign out or restart Explorer.");
    }

    private void NoLockScreen_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        bool wanted = NoLockScreenSwitch.IsChecked == true;
        if (!Services.WindowsTweaks.SetLockScreenDisabled(wanted))
        {
            _isInitializing = true;
            NoLockScreenSwitch.IsChecked = Services.WindowsTweaks.LockScreenDisabled;
            _isInitializing = false;
            ShowStatus("Lock screen not changed", "Windows did not give administrator approval.", Wpf.Ui.Controls.InfoBarSeverity.Warning);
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
