using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MonitorFusion.Core;

namespace MonitorFusion.App.Views;

public partial class GeneralSettingsView : UserControl
{
    private bool _isInitializing = true;

    public GeneralSettingsView()
    {
        InitializeComponent();
        var version = typeof(App).Assembly.GetName().Version;
        VersionText.Text = version == null ? "" : Loc.F("Version {0}", $"{version.Major}.{version.Minor}.{version.Build}");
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

        LanguageCombo.Items.Clear();
        foreach (var (code, name) in Loc.Languages)
            LanguageCombo.Items.Add(new ComboBoxItem { Content = Loc.T(name), Tag = code });
        LanguageCombo.SelectedItem = LanguageCombo.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == settings.General.Language) ?? LanguageCombo.Items[0];

        _isInitializing = false;
    }

    private async void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || LanguageCombo.SelectedItem is not ComboBoxItem { Tag: string code }) return;
        var settings = App.SettingsService.Load();
        if (settings.General.Language == code) return;
        settings.General.Language = code;
        App.SettingsService.Save(settings);

        if (await Services.Dialogs.ConfirmAsync("Language changed", "MonitorFusion restarts to show the new language.", "Restart now", "Later"))
            Services.UpdateService.RestartApp();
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
                key.SetValue("", Loc.T("Open MonitorFusion"));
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
            Title = Loc.T("Export MonitorFusion Settings"),
            Filter = Loc.T("JSON Settings") + "|*.json",
            FileName = "monitorfusion-settings.json"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                App.SettingsService.Export(dialog.FileName);
                ShowStatus(Loc.T("Settings exported"), dialog.FileName);
            }
            catch (Exception ex)
            {
                ShowStatus(Loc.T("Export failed"), ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error);
            }
        }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T("Import MonitorFusion Settings"),
            Filter = Loc.T("JSON Settings") + "|*.json"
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
                    ShowStatus(Loc.T("Settings imported"), Loc.T("Some changes take effect the next time MonitorFusion starts."));
            }
            catch (Exception ex)
            {
                ShowStatus(Loc.T("Import failed"), ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error);
            }
        }
    }

    // ── Updates ─────────────────────────────────────────────────────────────

    private Services.UpdateInfo? _update;

    private void ShowUpdate(Services.UpdateInfo update)
    {
        _update = update;
        UpdateStatusText.Text = Loc.F("Version {0} is available (this is {1}).", update.Version, Services.UpdateService.CurrentVersion);
        InstallUpdateButton.Content = Loc.F("Install {0}", update.Version);
        InstallUpdateButton.Visibility = Visibility.Visible;
    }

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        CheckNowButton.IsEnabled = false;
        UpdateStatusText.Text = Loc.T("Checking…");
        try
        {
            var update = await Services.UpdateService.CheckAsync();
            var settings = App.SettingsService.Load();
            settings.General.LastUpdateCheck = DateTime.Now;
            App.SettingsService.Save(settings);
            if (update != null) { MainWindow.AvailableUpdate = update; ShowUpdate(update); }
            else UpdateStatusText.Text = Loc.F("You have the latest version ({0}).", Services.UpdateService.CurrentVersion);
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = Loc.F("Could not reach GitHub: {0}", ex.Message);
        }
        finally { CheckNowButton.IsEnabled = true; }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null) return;
        if (!await Services.Dialogs.ConfirmAsync(Loc.F("Install MonitorFusion {0}", _update.Version),
                "The installer is downloaded from GitHub and started. MonitorFusion closes while it installs.", "Install"))
            return;
        InstallUpdateButton.IsEnabled = CheckNowButton.IsEnabled = false;
        try
        {
            await Services.UpdateService.InstallAsync(_update,
                new Progress<double>(p => UpdateStatusText.Text = Loc.F("Downloading… {0:P0}", p)));
        }
        catch (Exception ex)
        {
            ShowStatus(Loc.T("Update failed"), ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error);
            InstallUpdateButton.IsEnabled = CheckNowButton.IsEnabled = true;
        }
    }

    // ── Windows tweaks ──────────────────────────────────────────────────────

    private async void ClassicMenu_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        try { Services.WindowsTweaks.ClassicContextMenu = ClassicMenuSwitch.IsChecked == true; }
        catch (Exception ex) { ShowStatus(Loc.T("Could not change the menu"), ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Error); return; }

        if (await Services.Dialogs.ConfirmAsync("Restart Explorer?",
                "The new right-click menu appears after Explorer (the taskbar and desktop) restarts. Open File Explorer windows will close.",
                "Restart Explorer", "Later"))
            Services.WindowsTweaks.RestartExplorer();
        else
            ShowStatus(Loc.T("Right-click menu changed"), Loc.T("It takes effect after you sign out or restart Explorer."));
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
            ShowStatus(Loc.T("Lock screen not changed"), Loc.T("Windows did not give administrator approval."), Wpf.Ui.Controls.InfoBarSeverity.Warning);
        }
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!await Services.Dialogs.ConfirmAsync("Reset all settings",
                "All settings go back to their defaults. Wallpaper and display profiles, window layouts, zones and hotkeys are removed.",
                "Reset"))
            return;

        App.SettingsService.Reset();
        ShowStatus(Loc.T("Settings reset"), Loc.T("Everything is back to the defaults."));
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
