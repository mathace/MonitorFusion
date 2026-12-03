using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Views;

public partial class WallpaperSettingsView : UserControl
{
    private WallpaperProfile _currentProfile = new WallpaperProfile { Name = "Default" };
    private MonitorInfo? _selectedMonitor;
    private bool _isInitializing = true;

    /// <summary>How a picture can fit the screen, with the names shown in the list.</summary>
    private static readonly (WallpaperSizing Sizing, string Name)[] Sizings =
    {
        (WallpaperSizing.Fill, "Fill"),
        (WallpaperSizing.Fit, "Fit"),
        (WallpaperSizing.Stretch, "Stretch"),
        (WallpaperSizing.Tile, "Tile"),
        (WallpaperSizing.Center, "Center"),
        (WallpaperSizing.Span, "Span"),
        (WallpaperSizing.CropToFill, "Crop to fill"),
    };

    public WallpaperSettingsView()
    {
        InitializeComponent();
        
        // Setup Sizing Combo
        foreach (var (sizing, name) in Sizings)
            SizingCombo.Items.Add(new ComboBoxItem { Content = Loc.T(name), Tag = sizing });
        
        LoadSettings();
        RefreshLockScreen();
    }

    private void LoadSettings()
    {
        _isInitializing = true;
        
        var settings = App.SettingsService.Load();
        _currentProfile = settings.WallpaperProfiles.FirstOrDefault(p => p.Name == settings.ActiveWallpaperProfile) 
                          ?? new WallpaperProfile { Name = "Default" };

        var monitors = App.MonitorService.GetAllMonitors();
        MonitorSelector.ItemsSource = monitors;
        
        if (monitors.Count > 0)
        {
            MonitorSelector.SelectedIndex = 0;
        }

        if (_currentProfile.Rotation == null)
            _currentProfile.Rotation = new WallpaperRotation();

        RotationEnabledCheck.IsChecked = _currentProfile.Rotation.Enabled;
        RotationIntervalBox.Value = _currentProfile.Rotation.IntervalMinutes;
        RotationFoldersList.ItemsSource = _currentProfile.Rotation.Folders;

        _isInitializing = false;
        UpdateUIFromConfig();
    }

    private void MonitorSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedMonitor = MonitorSelector.SelectedItem as MonitorInfo;
        UpdateUIFromConfig();
    }

    private void UpdateUIFromConfig()
    {
        if (_selectedMonitor == null || _isInitializing) return;
        _isInitializing = true;

        if (!MonitorKey.TryGetAndMigrate(_currentProfile.Monitors, _selectedMonitor, out var config))
        {
            config = new WallpaperMonitorConfig();
            MonitorKey.Set(_currentProfile.Monitors, _selectedMonitor, config);
        }

        SizingCombo.SelectedItem = SizingCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (WallpaperSizing)i.Tag == config.Sizing);
        BrightnessSlider.Value = config.Adjustments.Brightness;
        ContrastSlider.Value = config.Adjustments.Contrast;
        BlurSlider.Value = config.Adjustments.Blur;
        GrayscaleCheck.IsChecked = config.Adjustments.Grayscale;
        SepiaCheck.IsChecked = config.Adjustments.Sepia;
        InvertCheck.IsChecked = config.Adjustments.Invert;

        RemovePictureButton.IsEnabled = !string.IsNullOrEmpty(config.Source);

        SourceKindCombo.SelectedItem = SourceKindCombo.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == config.SourceKind.ToString());
        Colour1Box.Text = config.Color1;
        Colour2Box.Text = config.Color2;
        GradientCombo.SelectedItem = GradientCombo.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == config.Gradient.ToString());
        UrlBox.Text = config.Url;
        RefreshBox.Text = config.RefreshMinutes.ToString();
        SystemInfoCheck.IsChecked = config.ShowSystemInfo;
        CornerCombo.SelectedItem = CornerCombo.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == config.SystemInfoCorner.ToString());
        ShowSourcePanels(config);

        _isInitializing = false;
    }

    // ── Picture sources other than files ────────────────────────────────────

    private WallpaperMonitorConfig? CurrentConfig()
        => _selectedMonitor != null && MonitorKey.TryGetAndMigrate(_currentProfile.Monitors, _selectedMonitor, out var c) ? c : null;

    private void ShowSourcePanels(WallpaperMonitorConfig config)
    {
        var kind = config.SourceKind;
        PictureButtons.Visibility = kind == WallpaperSourceKind.Picture ? Visibility.Visible : Visibility.Collapsed;
        ColourPanel.Visibility = kind is WallpaperSourceKind.SolidColor or WallpaperSourceKind.Gradient ? Visibility.Visible : Visibility.Collapsed;
        Colour2Box.Visibility = GradientCombo.Visibility = kind == WallpaperSourceKind.Gradient ? Visibility.Visible : Visibility.Collapsed;
        UrlPanel.Visibility = kind == WallpaperSourceKind.WebAddress ? Visibility.Visible : Visibility.Collapsed;
        BingHint.Visibility = kind == WallpaperSourceKind.BingDaily ? Visibility.Visible : Visibility.Collapsed;
        RefreshPreview(config);
    }

    private void RefreshPreview(WallpaperMonitorConfig config)
    {
        if (_selectedMonitor == null) return;
        if (config.SourceKind == WallpaperSourceKind.Picture) { SetPreviewImage(config.Source); return; }
        SetPreviewImage(Services.WallpaperExtras.Resolve(config, _selectedMonitor));
        if (ImagePreview.Source == null)
            ImagePreviewPlaceholder.Text = config.SourceKind == WallpaperSourceKind.WebAddress && string.IsNullOrWhiteSpace(config.Url)
                ? Loc.T("Enter a web address") : Loc.T("Downloading…");
    }

    private async Task DownloadAndPreviewAsync(WallpaperMonitorConfig config)
    {
        PersistProfile();
        try { await Services.WallpaperExtras.RefreshAsync(force: false); }
        catch (Exception ex) { ShowStatus(Loc.T("Could not download the picture"), ex.Message, Wpf.Ui.Controls.InfoBarSeverity.Warning); }
        RefreshPreview(config);
    }

    private async void SourceKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || CurrentConfig() is not { } config || SourceKindCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        config.SourceKind = Enum.Parse<WallpaperSourceKind>(tag);
        ShowSourcePanels(config);
        if (config.SourceKind is WallpaperSourceKind.BingDaily or WallpaperSourceKind.WebAddress)
            await DownloadAndPreviewAsync(config);
    }

    private void ColourBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) ColourBox_Changed(sender, e);
    }

    private void ColourBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || CurrentConfig() is not { } config) return;
        static string? Valid(string text)
        {
            string hex = text.Trim().StartsWith('#') ? text.Trim() : "#" + text.Trim();
            return System.Text.RegularExpressions.Regex.IsMatch(hex, "^#[0-9A-Fa-f]{6}$") ? hex.ToUpperInvariant() : null;
        }
        config.Color1 = Valid(Colour1Box.Text) ?? config.Color1;
        config.Color2 = Valid(Colour2Box.Text) ?? config.Color2;
        Colour1Box.Text = config.Color1;
        Colour2Box.Text = config.Color2;
        RefreshPreview(config);
    }

    private async void Url_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || CurrentConfig() is not { } config) return;
        string url = UrlBox.Text.Trim();
        int minutes = int.TryParse(RefreshBox.Text.Trim(), out int m) ? Math.Clamp(m, 5, 10080) : 60;
        RefreshBox.Text = minutes.ToString();
        if (url == config.Url && minutes == config.RefreshMinutes) return;
        config.Url = url;
        config.RefreshMinutes = minutes;
        await DownloadAndPreviewAsync(config);
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _selectedMonitor == null) return;

        if (!MonitorKey.TryGetAndMigrate(_currentProfile.Monitors, _selectedMonitor, out var config)) return;

        if (SizingCombo.SelectedItem is ComboBoxItem { Tag: WallpaperSizing sizing }) config.Sizing = sizing;
        config.Adjustments.Brightness = (float)BrightnessSlider.Value;
        config.Adjustments.Contrast = (float)ContrastSlider.Value;
        config.Adjustments.Blur = (float)BlurSlider.Value;
        config.Adjustments.Grayscale = GrayscaleCheck.IsChecked == true;
        config.Adjustments.Sepia = SepiaCheck.IsChecked == true;
        config.Adjustments.Invert = InvertCheck.IsChecked == true;
        if (GradientCombo.SelectedItem is ComboBoxItem { Tag: string g }) config.Gradient = Enum.Parse<GradientDirection>(g);
        config.ShowSystemInfo = SystemInfoCheck.IsChecked == true;
        if (CornerCombo.SelectedItem is ComboBoxItem { Tag: string corner }) config.SystemInfoCorner = Enum.Parse<ScreenCorner>(corner);
        if (ReferenceEquals(sender, GradientCombo)) RefreshPreview(config);
    }

    private void ImagePreview_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => ChooseImage();

    private void Browse_Click(object sender, RoutedEventArgs e) => ChooseImage();

    private void ChooseImage()
    {
        if (_selectedMonitor == null) return;

        var dialog = new OpenFileDialog
        {
            Filter = Loc.T("Image Files") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp",
            Title = Loc.T("Choose a picture")
        };

        if (dialog.ShowDialog() == true)
        {
            if (!MonitorKey.TryGetAndMigrate(_currentProfile.Monitors, _selectedMonitor, out var config))
            {
                config = new WallpaperMonitorConfig();
                MonitorKey.Set(_currentProfile.Monitors, _selectedMonitor, config);
            }

            config.Source = dialog.FileName;
            SetPreviewImage(config.Source);
            RemovePictureButton.IsEnabled = true;
        }
    }

    private void SetPreviewImage(string? path)
    {
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
        {
            ImagePreview.Source = null;
            ImagePreview.Visibility = Visibility.Collapsed;
            ImagePreviewPlaceholder.Text = Loc.T("No picture chosen");
            ImagePreviewPlaceholderPanel.Visibility = Visibility.Visible;
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path);
            bitmap.DecodePixelWidth = 400;   // decode a thumbnail — don't load full res
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();

            ImagePreview.Source = bitmap;
            ImagePreview.Visibility = Visibility.Visible;
            ImagePreviewPlaceholderPanel.Visibility = Visibility.Collapsed;
        }
        catch
        {
            ImagePreview.Source = null;
            ImagePreview.Visibility = Visibility.Collapsed;
            ImagePreviewPlaceholder.Text = Loc.T("This picture cannot be opened");
            ImagePreviewPlaceholderPanel.Visibility = Visibility.Visible;
        }
    }

    private void ApplyToAll_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMonitor == null || !MonitorKey.TryGetAndMigrate(_currentProfile.Monitors, _selectedMonitor, out var sourceConfig))
            return;

        var allMonitors = App.MonitorService.GetAllMonitors();
        
        foreach (var monitor in allMonitors)
        {
            if (monitor.DeviceId == _selectedMonitor.DeviceId)
                continue;

            // Deep copy the config to other monitors
            MonitorKey.Set(_currentProfile.Monitors, monitor, new WallpaperMonitorConfig
            {
                Source = sourceConfig.Source,
                Sizing = sourceConfig.Sizing,
                Adjustments = new ImageAdjustments
                {
                    Brightness = sourceConfig.Adjustments.Brightness,
                    Contrast = sourceConfig.Adjustments.Contrast,
                    Blur = sourceConfig.Adjustments.Blur,
                    Grayscale = sourceConfig.Adjustments.Grayscale,
                    Sepia = sourceConfig.Adjustments.Sepia,
                    Invert = sourceConfig.Adjustments.Invert
                }
            });
        }

        StatusBar.Title = Loc.T("Copied to all monitors");
        StatusBar.Message = Loc.T("Click Apply to set the wallpaper.");
        StatusBar.IsOpen = true;
    }

    // ── Lock screen ─────────────────────────────────────────────────────────

    private void RefreshLockScreen()
    {
        string? current = Services.LockScreenImage.Current;
        LockScreenText.Text = current == null
            ? Loc.T("Windows chooses the picture. Setting one here needs administrator approval and Windows Pro.")
            : Loc.F("Set by MonitorFusion: {0}", System.IO.Path.GetFileName(current));
        LockScreenResetButton.IsEnabled = current != null;
    }

    private void LockScreenChoose_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Lock screen picture"), Filter = Loc.T("Pictures") + "|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog() != true) return;
        if (Services.LockScreenImage.Set(dialog.FileName))
            ShowStatus(Loc.T("Lock screen picture set"), Loc.T("Press Win+L to see it."));
        else
            ShowStatus(Loc.T("Lock screen not changed"), Loc.T("Windows did not give administrator approval."), Wpf.Ui.Controls.InfoBarSeverity.Warning);
        RefreshLockScreen();
    }

    private void LockScreenReset_Click(object sender, RoutedEventArgs e)
    {
        if (!Services.LockScreenImage.Remove())
            ShowStatus(Loc.T("Lock screen not changed"), Loc.T("Windows did not give administrator approval."), Wpf.Ui.Controls.InfoBarSeverity.Warning);
        RefreshLockScreen();
    }

    /// <summary>Saves the wallpaper profile without applying it.</summary>
    private void PersistProfile()
    {
        var settings = App.SettingsService.Load();
        int index = settings.WallpaperProfiles.FindIndex(p => p.Name == _currentProfile.Name);
        if (index >= 0) settings.WallpaperProfiles[index] = _currentProfile;
        else settings.WallpaperProfiles.Add(_currentProfile);
        settings.ActiveWallpaperProfile = _currentProfile.Name;
        App.SettingsService.Save(settings);
    }

    private void ShowStatus(string title, string message,
        Wpf.Ui.Controls.InfoBarSeverity severity = Wpf.Ui.Controls.InfoBarSeverity.Success)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }

    /// <summary>
    /// Takes the picture off the selected monitor: forgets it (so it is not set again at
    /// startup) and removes it from the desktop right away.
    /// </summary>
    private void RemovePicture_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMonitor == null) return;
        if (MonitorKey.TryGetAndMigrate(_currentProfile.Monitors, _selectedMonitor, out var config))
            config.Source = string.Empty;
        PersistProfile();

        SetPreviewImage(null);
        RemovePictureButton.IsEnabled = false;

        if (App.WallpaperService.ClearWallpaper(_selectedMonitor))
            ShowStatus(Loc.T("Picture removed"),
                Loc.F("{0} now shows the plain background colour. A new picture can be chosen any time in Windows Settings › Personalisation › Background.", _selectedMonitor.FriendlyName));
        else
            ShowStatus(Loc.T("Picture forgotten"),
                Loc.T("MonitorFusion will not set it again, but Windows did not take it off the desktop. Choose another background in Windows Settings."),
                Wpf.Ui.Controls.InfoBarSeverity.Warning);
    }

    /// <summary>Removes every MonitorFusion wallpaper and turns rotation off.</summary>
    private async void RemoveAll_Click(object sender, RoutedEventArgs e)
    {
        if (!await Services.Dialogs.ConfirmAsync(Loc.T("Remove all wallpapers"),
                Loc.T("The pictures MonitorFusion set are taken off the desktop and rotation is turned off. Wallpapers you chose in Windows Settings stay. MonitorFusion will no longer change the wallpaper."),
                Loc.T("Remove all")))
            return;

        // Only monitors whose picture MonitorFusion set are cleared; a wallpaper chosen in
        // Windows Settings on another monitor stays as it is.
        var monitors = App.MonitorService.GetAllMonitors();
        bool rotationWasOn = _currentProfile.Rotation?.Enabled == true;
        var ours = monitors.Where(m => rotationWasOn ||
            (MonitorKey.TryGet(_currentProfile.Monitors, m, out var c) && !string.IsNullOrEmpty(c.Source))).ToList();

        foreach (var config in _currentProfile.Monitors.Values)
            config.Source = string.Empty;
        if (_currentProfile.Rotation != null)
            _currentProfile.Rotation.Enabled = false;
        App.WallpaperService.StopRotation();
        PersistProfile();

        bool allCleared = true;
        foreach (var monitor in ours)
            allCleared &= App.WallpaperService.ClearWallpaper(monitor);

        _isInitializing = true;
        RotationEnabledCheck.IsChecked = false;
        _isInitializing = false;
        SetPreviewImage(null);
        RemovePictureButton.IsEnabled = false;

        if (allCleared)
            ShowStatus(Loc.T("All wallpapers removed"), ours.Count == 0
                ? Loc.T("MonitorFusion had no pictures set. It will leave the wallpaper alone.")
                : Loc.F("Removed from {0}. MonitorFusion will leave the wallpaper alone; wallpapers set in Windows were not touched.", string.Join(", ", ours.Select(m => m.FriendlyName))));
        else
            ShowStatus(Loc.T("Wallpapers forgotten"), Loc.T("MonitorFusion will not set them again, but Windows did not take every picture off. Choose a background in Windows Settings."),
                Wpf.Ui.Controls.InfoBarSeverity.Warning);
    }

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        App.WallpaperService.ApplyProfile(_currentProfile);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.SettingsService.Load();
        
        var existingIndex = settings.WallpaperProfiles.FindIndex(p => p.Name == _currentProfile.Name);
        if (existingIndex >= 0)
        {
            settings.WallpaperProfiles[existingIndex] = _currentProfile;
        }
        else
        {
            settings.WallpaperProfiles.Add(_currentProfile);
        }

        settings.ActiveWallpaperProfile = _currentProfile.Name;
        App.SettingsService.Save(settings);

        // Apply immediately
        App.WallpaperService.ApplyProfile(_currentProfile);

        if (_currentProfile.Rotation != null && _currentProfile.Rotation.Enabled)
            App.WallpaperService.StartRotation(_currentProfile.Rotation);
        else
            App.WallpaperService.StopRotation();

        StatusBar.Title = Loc.T("Wallpaper applied");
        StatusBar.Message = "";
        StatusBar.IsOpen = true;
    }

    private void RotationSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _currentProfile.Rotation == null) return;
        _currentProfile.Rotation.Enabled = RotationEnabledCheck.IsChecked == true;
    }

    private void RotationInterval_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || _currentProfile.Rotation == null) return;
        if (int.TryParse(RotationIntervalBox.Text, out int minutes) && minutes >= 1)
        {
            _currentProfile.Rotation.IntervalMinutes = minutes;
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = Loc.T("Select Folder for Wallpaper Rotation")
        };

        if (dialog.ShowDialog() == true)
        {
            if (_currentProfile.Rotation == null) _currentProfile.Rotation = new WallpaperRotation();
            
            if (_currentProfile.Rotation.Folders != null && !_currentProfile.Rotation.Folders.Contains(dialog.FolderName))
            {
                var newFolders = new List<string>(_currentProfile.Rotation.Folders);
                newFolders.Add(dialog.FolderName);
                _currentProfile.Rotation.Folders = newFolders;
                RotationFoldersList.ItemsSource = _currentProfile.Rotation.Folders;
            }
        }
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string folder && _currentProfile.Rotation?.Folders != null)
        {
            var newFolders = new List<string>(_currentProfile.Rotation.Folders);
            newFolders.Remove(folder);
            _currentProfile.Rotation.Folders = newFolders;
            RotationFoldersList.ItemsSource = _currentProfile.Rotation.Folders;
        }
    }
}
