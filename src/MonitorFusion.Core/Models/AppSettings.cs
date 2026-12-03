namespace MonitorFusion.Core.Models;

/// <summary>
/// Root settings object, serialized to JSON.
/// Stored in %APPDATA%/MonitorFusion/settings.json
/// </summary>
public class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public SnappingSettings Snapping { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public TaskbarSettings Taskbar { get; set; } = new();
    public FadingSettings Fading { get; set; } = new();

    /// <summary>All saved wallpaper profiles</summary>
    public List<WallpaperProfile> WallpaperProfiles { get; set; } = new();

    /// <summary>All saved monitor profiles</summary>
    public List<MonitorProfile> MonitorProfiles { get; set; } = new();

    /// <summary>All saved window position profiles</summary>
    public List<WindowPositionProfile> WindowProfiles { get; set; } = new();

    /// <summary>Active wallpaper profile name</summary>
    public string ActiveWallpaperProfile { get; set; } = "Default";

    /// <summary>Active monitor profile name</summary>
    public string ActiveMonitorProfile { get; set; } = "Default";

    /// <summary>User-defined monitor labels keyed by <see cref="MonitorKey.For"/>; older entries use DeviceId (e.g. \\.\DISPLAY1 → "Gaming Monitor")</summary>
    public Dictionary<string, string> MonitorNicknames { get; set; } = new();

    /// <summary>Zone layout settings (snapping windows into zones)</summary>
    public ZoneSettings Zones { get; set; } = new();

    /// <summary>Monitors split into parts that maximized windows fill like separate screens.</summary>
    public MonitorSplitSettings Split { get; set; } = new();

    /// <summary>Put windows back after a monitor sleeps/wakes or is replugged.</summary>
    public DisplayRestoreSettings DisplayRestore { get; set; } = new();
}

public class DisplayRestoreSettings
{
    /// <summary>
    /// Remember where windows are and move them back when a known monitor arrangement
    /// returns (e.g. a large monitor that disconnects while asleep).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often window positions are recorded while the display setup is stable.</summary>
    public int SnapshotIntervalSeconds { get; set; } = 5;

    /// <summary>
    /// How long the display setup must stay unchanged after a change before windows are
    /// restored. Monitors can connect and disconnect several times while waking.
    /// </summary>
    public int SettleDelayMs { get; set; } = 2500;
}

public class GeneralSettings
{
    public bool StartWithWindows { get; set; } = true;
    public bool StartMinimized { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    public string Language { get; set; } = "en";  // Support "am" for Amharic!
    public bool ShowTrayIcon { get; set; } = true;
    /// <summary>Add "Open MonitorFusion" to the desktop right-click context menu.</summary>
    public bool DesktopContextMenu { get; set; } = false;
}

public class SnappingSettings
{
    public bool Enabled { get; set; } = true;
    public bool SnapToMonitorEdges { get; set; } = true;
    public bool SnapToOtherWindows { get; set; } = true;  // Pro feature
    public int SnapDistance { get; set; } = 20;  // Pixels
    public bool StickySnapping { get; set; } = false;  // Snap immediately
    public bool BypassWithShift { get; set; } = true;
    public List<string> IgnoredProcesses { get; set; } = new();
}

public class HotkeySettings
{
    public List<HotkeyBinding> Bindings { get; set; } = CreateDefaultBindings();

    /// <summary>
    /// Which default-binding changes have been applied to these settings. Missing in files
    /// written by older versions, so it reads as 0 there.
    /// </summary>
    public int DefaultsVersion { get; set; }

    public const int CurrentDefaultsVersion = 1;

    /// <summary>
    /// Brings settings saved by an older version up to date: adds bindings for new actions and
    /// moves bindings whose old default changed, but only while they still have that old
    /// default (a shortcut the user picked is never touched). Each change runs once.
    /// Returns true if anything changed.
    /// </summary>
    public bool UpgradeDefaults()
    {
        bool changed = AddMissingDefaults();

        if (DefaultsVersion < 1)
        {
            // v1: Ctrl+Win+Left/Right belongs to Windows (virtual desktop switch), so the old
            // default could never be registered and the monitor moves did nothing. They move
            // to Shift+Win+Alt+Left/Right, which is free.
            changed |= MoveDefault("MoveWindowNextMonitor", "Ctrl+Win", "Right", "Shift+Win+Alt", "Right");
            changed |= MoveDefault("MoveWindowPrevMonitor", "Ctrl+Win", "Left", "Shift+Win+Alt", "Left");
        }

        if (DefaultsVersion < CurrentDefaultsVersion)
        {
            DefaultsVersion = CurrentDefaultsVersion;
            changed = true;
        }
        return changed;
    }

    private bool MoveDefault(string action, string oldMods, string oldKey, string newMods, string newKey)
    {
        var b = Bindings.FirstOrDefault(x => x.Action == action);
        if (b == null || b.Modifiers != oldMods || b.Key != oldKey) return false;
        b.Modifiers = newMods;
        b.Key = newKey;
        return true;
    }

    /// <summary>
    /// Adds default bindings for actions that are missing (settings saved by an older version
    /// only contain the actions that existed back then). Returns true if anything was added.
    /// </summary>
    public bool AddMissingDefaults()
    {
        bool added = false;
        foreach (var def in CreateDefaultBindings())
        {
            if (Bindings.Any(b => b.Action == def.Action)) continue;
            Bindings.Add(def);
            added = true;
        }
        return added;
    }

    public static List<HotkeyBinding> CreateDefaultBindings() => new()
    {
        // Default hotkeys
        // Not Ctrl+Win+Left/Right: Windows owns those (virtual desktop switch) and refuses to register them.
        new() { Action = "MoveWindowNextMonitor", Key = "Right", Modifiers = "Shift+Win+Alt" },
        new() { Action = "MoveWindowPrevMonitor", Key = "Left", Modifiers = "Shift+Win+Alt" },
        new() { Action = "MaximizeWindow", Key = "Up", Modifiers = "Ctrl+Win" },
        new() { Action = "MinimizeWindow", Key = "Down", Modifiers = "Ctrl+Win" },
        new() { Action = "SpanWindow", Key = "S", Modifiers = "Ctrl+Win" },
        new() { Action = "CenterWindow", Key = "C", Modifiers = "Ctrl+Win" },
        new() { Action = "SaveWindowPositions", Key = "F5", Modifiers = "Ctrl+Win" },
        new() { Action = "RestoreWindowPositions", Key = "F6", Modifiers = "Ctrl+Win" },
        new() { Action = "NextWallpaper", Key = "W", Modifiers = "Ctrl+Win" },
        new() { Action = "ToggleFocusMode", Key = "Z", Modifiers = "Ctrl+Win" },
        // Zones (Win+Alt+arrows are reserved by Windows, so Ctrl is added)
        new() { Action = "MoveToZoneLeft",  Key = "Left",  Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "MoveToZoneRight", Key = "Right", Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "MoveToZoneUp",    Key = "Up",    Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "MoveToZoneDown",  Key = "Down",  Modifiers = "Ctrl+Alt+Win" },
    };
}

public class HotkeyBinding
{
    public string Action { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Modifiers { get; set; } = string.Empty;  // "Ctrl+Alt+Shift+Win"
    public bool Enabled { get; set; } = true;
}

public class TaskbarSettings
{
    public bool Enabled { get; set; } = false;  // Off by default (Pro feature)
    public bool ShowOnAllMonitors { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public bool ShowTrayIcons { get; set; } = false;
    public bool AutoHide { get; set; } = false;
    public string Position { get; set; } = "Bottom";  // Top, Bottom, Left, Right
    public int Height { get; set; } = 48;
    public bool ShowOnlyCurrentMonitorWindows { get; set; } = true;
    public bool GroupButtons { get; set; } = true;
}

public class FadingSettings
{
    public bool Enabled { get; set; } = false;
    public double Opacity { get; set; } = 0.7; // 0.0 (clear) to 1.0 (black)
    public string Mode { get; set; } = "InactiveMonitors"; // "InactiveMonitors", "AllExceptActiveWindow"
}
