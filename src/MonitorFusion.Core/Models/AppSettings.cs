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

    /// <summary>MonitorFusion's own screen saver, different on each monitor.</summary>
    public ScreenSaverSettings ScreenSaver { get; set; } = new();

    /// <summary>Control MonitorFusion from a phone's browser on the home network.</summary>
    public RemoteSettings Remote { get; set; } = new();

    /// <summary>Rules that run actions when windows open, displays change, the PC wakes, …</summary>
    public TriggerSettings Triggers { get; set; } = new();

    /// <summary>Active-window frame, move/size readout, dialogs on their parent's monitor.</summary>
    public WindowToolsSettings WindowTools { get; set; } = new();

    /// <summary>How the cursor moves between monitors.</summary>
    public MouseSettings Mouse { get; set; } = new();

    /// <summary>Monitors turned off from MonitorFusion, with what is needed to turn them on again.</summary>
    public List<TurnedOffMonitor> TurnedOffMonitors { get; set; } = new();

    /// <summary>Space kept free along monitor edges, keyed by <see cref="MonitorKey.For"/>.</summary>
    public Dictionary<string, MonitorMargins> MonitorMargins { get; set; } = new();

    /// <summary>Desktop icon arrangements: saved by name and remembered per display setup.</summary>
    public DesktopIconSettings DesktopIcons { get; set; } = new();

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

/// <summary>A monitor detached from the desktop by MonitorFusion: its mode and position before.</summary>
public class TurnedOffMonitor
{
    public string DeviceName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string StableId { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public int Frequency { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
}

public class ScreenSaverSettings
{
    public bool Enabled { get; set; }

    /// <summary>Starts after this many minutes without keyboard or mouse input.</summary>
    public int IdleMinutes { get; set; } = 10;

    /// <summary>Lock the PC when the screen saver ends.</summary>
    public bool LockWhenItEnds { get; set; }

    /// <summary>Do not start while a full-screen program (video, game, presentation) is in front.</summary>
    public bool SkipWhenFullScreen { get; set; } = true;

    /// <summary>What each monitor shows, keyed by <see cref="MonitorKey.For"/>; monitors not listed show the clock.</summary>
    public Dictionary<string, ScreenSaverMonitor> Monitors { get; set; } = new();
}

public enum ScreenSaverKind { Clock, Black, Slideshow, DimmedDesktop, Nothing }

public class ScreenSaverMonitor
{
    public ScreenSaverKind Kind { get; set; } = ScreenSaverKind.Clock;

    /// <summary>Folder of pictures for <see cref="ScreenSaverKind.Slideshow"/>.</summary>
    public string Folder { get; set; } = string.Empty;

    public int SlideSeconds { get; set; } = 10;
}

public class RemoteSettings
{
    /// <summary>Serve the remote-control page on the local network. Off until the user turns it on.</summary>
    public bool Enabled { get; set; }

    public int Port { get; set; } = 8475;

    /// <summary>Listen on this PC only (127.0.0.1), not the network. Not shown in the settings; used for testing.</summary>
    public bool LocalOnly { get; set; }

    /// <summary>Code a phone enters once to sign in.</summary>
    public string Pin { get; set; } = string.Empty;

    /// <summary>Random key the sign-in cookie is derived from; replaced with the PIN, which signs every phone out.</summary>
    public string TokenKey { get; set; } = string.Empty;
}

public class WindowToolsSettings
{
    /// <summary>Draw a frame in the accent colour around the active window.</summary>
    public bool HighlightActiveWindow { get; set; }

    /// <summary>Frame thickness in DIPs.</summary>
    public int HighlightThickness { get; set; } = 3;

    /// <summary>MonitorFusion's own Alt+Tab, limited to one monitor (Off = Windows' switcher).</summary>
    public Services.AltTabMode AltTab { get; set; } = Services.AltTabMode.Off;

    /// <summary>For Alt+Tab: each part of a split monitor counts as a monitor of its own.</summary>
    public bool AltTabPartsAsMonitors { get; set; } = true;

    /// <summary>Show the size and position while a window is being moved or resized.</summary>
    public bool ShowMoveSizeReadout { get; set; }

    /// <summary>Move dialogs that open on another monitor onto their parent window.</summary>
    public bool DialogsFollowParent { get; set; } = true;
}

public class MouseSettings
{
    /// <summary>
    /// What happens where neighbouring monitors' edges do not line up (e.g. a tall monitor next
    /// to a shorter one). Jump: no sticking, the cursor goes to the nearest point across.
    /// </summary>
    public Services.EdgeCrossingMode EdgeCrossing { get; set; } = Services.EdgeCrossingMode.Jump;

    /// <summary>Leaving the left or right end of the desktop comes back in on the other side.</summary>
    public bool WrapHorizontal { get; set; }

    /// <summary>Leaving the top or bottom of the desktop comes back in on the other side.</summary>
    public bool WrapVertical { get; set; }
}

/// <summary>Space kept free along a monitor's edges, in physical pixels. Windows treats it like a taskbar: maximized windows, zones and split parts stay clear of it.</summary>
public class MonitorMargins
{
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }

    public bool IsEmpty => Left <= 0 && Top <= 0 && Right <= 0 && Bottom <= 0;
}

public class DesktopIconSettings
{
    /// <summary>
    /// Remember the icon arrangement of every display setup and put it back when that setup
    /// returns (Windows shuffles the icons after a resolution change).
    /// </summary>
    public bool AutoRestore { get; set; } = true;

    /// <summary>Arrangements saved by the user.</summary>
    public List<DesktopIconLayout> Saved { get; set; } = new();

    /// <summary>The last arrangement seen for each display setup (see WindowLayoutSnapshotter.TopologyOf).</summary>
    public Dictionary<string, DesktopIconLayout> PerDisplaySetup { get; set; } = new();
}

public class DesktopIconLayout
{
    public string Name { get; set; } = string.Empty;
    public DateTime SavedAt { get; set; } = DateTime.Now;
    public List<DesktopIconPosition> Icons { get; set; } = new();
}

public class DesktopIconPosition
{
    /// <summary>Parsing name of the item (file path, or ::{CLSID} for items such as the Recycle Bin).</summary>
    public string Name { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
}

public class GeneralSettings
{
    public bool StartWithWindows { get; set; } = true;
    public bool StartMinimized { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>When MonitorFusion last asked GitHub for a newer release (checked at most once a day).</summary>
    public DateTime LastUpdateCheck { get; set; }
    /// <summary>Interface language: "en" (default), "hu", or "" for the Windows display language.</summary>
    public string Language { get; set; } = "en";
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
        new() { Action = "ToggleCursorLock", Key = "L", Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "NextAudioOutput", Key = "A", Modifiers = "Ctrl+Alt+Win" },
        // Window tools
        new() { Action = "ToggleAlwaysOnTop", Key = "T", Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "CycleTransparency", Key = "O", Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "MinimizeToTray", Key = "H", Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "ToggleRollUp", Key = "R", Modifiers = "Ctrl+Alt+Win" },
        new() { Action = "MirrorWindow", Key = "M", Modifiers = "Ctrl+Alt+Win" },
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

    /// <summary>Window buttons show only the icon, not the title.</summary>
    public bool IconsOnly { get; set; }

    public bool ShowStartButton { get; set; } = true;

    /// <summary>A narrow button at the end that minimizes (and brings back) every window on that monitor.</summary>
    public bool ShowDesktopButton { get; set; } = true;

    /// <summary>Live window previews when the mouse rests on a button.</summary>
    public bool ShowPreviews { get; set; } = true;

    /// <summary>Programs pinned to MonitorFusion's taskbars (full paths of .exe files).</summary>
    public List<string> Pinned { get; set; } = new();
}

public class FadingSettings
{
    public bool Enabled { get; set; } = false;
    public double Opacity { get; set; } = 0.7; // 0.0 (clear) to 1.0 (full colour)

    /// <summary>"InactiveMonitors": monitors without the active window; "ChosenMonitors": always the chosen monitors.</summary>
    public string Mode { get; set; } = "InactiveMonitors";

    /// <summary>Dimming colour as #RRGGBB.</summary>
    public string Color { get; set; } = "#000000";

    /// <summary>Monitors that may be dimmed (<see cref="MonitorKey.For"/>); empty = every monitor.</summary>
    public List<string> Monitors { get; set; } = new();
}
