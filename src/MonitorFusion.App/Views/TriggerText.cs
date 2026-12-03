using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

/// <summary>Wording for triggers in the UI: event and action names and a one-line summary of a rule.</summary>
internal static class TriggerText
{
    public static readonly (TriggerEvent Event, string Name)[] Events =
    {
        (TriggerEvent.WindowOpened, "A window opens"),
        (TriggerEvent.WindowFocused, "A window becomes active"),
        (TriggerEvent.WindowMinimized, "A window is minimized"),
        (TriggerEvent.WindowClosed, "A window closes"),
        (TriggerEvent.WindowMaximized, "A window is maximized"),
        (TriggerEvent.WindowRestored, "A window is restored"),
        (TriggerEvent.ProgramStarted, "A program starts"),
        (TriggerEvent.ProgramExited, "A program exits"),
        (TriggerEvent.DisplayChanged, "The displays change"),
        (TriggerEvent.DisplayProfileApplied, "A display profile is applied"),
        (TriggerEvent.SystemWoke, "The PC wakes from sleep"),
        (TriggerEvent.DesktopUnlocked, "The desktop is unlocked"),
        (TriggerEvent.DesktopLocked, "The desktop is locked"),
        (TriggerEvent.MonitorFusionStarted, "MonitorFusion starts"),
        (TriggerEvent.Timer, "Every few minutes"),
        (TriggerEvent.SystemIdle, "The PC has been idle for a while"),
        (TriggerEvent.SystemActive, "The PC is used again after being idle"),
    };

    public static readonly (TriggerActionType Type, string Name)[] Actions =
    {
        (TriggerActionType.MoveToPart, "Move to a part of a split monitor"),
        (TriggerActionType.MoveToZone, "Move to a zone"),
        (TriggerActionType.MoveToMonitor, "Move to a monitor"),
        (TriggerActionType.MoveToMouseMonitor, "Move to the monitor with the mouse"),
        (TriggerActionType.SetPosition, "Set size and position"),
        (TriggerActionType.Maximize, "Maximize"),
        (TriggerActionType.Minimize, "Minimize"),
        (TriggerActionType.Restore, "Restore (un-maximize)"),
        (TriggerActionType.Center, "Centre on its monitor"),
        (TriggerActionType.AlwaysOnTop, "Keep on top"),
        (TriggerActionType.NotAlwaysOnTop, "Stop keeping on top"),
        (TriggerActionType.SetOpacity, "Make see-through"),
        (TriggerActionType.HideToTray, "Hide to the notification area"),
        (TriggerActionType.Close, "Close the window"),
        (TriggerActionType.Wait, "Wait"),
        (TriggerActionType.TurnMonitorOff, "Turn a monitor off"),
        (TriggerActionType.TurnMonitorOn, "Turn a monitor on"),
        (TriggerActionType.MakeMainMonitor, "Make a monitor the main one"),
        (TriggerActionType.ApplyDisplayProfile, "Apply a display profile"),
        (TriggerActionType.SetSoundOutput, "Switch the sound output"),
        (TriggerActionType.RestoreDesktopIcons, "Restore desktop icons"),
        (TriggerActionType.RestoreWindowLayout, "Restore a window layout"),
        (TriggerActionType.ShowNotification, "Show a notification"),
        (TriggerActionType.RunProgram, "Run a program"),
    };

    public static string EventName(TriggerEvent e) => Events.FirstOrDefault(x => x.Event == e).Name ?? e.ToString();

    public static string ActionName(TriggerActionType t) => Actions.FirstOrDefault(x => x.Type == t).Name ?? t.ToString();

    /// <summary>"A window opens · GGnet · → Move to part 3 of Odyssey G95NC, Keep on top"</summary>
    public static string Summary(TriggerRule rule)
    {
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(rule.ProcessName)) filters.Add(rule.ProcessName);
        if (!string.IsNullOrWhiteSpace(rule.WindowTitle)) filters.Add($"“{rule.WindowTitle}”");
        if (!string.IsNullOrWhiteSpace(rule.WindowClass)) filters.Add(rule.WindowClass);
        if (!string.IsNullOrWhiteSpace(rule.CommandLine)) filters.Add($"command line \u201c{rule.CommandLine}\u201d");
        if (rule.Event == TriggerEvent.Timer) filters.Add($"every {rule.TimerMinutes} min");
        if (rule.Event is TriggerEvent.SystemIdle or TriggerEvent.SystemActive) filters.Add($"{rule.IdleMinutes} min");
        if (rule.Event == TriggerEvent.DisplayProfileApplied && !string.IsNullOrWhiteSpace(rule.DisplayProfile)) filters.Add(rule.DisplayProfile);

        string when = EventName(rule.Event) + (filters.Count > 0 ? " · " + string.Join(", ", filters) : string.Empty);
        string then = rule.Actions.Count == 0 ? "nothing yet" : string.Join(", ", rule.Actions.Select(Describe));
        return $"{when}  →  {then}";
    }

    public static string Describe(TriggerAction a) => a.Type switch
    {
        TriggerActionType.MoveToPart => $"part {a.Number} of {Monitor(a)}",
        TriggerActionType.MoveToZone => $"zone {a.Number} of {Monitor(a)}",
        TriggerActionType.MoveToMonitor => $"move to {Monitor(a)}",
        TriggerActionType.TurnMonitorOff => $"turn {Monitor(a)} off",
        TriggerActionType.TurnMonitorOn => $"turn {Monitor(a)} on",
        TriggerActionType.MakeMainMonitor => $"{Monitor(a)} as main monitor",
        TriggerActionType.SetPosition => $"{a.Width} × {a.Height} at {a.X}, {a.Y} on {Monitor(a)}",
        TriggerActionType.SetOpacity => $"{a.Number} % opaque",
        TriggerActionType.Wait => $"wait {a.Number} ms",
        TriggerActionType.ApplyDisplayProfile => $"display profile “{a.Text}”",
        TriggerActionType.SetSoundOutput => $"sound to {a.Text}",
        TriggerActionType.RestoreDesktopIcons => $"icons “{a.Text}”",
        TriggerActionType.RestoreWindowLayout => $"window layout “{a.Text}”",
        TriggerActionType.ShowNotification => "notification",
        TriggerActionType.RunProgram => $"run {System.IO.Path.GetFileName(a.Text)}",
        _ => ActionName(a.Type).ToLowerInvariant(),
    };

    private static string Monitor(TriggerAction a) => string.IsNullOrEmpty(a.MonitorName) ? "the primary monitor" : a.MonitorName;
}
