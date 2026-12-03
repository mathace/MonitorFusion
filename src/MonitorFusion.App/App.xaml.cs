using System.IO;
using System.Threading;
using System.Windows;
using MonitorFusion.App.Services;
using MonitorFusion.Core.Services;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App;

/// <summary>
/// Application entry point. Ensures single instance, initializes services,
/// and manages the system tray icon.
/// </summary>
public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private EventWaitHandle? _activateEvent;
    private Thread? _activateThread;

    private const string MutexName  = "MonitorFusion_SingleInstance";
    private const string EventName  = "MonitorFusion_Activate";

    // Core services (will be accessed by ViewModels)
    public static MonitorDetectionService MonitorService { get; private set; } = null!;
    public static WallpaperService WallpaperService { get; private set; } = null!;
    public static WindowManagementService WindowService { get; private set; } = null!;
    public static SettingsService SettingsService { get; private set; } = null!;
    public static MonitorProfileService MonitorProfileService { get; private set; } = null!;
    public static TaskbarService TaskbarService { get; private set; } = null!;
    public static FadingService FadingService { get; private set; } = null!;
    public static ZoneService ZoneService { get; private set; } = null!;
    public static DisplayRestoreService DisplayRestoreService { get; private set; } = null!;
    public static SplitMaximizeService SplitService { get; private set; } = null!;
    public static CursorService CursorService { get; private set; } = null!;
    internal static MarginService MarginService { get; private set; } = null!;
    internal static DesktopIconWatcher DesktopIconWatcher { get; private set; } = null!;
    internal static TrayHideService TrayHideService { get; private set; } = null!;
    internal static WindowWatcher WindowWatcher { get; private set; } = null!;
    internal static TriggerService TriggerService { get; private set; } = null!;
    internal static AltTabService AltTabService { get; private set; } = null!;
    internal static RemoteControlService RemoteControlService { get; private set; } = null!;
    internal static ScreenSaverService ScreenSaverService { get; private set; } = null!;

    // Shared log directory used by crash handlers (created on first use)
    private static string LogDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "MonitorFusion", "logs");

    private static void WriteCrashLog(string fileName, string content)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            File.WriteAllText(Path.Combine(LogDir, fileName), content);
        }
        catch { /* best effort — never crash inside the crash handler */ }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        this.DispatcherUnhandledException += (s, args) =>
        {
            var logPath = Path.Combine(LogDir, "crash.log");
            WriteCrashLog("crash.log", args.Exception.ToString());
            MessageBox.Show(
                Loc.F("MonitorFusion encountered an unexpected error and needs to close.\n\n{0}\n\nA crash log has been saved to:\n{1}", args.Exception.Message, logPath),
                Loc.T("MonitorFusion: unexpected error"),
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
            Shutdown();
        };
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            WriteCrashLog("crash_fatal.log", args.ExceptionObject?.ToString() ?? "Unknown error");
            TrayHideService?.EmergencyShowAll();   // never leave windows hidden
        };

        // A restart (after an import, or "Restart now") waits for the old copy to exit first.
        int wait = Array.IndexOf(e.Args, "--wait-for");
        if (wait >= 0 && wait + 1 < e.Args.Length && int.TryParse(e.Args[wait + 1], out int oldPid))
        {
            try { System.Diagnostics.Process.GetProcessById(oldPid).WaitForExit(15000); } catch { }
        }

        // Ensure only one instance runs
        _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            // Signal the running instance to bring itself to the front
            try
            {
                using var ev = EventWaitHandle.OpenExisting(EventName);
                ev.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        // Listen for activate signals from future second-launch attempts
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _activateThread = new Thread(() =>
        {
            while (true)
            {
                _activateEvent.WaitOne();
                Dispatcher.BeginInvoke(BringToFront);
            }
        }) { IsBackground = true };
        _activateThread.Start();

        base.OnStartup(e);

        // Initialize services
        SettingsService = new SettingsService();

        // Interface language first, so every text built from here on is translated.
        Loc.SetLanguage(Environment.GetEnvironmentVariable("MONITORFUSION_LANGUAGE") ?? SettingsService.Load().General.Language);
        Loc.CollectMissing = Environment.GetEnvironmentVariable("MONITORFUSION_LOC_MISSING") is { Length: > 0 };
        if (Loc.CollectMissing)
        {
            var missingTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            missingTimer.Tick += (_, _) => WriteMissingTranslations();
            missingTimer.Start();
        }
        LocUi.Install();

        MonitorService = new MonitorDetectionService();
        WallpaperService = new WallpaperService(MonitorService, new WicImageProcessor());
        WindowService = new WindowManagementService(MonitorService);
        MonitorProfileService = new MonitorProfileService(MonitorService, SettingsService);
        TaskbarService = new TaskbarService(MonitorService, SettingsService);
        FadingService = new FadingService(MonitorService, SettingsService);
        ZoneService = new ZoneService(MonitorService, SettingsService);
        DisplayRestoreService = new DisplayRestoreService(MonitorService, SettingsService);
        SplitService = new SplitMaximizeService(MonitorService, () => SettingsService.Load().Split);
        CursorService = new CursorService(MonitorService);
        MarginService = new MarginService(MonitorService, SettingsService);
        DesktopIconWatcher = new DesktopIconWatcher(MonitorService, SettingsService);
        TrayHideService = new TrayHideService();
        WindowWatcher = new WindowWatcher(MonitorService);
        TriggerService = new TriggerService(MonitorService, SettingsService);
        MonitorProfileService.ProfileApplied += p => TriggerService.OnDisplayProfileApplied(p.Name);
        MonitorProfileService.ProfileApplied += ApplyProfileLinks;

        // Load settings
        var settings = SettingsService.Load();

        // Colours, gradients, Bing and web pictures, system information on the wallpaper.
        WallpaperExtras.Install();

        if (settings.WallpaperProfiles.Count > 0)
        {
            var profile = settings.WallpaperProfiles.Find(p => p.Name == settings.ActiveWallpaperProfile);
            if (profile != null)
            {
                WallpaperService.ApplyProfile(profile);
                if (profile.Rotation != null && profile.Rotation.Enabled)
                {
                    WallpaperService.StartRotation(profile.Rotation);
                }
            }
        }
        
        if (settings.Taskbar.Enabled)
        {
            TaskbarService.Start();
        }
        
        if (settings.Fading.Enabled)
        {
            FadingService.Start();
        }

        // Start() checks the Enabled setting itself.
        DisplayRestoreService.Start();

        // Maximized windows fill one part of a split monitor. Monitor positions change with
        // resolution switches and monitors waking up, so the parts are worked out again then.
        // Margins first: they change the work areas the split parts are worked out from.
        MarginService.Apply();
        SplitService.Start();
        CursorService.Configure(settings.Mouse);
        DesktopIconWatcher.Start();
        WindowWatcher.Configure(settings.WindowTools);
        AltTabService = new AltTabService(MonitorService);
        AltTabService.Configure(settings.WindowTools);
        RemoteControlService = new RemoteControlService(SettingsService);
        RemoteControlService.Configure();
        ScreenSaverService = new ScreenSaverService(MonitorService);
        ScreenSaverService.Configure(settings.ScreenSaver);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            MarginService.Apply();
            SplitService.Reload();
            CursorService.ReloadMonitors();
        });
        // Work-area changes (taskbar moved or resized, margins) arrive as a settings change.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == Microsoft.Win32.UserPreferenceCategory.Desktop)
                Dispatcher.BeginInvoke(SplitService.Reload);
        };

        // Match the Windows light/dark theme and accent colour.
        Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme();

        var mainWindow = new Views.MainWindow();
        MainWindow = mainWindow;
        mainWindow.InitializeBackgroundServices();   // hotkeys and hooks work while hidden in the tray
        mainWindow.HookTriggerNotifications();
        mainWindow.ScheduleUpdateCheck();
        TriggerService.Start();                      // after the tray icon exists: triggers can show notifications
        if (!settings.General.StartMinimized)
            mainWindow.Show();
    }

    /// <summary>
    /// Applies what a display profile is linked to: the sound output right away, the wallpaper
    /// and desktop icons once the displays have settled into the new arrangement.
    /// </summary>
    private void ApplyProfileLinks(MonitorProfile profile)
    {
        if (!string.IsNullOrEmpty(profile.LinkedAudioDeviceId))
        {
            var output = AudioDeviceService.Find(AudioDeviceService.GetOutputs(), profile.LinkedAudioDeviceId, profile.LinkedAudioDeviceName);
            if (output != null) AudioDeviceService.SetDefaultOutput(output.Id);
        }

        var settings = SettingsService.Load();
        if (!string.IsNullOrEmpty(profile.LinkedIconLayout))
        {
            var layout = settings.DesktopIcons.Saved.FirstOrDefault(l => l.Name == profile.LinkedIconLayout);
            if (layout != null) DesktopIconWatcher.RestoreWhenSettled(layout);
        }

        if (!string.IsNullOrEmpty(profile.LinkedWallpaperProfile))
        {
            var wallpaper = settings.WallpaperProfiles.FirstOrDefault(p => p.Name == profile.LinkedWallpaperProfile);
            if (wallpaper != null)
            {
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    WallpaperService.ApplyProfile(wallpaper);
                    var all = SettingsService.Load();
                    all.ActiveWallpaperProfile = wallpaper.Name;
                    SettingsService.Save(all);
                };
                timer.Start();
            }
        }
    }

    private void BringToFront()
    {
        var mainWindow = Windows.OfType<Views.MainWindow>().FirstOrDefault();
        if (mainWindow != null)
        {
            mainWindow.Show();
            mainWindow.WindowState = WindowState.Normal;
            mainWindow.Activate();
        }
    }

    /// <summary>For translators: texts shown without a translation, written to the log folder on exit.</summary>
    internal static void WriteMissingTranslations()
    {
        if (!Loc.CollectMissing) return;
        string[] lines;
        lock (Loc.Missing) lines = Loc.Missing.OrderBy(s => s, StringComparer.Ordinal).ToArray();
        WriteCrashLog($"missing-{Loc.Current}.txt", string.Join(Environment.NewLine, lines));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        WindowService?.StopBackgroundServices();
        WallpaperService?.StopRotation();
        TaskbarService?.Stop();
        FadingService?.Stop();
        ZoneService?.Stop();
        DisplayRestoreService?.Stop();
        SplitService?.Stop();
        CursorService?.Dispose();
        MarginService?.Dispose();
        DesktopIconWatcher?.Dispose();
        WindowWatcher?.Dispose();
        TriggerService?.Dispose();
        AltTabService?.Dispose();
        RemoteControlService?.Dispose();
        ScreenSaverService?.Dispose();
        TrayHideService?.Dispose();   // hidden windows come back
        WindowTools.RestoreAll();     // no window stays see-through or rolled up
        _activateEvent?.Dispose();
        WriteMissingTranslations();
        if (_ownsMutex) _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
