using MonitorFusion.Core;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Views;

/// <summary>Wording for triggers in the UI: event and action names and a one-line summary of a rule.</summary>
internal static class TriggerText
{
    public static readonly (TriggerEvent Event, string Name)[] Events =
    {
        (TriggerEvent.WindowOpened, Loc.T("A window opens")),
        (TriggerEvent.WindowFocused, Loc.T("A window becomes active")),
        (TriggerEvent.WindowMinimized, Loc.T("A window is minimized")),
        (TriggerEvent.WindowClosed, Loc.T("A window closes")),
        (TriggerEvent.WindowMaximized, Loc.T("A window is maximized")),
        (TriggerEvent.WindowRestored, Loc.T("A window is restored")),
        (TriggerEvent.ProgramStarted, Loc.T("A program starts")),
        (TriggerEvent.ProgramExited, Loc.T("A program exits")),
        (TriggerEvent.DisplayChanged, Loc.T("The displays change")),
        (TriggerEvent.DisplayProfileApplied, Loc.T("A display profile is applied")),
        (TriggerEvent.SystemWoke, Loc.T("The PC wakes from sleep")),
        (TriggerEvent.DesktopUnlocked, Loc.T("The desktop is unlocked")),
        (TriggerEvent.DesktopLocked, Loc.T("The desktop is locked")),
        (TriggerEvent.MonitorFusionStarted, Loc.T("MonitorFusion starts")),
        (TriggerEvent.Timer, Loc.T("Every few minutes")),
        (TriggerEvent.SystemIdle, Loc.T("The PC has been idle for a while")),
        (TriggerEvent.SystemActive, Loc.T("The PC is used again after being idle")),
    };

    public static readonly (TriggerActionType Type, string Name)[] Actions =
    {
        (TriggerActionType.MoveToPart, Loc.T("Move to a part of a split monitor")),
        (TriggerActionType.MoveToZone, Loc.T("Move to a zone")),
        (TriggerActionType.MoveToMonitor, Loc.T("Move to a monitor")),
        (TriggerActionType.MoveToMouseMonitor, Loc.T("Move to the monitor with the mouse")),
        (TriggerActionType.SetPosition, Loc.T("Set size and position")),
        (TriggerActionType.Maximize, Loc.T("Maximize")),
        (TriggerActionType.Minimize, Loc.T("Minimize")),
        (TriggerActionType.Restore, Loc.T("Restore (un-maximize)")),
        (TriggerActionType.Center, Loc.T("Centre on its monitor")),
        (TriggerActionType.AlwaysOnTop, Loc.T("Keep on top")),
        (TriggerActionType.NotAlwaysOnTop, Loc.T("Stop keeping on top")),
        (TriggerActionType.SetOpacity, Loc.T("Make see-through")),
        (TriggerActionType.HideToTray, Loc.T("Hide to the notification area")),
        (TriggerActionType.Close, Loc.T("Close the window")),
        (TriggerActionType.Wait, Loc.T("Wait")),
        (TriggerActionType.TurnMonitorOff, Loc.T("Turn a monitor off")),
        (TriggerActionType.TurnMonitorOn, Loc.T("Turn a monitor on")),
        (TriggerActionType.MakeMainMonitor, Loc.T("Make a monitor the main one")),
        (TriggerActionType.ApplyDisplayProfile, Loc.T("Apply a display profile")),
        (TriggerActionType.SetSoundOutput, Loc.T("Switch the sound output")),
        (TriggerActionType.RestoreDesktopIcons, Loc.T("Restore desktop icons")),
        (TriggerActionType.RestoreWindowLayout, Loc.T("Restore a window layout")),
        (TriggerActionType.ShowNotification, Loc.T("Show a notification")),
        (TriggerActionType.RunProgram, Loc.T("Run a program")),
    };

    public static string EventName(TriggerEvent e) => Events.FirstOrDefault(x => x.Event == e).Name ?? e.ToString();

    public static string ActionName(TriggerActionType t) => Actions.FirstOrDefault(x => x.Type == t).Name ?? t.ToString();

    /// <summary>"A window opens · GGnet · → Move to part 3 of Odyssey G95NC, Keep on top"</summary>
    public static string Summary(TriggerRule rule)
    {
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(rule.ProcessName)) filters.Add(rule.ProcessName);
        if (!string.IsNullOrWhiteSpace(rule.WindowTitle)) filters.Add(Loc.F("“{0}”", rule.WindowTitle));
        if (!string.IsNullOrWhiteSpace(rule.WindowClass)) filters.Add(rule.WindowClass);
        if (!string.IsNullOrWhiteSpace(rule.CommandLine)) filters.Add(Loc.F("command line “{0}”", rule.CommandLine));
        if (rule.Event == TriggerEvent.Timer) filters.Add(Loc.F("every {0} min", rule.TimerMinutes));
        if (rule.Event is TriggerEvent.SystemIdle or TriggerEvent.SystemActive) filters.Add(Loc.F("{0} min", rule.IdleMinutes));
        if (rule.Event == TriggerEvent.DisplayProfileApplied && !string.IsNullOrWhiteSpace(rule.DisplayProfile)) filters.Add(rule.DisplayProfile);

        string when = EventName(rule.Event) + (filters.Count > 0 ? " · " + string.Join(", ", filters) : string.Empty);
        string then = rule.Actions.Count == 0 ? Loc.T("nothing yet") : string.Join(", ", rule.Actions.Select(Describe));
        return $"{when}  →  {then}";
    }

    public static string Describe(TriggerAction a) => a.Type switch
    {
        TriggerActionType.MoveToPart => Loc.F("part {0} of {1}", a.Number, Monitor(a)),
        TriggerActionType.MoveToZone => Loc.F("zone {0} of {1}", a.Number, Monitor(a)),
        TriggerActionType.MoveToMonitor => Loc.F("move to {0}", Monitor(a)),
        TriggerActionType.TurnMonitorOff => Loc.F("turn {0} off", Monitor(a)),
        TriggerActionType.TurnMonitorOn => Loc.F("turn {0} on", Monitor(a)),
        TriggerActionType.MakeMainMonitor => Loc.F("{0} as main monitor", Monitor(a)),
        TriggerActionType.SetPosition => Loc.F("{0} × {1} at {2}, {3} on {4}", a.Width, a.Height, a.X, a.Y, Monitor(a)),
        TriggerActionType.SetOpacity => Loc.F("{0} % opaque", a.Number),
        TriggerActionType.Wait => Loc.F("wait {0} ms", a.Number),
        TriggerActionType.ApplyDisplayProfile => Loc.F("display profile “{0}”", a.Text),
        TriggerActionType.SetSoundOutput => Loc.F("sound to {0}", a.Text),
        TriggerActionType.RestoreDesktopIcons => Loc.F("icons “{0}”", a.Text),
        TriggerActionType.RestoreWindowLayout => Loc.F("window layout “{0}”", a.Text),
        TriggerActionType.ShowNotification => Loc.T("notification"),
        TriggerActionType.RunProgram => Loc.F("run {0}", System.IO.Path.GetFileName(a.Text)),
        _ => ActionName(a.Type).ToLowerInvariant(),
    };

    private static string Monitor(TriggerAction a) => string.IsNullOrEmpty(a.MonitorName) ? Loc.T("the primary monitor") : a.MonitorName;
}
