using System.Windows;
using System.Windows.Controls;
using System.Linq;
using MonitorFusion.Core;

namespace MonitorFusion.App.Views;

public partial class WindowLayoutsView : UserControl
{
    private bool _loading;

    public WindowLayoutsView()
    {
        InitializeComponent();
        LoadAutoRestore();
        LoadLayouts();
    }

    private void LoadAutoRestore()
    {
        _loading = true;
        AutoRestoreCheck.IsChecked = App.SettingsService.Load().DisplayRestore.Enabled;
        AutoRestoreLogHint.Text = Loc.F("Activity log: {0}", System.IO.Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
            "MonitorFusion", "logs", "display-restore.log"));
        _loading = false;
    }

    private void AutoRestore_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var settings = App.SettingsService.Load();
        settings.DisplayRestore.Enabled = AutoRestoreCheck.IsChecked == true;
        App.SettingsService.Save(settings);
        App.DisplayRestoreService.ReloadSettings();
    }

    private void LoadLayouts()
    {
        var settings = App.SettingsService.Load();
        var viewModels = settings.WindowProfiles.Select(p => new LayoutViewModel
        {
            Name = p.Name,
            WindowCount = p.Windows.Count == 1 ? Loc.T("1 window") : Loc.F("{0} windows", p.Windows.Count)
        }).OrderBy(x => x.Name).ToList();

        LayoutsList.ItemsSource = viewModels;
        NoLayoutsPanel.Visibility = viewModels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string name)
        {
            var settings = App.SettingsService.Load();
            var profile = settings.WindowProfiles.FirstOrDefault(p => p.Name == name);
            if (profile != null)
            {
                if (Window.GetWindow(this) is MainWindow mainWindow)
                {
                    mainWindow.TrayIcon.ShowBalloonTip(
                        Loc.T("Restoring Layout..."),
                        Loc.F("Applying '{0}'.", profile.Name),
                        Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
                }

                await App.WindowService.RestorePositionsAsync(profile);
            }
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string name)
        {
            if (await Services.Dialogs.ConfirmAsync(Loc.T("Delete layout"), Loc.F("Delete the saved layout '{0}'?", name), Loc.T("Delete")))
            {
                var settings = App.SettingsService.Load();
                settings.WindowProfiles.RemoveAll(p => p.Name == name);
                App.SettingsService.Save(settings);
                LoadLayouts(); // Refresh UI
                
                if (Window.GetWindow(this) is MainWindow mainWindow)
                {
                    mainWindow.RefreshWindowLayoutsMenu();
                }
            }
        }
    }
}

public class LayoutViewModel
{
    public string Name { get; set; } = string.Empty;
    public string WindowCount { get; set; } = string.Empty;
}
