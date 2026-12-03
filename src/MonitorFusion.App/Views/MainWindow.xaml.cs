using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using MonitorFusion.App.Services;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using MenuItem = System.Windows.Controls.MenuItem;

namespace MonitorFusion.App.Views;

/// <summary>
/// Main settings window. Minimizes to system tray, shows monitor info,
/// and provides access to all settings panels.
/// </summary>
public partial class MainWindow : FluentWindow
{
    private HotkeyService? _hotkeyService;

    /// <summary>A page in the navigation pane.</summary>
    private sealed record NavPage(string Key, string Title, SymbolRegular Icon, Func<FrameworkElement> Create);

    private static readonly NavPage[] MainPages =
    {
        new("monitors",  "Monitors",          SymbolRegular.Desktop24,            () => new MonitorsView()),
        new("profiles",  "Display profiles",  SymbolRegular.DesktopEdit24,        () => new MonitorProfileSettingsView()),
        new("zones",     "Zones",             SymbolRegular.BoardSplit24,         () => new ZoneLayoutEditorView()),
        new("split",     "Split & margins",   SymbolRegular.SplitVertical24,      () => new SplitSettingsView()),
        new("mouse",     "Mouse",             SymbolRegular.CursorClick24,        () => new MouseSettingsView()),
        new("triggers",  "Triggers",          SymbolRegular.Flash24,              () => new TriggersView()),
        new("windowtools", "Window tools",    SymbolRegular.WindowWrench24,       () => new WindowToolsView()),
        new("snapping",  "Window snapping",   SymbolRegular.ArrowMinimize24,      () => new SnappingSettingsView()),
        new("layouts",   "Window layouts",    SymbolRegular.WindowApps24,         () => new WindowLayoutsView()),
        new("hotkeys",   "Hotkeys",           SymbolRegular.Keyboard24,           () => new HotkeySettingsView()),
        new("icons",     "Desktop icons",     SymbolRegular.Apps24,               () => new DesktopIconsView()),
        new("remote",    "Remote control",    SymbolRegular.Phone24,              () => new RemoteControlView()),
        new("screensaver", "Screen saver",    SymbolRegular.Clock24,              () => new ScreenSaverView()),
        new("wallpaper", "Wallpaper",         SymbolRegular.Image24,              () => new WallpaperSettingsView()),
        new("taskbar",   "Taskbar",           SymbolRegular.TableBottomRow24,     () => new TaskbarSettingsView()),
        new("focus",     "Focus mode",        SymbolRegular.WeatherMoon24,        () => new FadingSettingsView()),
    };

    private static readonly NavPage[] FooterPages =
    {
        new("settings",  "Settings",          SymbolRegular.Settings24,           () => new GeneralSettingsView()),
    };

    private bool _switchingNav;

    public MainWindow()
    {
        InitializeComponent();
        MainNav.ItemsSource = MainPages.Select(CreateNavItem).ToList();
        FooterNav.ItemsSource = FooterPages.Select(CreateNavItem).ToList();
        RefreshWindowLayoutsMenu();
        StateChanged += OnStateChanged;
        Closing += OnClosing;

        // Follow the Windows light/dark theme and accent colour, including live changes.
        Loaded += (_, _) => SystemThemeWatcher.Watch(this);
    }

    private static ListBoxItem CreateNavItem(NavPage page)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new SymbolIcon { Symbol = page.Icon, FontSize = 18, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = Loc.T(page.Title), Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return new ListBoxItem { Content = row, Tag = page };
    }

    /// <summary>Shows the page with the given key ("monitors", "zones", …).</summary>
    public void Navigate(string key)
    {
        foreach (var list in new[] { MainNav, FooterNav })
            foreach (ListBoxItem item in list.Items)
                if (item.Tag is NavPage p && p.Key == key) { list.SelectedItem = item; return; }
    }

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_switchingNav || sender is not ListBox list || list.SelectedItem is not ListBoxItem { Tag: NavPage page }) return;

        // Only one item is selected across the main and footer lists.
        _switchingNav = true;
        (list == MainNav ? FooterNav : MainNav).SelectedItem = null;
        _switchingNav = false;

        PageTitle.Text = Loc.T(page.Title);
        PageHost.Content = page.Create();
        PageScroller.ScrollToTop();
    }

    private void TrayIcon_DoubleClick(object sender, RoutedEventArgs e) => ShowSettings_Click(sender, e);

    /// <summary>
    /// Re-registers all global hotkeys from current settings.
    /// Call this after the user changes hotkey bindings.
    /// </summary>
    public void ReloadHotkeys()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        _hotkeyService?.Dispose();
        _hotkeyService = null;
        InitializeHotkeys(hwnd);
    }

    public void InitializeBackgroundServices()
    {
        // Force hWnd creation so hotkeys can work without the window being visible
        var hwnd = new WindowInteropHelper(this).EnsureHandle();

        // Show default page
        Navigate("monitors");

        // Hook WndProc for WM_DISPLAYCHANGE and WM_HOTKEY — done here so it always
        // runs even if hotkey registration fails below.
        var hwndSource = HwndSource.FromHwnd(hwnd);
        hwndSource?.AddHook(WndProc);

        // Initialize hotkeys
        InitializeHotkeys(hwnd);

        // Start background hooks (Snapping, Zone layouts, etc)
        var settings = App.SettingsService.Load();
        App.WindowService.StartBackgroundServices(settings.Snapping);
        App.ZoneService.Start();
    }



    private void InitializeHotkeys(IntPtr hwnd)
    {
        try
        {
            _hotkeyService = new HotkeyService(hwnd);

            // Register default hotkeys
            var settings = App.SettingsService.Load();
            foreach (var binding in settings.Hotkeys.Bindings.Where(b => b.Enabled))
            {
                try
                {
                    Action action = binding.Action switch
                    {
                        "MoveWindowNextMonitor" => App.WindowService.MoveActiveWindowToNextMonitor,
                        "MoveWindowPrevMonitor" => App.WindowService.MoveActiveWindowToPreviousMonitor,
                        "SpanWindow" => App.WindowService.SpanActiveWindowAcrossMonitors,
                        "CenterWindow" => App.WindowService.CenterActiveWindow,
                        "MaximizeWindow" => App.WindowService.MaximizeActiveWindow,
                        "MinimizeWindow" => App.WindowService.MinimizeActiveWindow,
                        "MoveToZoneLeft" => () => App.ZoneService.MoveActiveWindow(ZoneDirection.Left),
                        "MoveToZoneRight" => () => App.ZoneService.MoveActiveWindow(ZoneDirection.Right),
                        "MoveToZoneUp" => () => App.ZoneService.MoveActiveWindow(ZoneDirection.Up),
                        "MoveToZoneDown" => () => App.ZoneService.MoveActiveWindow(ZoneDirection.Down),
                        "NextWallpaper" => () => NextWallpaper_Click(null!, null!),
                        "SaveWindowPositions" => () => SavePositions_Click(null!, null!),
                        "RestoreWindowPositions" => () => RestorePositions_Click(null!, null!),
                        "ToggleFocusMode" => () => ToggleFocusMode_Click(null!, null!),
                        "ToggleCursorLock" => ToggleCursorLock,
                        "NextAudioOutput" => NextAudioOutput,
                        "ToggleAlwaysOnTop" => () => WithActiveWindow(h => Notify(Loc.T("Always on top"), WindowTools.ToggleTopmost(h) ? Loc.T("On for this window") : Loc.T("Off for this window"))),
                        "CycleTransparency" => () => WithActiveWindow(h =>
                        {
                            int percent = WindowTools.CycleOpacity(h);
                            Notify(Loc.T("Transparency"), percent < 0 ? Loc.T("This window cannot be made see-through.") : Loc.F("{0} % opaque", percent));
                        }),
                        "MinimizeToTray" => () => WithActiveWindow(h => App.TrayHideService.Hide(h)),
                        "ToggleRollUp" => () => WithActiveWindow(h => WindowTools.ToggleRollUp(h)),
                        "MirrorWindow" => () => WithActiveWindow(MirrorWindow.Open),
                        _ => () => { } // Unknown action
                    };

                    _hotkeyService.Register(binding, action);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"Failed to register hotkey {binding.Action}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Hotkey init failed: {ex.Message}");
        }
    }

    private const int WM_DISPLAYCHANGE = 0x007E;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == HotkeyService.WM_HOTKEY)
        {
            _hotkeyService?.ProcessHotkeyMessage(wParam.ToInt32());
            handled = true;
        }
        else if (msg == WM_DISPLAYCHANGE)
        {
            // A monitor was connected, disconnected, or its resolution changed
            Dispatcher.BeginInvoke(() =>
            {
                if (PageHost.Content is MonitorsView mv)
                    mv.Refresh();
                else if (PageHost.Content is MonitorProfileSettingsView mpv)
                    mpv.Refresh();
            });
        }
        return IntPtr.Zero;
    }

    #region Window State Management

    private void OnStateChanged(object? sender, EventArgs e)
    {
        // Minimize to tray instead of taskbar
        if (WindowState == WindowState.Minimized)
        {
            Hide();
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // Minimize to tray instead of closing
        e.Cancel = true;
        Hide();
    }

    #endregion

    #region Tray Icon Events

    private void ShowSettings_Click(object sender, RoutedEventArgs e)
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void MonitorsMenu_Click(object sender, RoutedEventArgs e)
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        
        Navigate("monitors");
    }

    private void ToggleFocusMode_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.SettingsService.Load();
        settings.Fading.Enabled = !settings.Fading.Enabled;
        App.SettingsService.Save(settings);
        App.FadingService.ReloadSettings();
        
        TrayIcon.ShowBalloonTip(
            Loc.T("Focus Mode"),
            settings.Fading.Enabled ? Loc.T("Focus Mode is now ON") : Loc.T("Focus Mode is now OFF"),
            Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        _hotkeyService?.Dispose();
        TrayIcon.Dispose();
        Application.Current.Shutdown();
    }

    #endregion

    #region Quick Actions

    public void SavePositions_Click(object? sender, RoutedEventArgs e)
    {
        var profile = App.WindowService.SaveCurrentPositions("Quick Save");
        var settings = App.SettingsService.Load();

        // Replace existing quick save or add new one
        var existing = settings.WindowProfiles.FindIndex(p => p.Name == "Quick Save");
        if (existing >= 0)
            settings.WindowProfiles[existing] = profile;
        else
            settings.WindowProfiles.Add(profile);

        App.SettingsService.Save(settings);

        TrayIcon.ShowBalloonTip(
            Loc.T("Positions Saved"),
            Loc.F("Saved the geometry of {0} active windows.", profile.Windows.Count),
            Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
    }

    private void SavePositionsAs_Click(object? sender, RoutedEventArgs e)
    {
        var settings = App.SettingsService.Load();
        int count = settings.WindowProfiles.Count(p => p.Name != "Quick Save");
        string defaultName = $"Profile {count + 1}";

        var dialog = new SaveLayoutDialog(defaultName);
        if (dialog.ShowDialog() == true)
        {
            string name = dialog.LayoutName;
            var profile = App.WindowService.SaveCurrentPositions(name);
            
            var existing = settings.WindowProfiles.FindIndex(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
                settings.WindowProfiles[existing] = profile;
            else
                settings.WindowProfiles.Add(profile);

            App.SettingsService.Save(settings);
            RefreshWindowLayoutsMenu();

            TrayIcon.ShowBalloonTip(
                Loc.T("Layout Saved"),
                Loc.F("Saved {0} windows to '{1}'.", profile.Windows.Count, name),
                Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
        }
    }

    // ── Tray: quick resolution switching ─────────────────────────────────────

    // CDS_TEST results per monitor and mode; modes do not change while the app runs.
    private readonly Dictionary<string, bool> _modeTestCache = new();

    // ── Updates ─────────────────────────────────────────────────────────────

    /// <summary>A newer release found by the daily check (shown on the Settings page and in the tray menu).</summary>
    internal static UpdateInfo? AvailableUpdate { get; set; }

    /// <summary>Half a minute after start, and at most once a day, asks GitHub for a newer release.</summary>
    internal void ScheduleUpdateCheck()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            var settings = App.SettingsService.Load();
            if (!settings.General.CheckForUpdates || DateTime.Now - settings.General.LastUpdateCheck < TimeSpan.FromDays(1)) return;
            try
            {
                var update = await UpdateService.CheckAsync();
                settings = App.SettingsService.Load();
                settings.General.LastUpdateCheck = DateTime.Now;
                App.SettingsService.Save(settings);
                if (update == null) return;
                AvailableUpdate = update;
                Notify(Loc.T("Update available"), Loc.F("MonitorFusion {0} is out. Install it from the tray menu or Settings.", update.Version));
            }
            catch { /* offline: try again tomorrow */ }
        };
        timer.Start();
    }

    private async void InstallUpdateFromTray()
    {
        if (AvailableUpdate is not { } update) return;
        Notify(Loc.T("Updating MonitorFusion"), Loc.F("Downloading version {0}…", update.Version));
        try { await UpdateService.InstallAsync(update); }
        catch (Exception ex) { TrayIcon.ShowBalloonTip(Loc.T("Update failed"), ex.Message, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Warning); }
    }

    private void ReportMonitorChange(string title, (bool Ok, string Message) result)
        => TrayIcon.ShowBalloonTip(title, result.Message,
            result.Ok ? Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info : Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Warning);

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private void TrayMenu_Opened(object sender, RoutedEventArgs e)
    {
        RefreshDisplayMenu();
        RefreshAudioMenu();
        RefreshDesktopIconsMenu();
        ShowHiddenWindowsItem.Visibility = App.TrayHideService.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateItem.Visibility = AvailableUpdate != null ? Visibility.Visible : Visibility.Collapsed;
        if (AvailableUpdate != null) UpdateItem.Header = Loc.F("Install update {0}", AvailableUpdate.Version);
        ShowHiddenWindowsItem.Header = Loc.F("Show hidden windows ({0})", App.TrayHideService.Count);
    }

    private void ShowHiddenWindows_Click(object sender, RoutedEventArgs e) => App.TrayHideService.ShowAll();

    private void InstallUpdate_Click(object sender, RoutedEventArgs e) => InstallUpdateFromTray();

    private void StartScreenSaver_Click(object sender, RoutedEventArgs e) => App.ScreenSaverService.Start();

    // ── Mouse, sound and desktop icons ─────────────────────────────────────

    /// <summary>Runs a window tool on the active window (never on MonitorFusion itself, the desktop or the taskbar).</summary>
    private void WithActiveWindow(Action<IntPtr> action)
    {
        IntPtr hwnd = WindowTools.ActiveWindow();
        if (hwnd == IntPtr.Zero || hwnd == new WindowInteropHelper(this).Handle) return;
        action(hwnd);
    }

    /// <summary>Shows notifications from "Show notification" trigger actions.</summary>
    internal void HookTriggerNotifications()
        => App.TriggerService.Notification += (title, message) => Dispatcher.BeginInvoke(() => Notify(title, message));

    private void Notify(string title, string message)
        => TrayIcon.ShowBalloonTip(title, message, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);

    private void ToggleCursorLock()
    {
        bool locked = App.CursorService.ToggleCursorLock();
        TrayIcon.ShowBalloonTip(Loc.T("Mouse"),
            locked ? Loc.T("The mouse is locked inside the active window. Press the shortcut again to release it.")
                   : Loc.T("The mouse can leave the window again."),
            Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
    }

    /// <summary>Makes the next sound output (alphabetically, wrapping round) the default.</summary>
    private void NextAudioOutput()
    {
        var outputs = AudioDeviceService.GetOutputs();
        if (outputs.Count < 2) return;
        int current = outputs.FindIndex(o => o.IsDefault);
        var next = outputs[(current + 1) % outputs.Count];
        if (AudioDeviceService.SetDefaultOutput(next.Id))
            TrayIcon.ShowBalloonTip(Loc.T("Sound output"), next.Name, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
    }

    private void RefreshAudioMenu()
    {
        AudioMenu.Items.Clear();
        var outputs = AudioDeviceService.GetOutputs();
        foreach (var output in outputs)
        {
            var item = new MenuItem { Header = output.Name, IsChecked = output.IsDefault };
            string id = output.Id;
            item.Click += (_, _) => AudioDeviceService.SetDefaultOutput(id);
            AudioMenu.Items.Add(item);
        }
        if (outputs.Count == 0)
            AudioMenu.Items.Add(new MenuItem { Header = Loc.T("No sound outputs found"), IsEnabled = false });
    }

    private void RefreshDesktopIconsMenu()
    {
        DesktopIconsMenu.Items.Clear();
        var save = new MenuItem { Header = Loc.T("Save arrangement as…") };
        save.Click += (_, _) => { Show(); Activate(); Navigate("icons"); };
        DesktopIconsMenu.Items.Add(save);
        var saved = App.SettingsService.Load().DesktopIcons.Saved;
        if (saved.Count > 0) DesktopIconsMenu.Items.Add(new Separator());
        foreach (var layout in saved)
        {
            var item = new MenuItem { Header = Loc.F("Restore “{0}”", layout.Name) };
            var l = layout;
            item.Click += (_, _) =>
            {
                var result = DesktopIconService.Restore(l);
                if (result.AutoArrange)
                    TrayIcon.ShowBalloonTip(Loc.T("Desktop icons"), Loc.T("Turn off “Auto arrange icons” (right-click the desktop › View) so icons can be placed."),
                        Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Warning);
            };
            DesktopIconsMenu.Items.Add(item);
        }
    }

    /// <summary>
    /// Fills the tray "Display" submenu: per monitor the resolutions Windows accepts (current one
    /// checked), then the saved display profiles.
    /// </summary>
    private void RefreshDisplayMenu()
    {
        DisplayMenu.Items.Clear();
        var monitors = App.MonitorService.GetAllMonitors();
        foreach (var monitor in monitors)
        {
            var sub = new MenuItem { Header = $"{monitor.DisplayNumber}  {monitor.FriendlyName}" };
            var choices = DisplayModeChoices.Build(App.MonitorService.GetAvailableModes(monitor.DeviceId), monitor);
            foreach (var choice in choices)
            {
                if (!choice.IsCurrent && !ModeAccepted(monitor, choice)) continue;
                var item = new MenuItem { Header = choice.Label, IsChecked = choice.IsCurrent };
                string deviceId = monitor.DeviceId;
                item.Click += (_, _) => SwitchResolution(deviceId, choice);
                sub.Items.Add(item);
            }

            sub.Items.Add(new Separator());
            var m = monitor;
            var primary = new MenuItem { Header = Loc.T("Make main monitor"), IsEnabled = !monitor.IsPrimary };
            primary.Click += (_, _) => ReportMonitorChange(Loc.T("Main monitor"), MonitorPower.MakePrimary(m));
            var off = new MenuItem { Header = Loc.T("Turn off"), IsEnabled = !monitor.IsPrimary && monitors.Count > 1,
                                     ToolTip = monitor.IsPrimary ? Loc.T("Make another monitor the main one first") : null };
            off.Click += (_, _) => ReportMonitorChange(Loc.T("Monitor"), MonitorPower.TurnOff(m));
            sub.Items.Add(primary);
            sub.Items.Add(off);
            DisplayMenu.Items.Add(sub);
        }

        foreach (var turnedOff in App.SettingsService.Load().TurnedOffMonitors)
        {
            var t = turnedOff;
            var on = new MenuItem { Header = Loc.F("Turn on {0}", t.Name) };
            on.Click += (_, _) => ReportMonitorChange(Loc.T("Monitor"), MonitorPower.TurnOn(t));
            DisplayMenu.Items.Add(on);
        }

        // Live mirrors of a monitor, a part of a split monitor, or a dragged-out area
        var mirror = new MenuItem { Header = Loc.T("Mirror") };
        var split = App.SettingsService.Load().Split;
        foreach (var monitor in monitors)
        {
            var whole = monitor;
            var item = new MenuItem { Header = $"{monitor.DisplayNumber}  {monitor.FriendlyName}" };
            item.Click += (_, _) => ScreenMirrorWindow.Open(whole.Bounds, whole.FriendlyName);
            mirror.Items.Add(item);
            var parts = split.Enabled ? split.For(monitor)?.PartsIn(monitor.WorkArea) : null;
            if (parts == null) continue;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                string label = Loc.F("{0}, part {1}", monitor.FriendlyName, i + 1);
                var partItem = new MenuItem { Header = "      " + Loc.F("Part {0}", i + 1) };
                partItem.Click += (_, _) => ScreenMirrorWindow.Open(part, label);
                mirror.Items.Add(partItem);
            }
        }
        mirror.Items.Add(new Separator());
        var area = new MenuItem { Header = Loc.T("An area of the screen…") };
        area.Click += (_, _) =>
        {
            GetCursorPos(out var p);
            var target = App.MonitorService.GetMonitorAt(p.X, p.Y) ?? monitors.First(x => x.IsPrimary);
            var picker = new AreaPickerWindow(target);
            picker.ShowDialog();
            if (picker.Result is { } r) ScreenMirrorWindow.Open(r, Loc.F("{0} area", target.FriendlyName));
        };
        mirror.Items.Add(area);
        DisplayMenu.Items.Add(new Separator());
        DisplayMenu.Items.Add(mirror);

        var profiles = App.SettingsService.Load().MonitorProfiles;
        if (profiles.Count > 0)
        {
            DisplayMenu.Items.Add(new Separator());
            foreach (var profile in profiles.OrderBy(p => p.Name))
            {
                var item = new MenuItem { Header = Loc.F("Profile: {0}", profile.Name) };
                string name = profile.Name;
                item.Click += (_, _) =>
                {
                    var (ok, msg) = App.MonitorProfileService.ApplyProfile(name);
                    if (!ok) TrayIcon.ShowBalloonTip(Loc.T("Display profile"), msg, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Warning);
                };
                DisplayMenu.Items.Add(item);
            }
        }
    }

    private bool ModeAccepted(MonitorInfo monitor, ModeChoice choice)
    {
        string key = $"{monitor.StableId}|{monitor.DeviceId}|{choice.Width}x{choice.Height}@{choice.RefreshRate}";
        if (!_modeTestCache.TryGetValue(key, out bool ok))
            _modeTestCache[key] = ok = App.MonitorProfileService.TestMode(monitor.DeviceId, choice.Width, choice.Height, choice.RefreshRate);
        return ok;
    }

    /// <summary>Switches a monitor's mode, then asks to keep it; anything but "Keep" restores the old mode.</summary>
    private void SwitchResolution(string deviceId, ModeChoice choice)
    {
        if (choice.IsCurrent) return;
        var monitors = App.MonitorService.GetAllMonitors();
        var target = monitors.FirstOrDefault(m => m.DeviceId == deviceId);
        if (target == null) return;
        int oldW = target.Width, oldH = target.Height, oldHz = target.RefreshRate;

        var (ok, msg) = App.MonitorProfileService.ChangeResolution(target, choice.Width, choice.Height, choice.RefreshRate, monitors);
        if (!ok)
        {
            TrayIcon.ShowBalloonTip(Loc.T("Resolution"), msg, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Warning);
            return;
        }

        var dialog = new KeepDisplaySettingsDialog(
            Loc.F("{0} is now {1} × {2} at {3} Hz.", target.FriendlyName, choice.Width, choice.Height, choice.RefreshRate));
        if (dialog.ShowDialog() == true) return;

        // Revert (also when the countdown runs out because the screen went black)
        var now = App.MonitorService.GetAllMonitors();
        var current = now.FirstOrDefault(m => m.DeviceId == deviceId);
        if (current != null)
            App.MonitorProfileService.ChangeResolution(current, oldW, oldH, oldHz, now);
    }

    public void RefreshWindowLayoutsMenu()
    {
        // First 2 items are "Save Current Layout As..." and Separator. Remove everything after index 1.
        while (WindowLayoutsMenu.Items.Count > 2)
        {
            WindowLayoutsMenu.Items.RemoveAt(2);
        }

        var settings = App.SettingsService.Load();
        if (settings.WindowProfiles.Count == 0)
        {
            var emptyItem = new MenuItem { Header = Loc.T("No saved layouts"), IsEnabled = false };
            WindowLayoutsMenu.Items.Add(emptyItem);
            return;
        }

        foreach (var profile in settings.WindowProfiles.OrderBy(p => p.Name))
        {
            var item = new MenuItem { Header = profile.Name };
            item.Click += async (s, args) => 
            {
                TrayIcon.ShowBalloonTip(
                    Loc.T("Restoring Layout..."),
                    Loc.F("Applying '{0}'.", profile.Name),
                    Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
                    
                await App.WindowService.RestorePositionsAsync(profile);
            };
            WindowLayoutsMenu.Items.Add(item);
        }
    }

    public async void RestorePositions_Click(object? sender, RoutedEventArgs e)
    {
        var settings = App.SettingsService.Load();
        var profile = settings.WindowProfiles.FirstOrDefault(p => p.Name == "Quick Save");

        if (profile != null)
        {
            TrayIcon.ShowBalloonTip(
                Loc.T("Restoring Positions..."),
                Loc.T("Moving apps and launching missing executables."),
                Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);

            await App.WindowService.RestorePositionsAsync(profile);
        }
    }

    public void NextWallpaper_Click(object? sender, RoutedEventArgs e)
    {
        var settings = App.SettingsService.Load();
        var activeProfile = settings.WallpaperProfiles
            .FirstOrDefault(p => p.Name == settings.ActiveWallpaperProfile);

        if (activeProfile?.Rotation != null)
        {
            App.WallpaperService.SetRandomWallpaper(
                activeProfile.Rotation.Folders,
                activeProfile.Rotation.IncludeSubfolders);
        }
    }


    #endregion
}
