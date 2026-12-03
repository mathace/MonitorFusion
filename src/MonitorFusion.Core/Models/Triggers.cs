using System.Text.RegularExpressions;

namespace MonitorFusion.Core.Models;

/// <summary>Rules that run actions when something happens ("when a GGnet window opens, move it to part 3").</summary>
public class TriggerSettings
{
    /// <summary>Master switch for all triggers.</summary>
    public bool Enabled { get; set; } = true;

    public List<TriggerRule> Rules { get; set; } = new();
}

public enum TriggerEvent
{
    WindowOpened,
    WindowFocused,
    WindowMinimized,
    WindowClosed,
    WindowMaximized,
    WindowRestored,
    ProgramStarted,
    ProgramExited,
    DisplayChanged,
    DisplayProfileApplied,
    SystemWoke,
    DesktopUnlocked,
    DesktopLocked,
    MonitorFusionStarted,
    Timer,
    SystemIdle,
    SystemActive,
}

public enum TriggerActionType
{
    Wait,
    MoveToMonitor,
    MoveToMouseMonitor,
    MoveToPart,
    MoveToZone,
    SetPosition,
    Maximize,
    Minimize,
    Restore,
    Center,
    AlwaysOnTop,
    NotAlwaysOnTop,
    SetOpacity,
    HideToTray,
    Close,
    TurnMonitorOff,
    TurnMonitorOn,
    MakeMainMonitor,
    ApplyDisplayProfile,
    SetSoundOutput,
    RestoreDesktopIcons,
    RestoreWindowLayout,
    ShowNotification,
    RunProgram,
}

public class TriggerRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New trigger";
    public bool Enabled { get; set; } = true;
    public TriggerEvent Event { get; set; } = TriggerEvent.WindowOpened;

    /// <summary>Program (process) name without ".exe", e.g. "GGnet". Empty = any. * and ? are wildcards.</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>Text the window title must contain (or match, when it has * or ?). Empty = any.</summary>
    public string WindowTitle { get; set; } = string.Empty;

    /// <summary>Window class name. Empty = any. * and ? are wildcards.</summary>
    public string WindowClass { get; set; } = string.Empty;

    /// <summary>For <see cref="TriggerEvent.DisplayProfileApplied"/>: only this profile (empty = any).</summary>
    public string DisplayProfile { get; set; } = string.Empty;

    /// <summary>For <see cref="TriggerEvent.Timer"/>: how often the rule runs.</summary>
    public int TimerMinutes { get; set; } = 30;

    /// <summary>For <see cref="TriggerEvent.SystemIdle"/> and <see cref="TriggerEvent.SystemActive"/>: minutes without keyboard or mouse input.</summary>
    public int IdleMinutes { get; set; } = 10;

    /// <summary>Text the program's command line must contain (or match, with * or ?). Empty = any.</summary>
    public string CommandLine { get; set; } = string.Empty;

    /// <summary>Window events: run at most once for each window (e.g. focus happens again and again).</summary>
    public bool OncePerWindow { get; set; } = true;

    public List<TriggerAction> Actions { get; set; } = new();

    /// <summary>True for events that come with a window of their own.</summary>
    public static bool IsWindowEvent(TriggerEvent e)
        => e is TriggerEvent.WindowOpened or TriggerEvent.WindowFocused or TriggerEvent.WindowMinimized or TriggerEvent.WindowClosed
            or TriggerEvent.WindowMaximized or TriggerEvent.WindowRestored;

    /// <summary>True when the rule names a program, title or class (so window actions have windows to act on).</summary>
    public bool HasWindowFilter
        => !string.IsNullOrWhiteSpace(ProcessName) || !string.IsNullOrWhiteSpace(WindowTitle) || !string.IsNullOrWhiteSpace(WindowClass)
           || !string.IsNullOrWhiteSpace(CommandLine);

    /// <summary>Whether a window with these properties passes the rule's filters.</summary>
    public bool Matches(string processName, string title, string className, Func<string>? commandLine = null)
        => TextMatch.Name(ProcessName, processName) && TextMatch.Title(WindowTitle, title) && TextMatch.Name(WindowClass, className)
           && (string.IsNullOrWhiteSpace(CommandLine) || TextMatch.Title(CommandLine, commandLine?.Invoke() ?? string.Empty));
}

public class TriggerAction
{
    public TriggerActionType Type { get; set; }

    /// <summary>Target monitor (<see cref="MonitorKey.For"/>) for monitor, part, zone and position actions.</summary>
    public string Monitor { get; set; } = string.Empty;

    /// <summary>Monitor name shown in the editor, and used to find the monitor if its key changed.</summary>
    public string MonitorName { get; set; } = string.Empty;

    /// <summary>Part or zone number (1-based), opacity percent, or milliseconds to wait.</summary>
    public int Number { get; set; } = 1;

    /// <summary>For <see cref="TriggerActionType.SetPosition"/>: pixels relative to the monitor's work area.</summary>
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 800;

    /// <summary>Profile, layout or sound-output name; notification text; program path.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Sound output id, or program arguments.</summary>
    public string Extra { get; set; } = string.Empty;

    /// <summary>True for actions that act on a window.</summary>
    public bool NeedsWindow => Type is TriggerActionType.MoveToMonitor or TriggerActionType.MoveToMouseMonitor
        or TriggerActionType.MoveToPart or TriggerActionType.MoveToZone or TriggerActionType.SetPosition
        or TriggerActionType.Maximize or TriggerActionType.Minimize or TriggerActionType.Restore or TriggerActionType.Center
        or TriggerActionType.AlwaysOnTop or TriggerActionType.NotAlwaysOnTop or TriggerActionType.SetOpacity
        or TriggerActionType.HideToTray or TriggerActionType.Close;
}

/// <summary>Filter matching used by triggers: case-insensitive, with * and ? wildcards.</summary>
public static class TextMatch
{
    /// <summary>Whole-name match ("GGnet", "chrome", "Apollo*"). Empty pattern matches anything.</summary>
    public static bool Name(string pattern, string value)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        pattern = pattern.Trim();
        if (pattern.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) pattern = pattern[..^4];
        return HasWildcard(pattern) ? Wildcard(pattern, value) : string.Equals(pattern, value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Titles: "contains", unless the pattern has wildcards, then a whole-title match.</summary>
    public static bool Title(string pattern, string value)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        pattern = pattern.Trim();
        return HasWildcard(pattern) ? Wildcard(pattern, value) : value.Contains(pattern, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasWildcard(string s) => s.IndexOfAny(new[] { '*', '?' }) >= 0;

    private static bool Wildcard(string pattern, string value)
        => Regex.IsMatch(value, "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromMilliseconds(50));
}
