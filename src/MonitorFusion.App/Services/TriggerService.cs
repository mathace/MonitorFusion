using MonitorFusion.Core;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Runs trigger rules. Window events come from an out-of-context WinEvent hook, programs
/// starting and exiting from a light process poll (only while such a rule exists), and the
/// rest from SystemEvents and MonitorFusion's own events. Actions run on the UI thread, one
/// after another, so "Wait" steps simply delay the next action.
/// </summary>
internal sealed class TriggerService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private readonly SettingsService _settingsService;
    private TriggerSettings _settings = new();

    private WinEventDelegate? _callback;
    private readonly List<IntPtr> _hooks = new();
    private readonly int _ownProcessId = Environment.ProcessId;

    private sealed record WindowInfo(string Process, string Title, string Class, int Pid);
    private readonly Dictionary<IntPtr, WindowInfo> _windows = new();          // seen windows (Closed needs them afterwards)
    private readonly Dictionary<IntPtr, DateTime> _waitingForTitle = new();    // opened windows whose title may still change
    private readonly HashSet<(string Rule, IntPtr Window)> _done = new();      // "once per window"
    private readonly Dictionary<int, string> _processNames = new();
    private readonly Dictionary<int, string> _commandLines = new();
    private readonly HashSet<IntPtr> _zoomed = new();                           // for maximized / restored

    private readonly DispatcherTimer _idlePoll;
    private readonly HashSet<string> _idleFired = new();                        // idle rules that ran in this idle period
    private readonly HashSet<string> _wentIdle = new();                         // "active again" rules armed by an idle period
    private bool _watchLocation;

    private readonly DispatcherTimer _processPoll;
    private Dictionary<int, string> _processes = new();
    private readonly List<DispatcherTimer> _ruleTimers = new();
    private readonly DispatcherTimer _displaySettle;
    private bool _systemEventsHooked;

    /// <summary>Raised for "Show notification" actions (title, message).</summary>
    public event Action<string, string>? Notification;

    public TriggerService(MonitorDetectionService monitorService, SettingsService settingsService)
    {
        _monitorService = monitorService;
        _settingsService = settingsService;
        _processPoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _processPoll.Tick += (_, _) => PollProcesses();
        _displaySettle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _displaySettle.Tick += (_, _) => { _displaySettle.Stop(); Fire(TriggerEvent.DisplayChanged); };
        _idlePoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _idlePoll.Tick += (_, _) => PollIdle();
    }

    /// <summary>Reads the rules again and sets up only the event sources they need.</summary>
    public void Reload()
    {
        _settings = _settingsService.Load().Triggers;
        var active = _settings.Enabled ? _settings.Rules.Where(r => r.Enabled && r.Actions.Count > 0).ToList() : new();

        bool windowEvents = active.Any(r => TriggerRule.IsWindowEvent(r.Event));
        bool locationEvents = active.Any(r => r.Event is TriggerEvent.WindowMaximized or TriggerEvent.WindowRestored);
        if (_hooks.Count > 0 && locationEvents != _watchLocation) UnhookWindows();   // re-hook with or without location changes
        _watchLocation = locationEvents;
        if (windowEvents && _hooks.Count == 0) HookWindows();
        if (!windowEvents && _hooks.Count > 0) UnhookWindows();

        bool idleEvents = active.Any(r => r.Event is TriggerEvent.SystemIdle or TriggerEvent.SystemActive);
        if (idleEvents) _idlePoll.Start(); else _idlePoll.Stop();

        bool processEvents = active.Any(r => r.Event is TriggerEvent.ProgramStarted or TriggerEvent.ProgramExited);
        if (processEvents && !_processPoll.IsEnabled) { _processes = SnapshotProcesses(); _processPoll.Start(); }
        if (!processEvents) _processPoll.Stop();

        foreach (var t in _ruleTimers) t.Stop();
        _ruleTimers.Clear();
        foreach (var rule in active.Where(r => r.Event == TriggerEvent.Timer))
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(Math.Max(1, rule.TimerMinutes)) };
            var id = rule.Id;
            timer.Tick += (_, _) => RunById(id, IntPtr.Zero);
            timer.Start();
            _ruleTimers.Add(timer);
        }

        if (!_systemEventsHooked)
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            _systemEventsHooked = true;
        }
    }

    public void Start()
    {
        Reload();
        Fire(TriggerEvent.MonitorFusionStarted);
    }

    public void Dispose()
    {
        UnhookWindows();
        _processPoll.Stop();
        _idlePoll.Stop();
        foreach (var t in _ruleTimers) t.Stop();
        if (_systemEventsHooked)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
        }
    }

    /// <summary>Called by the app after a display profile was applied.</summary>
    public void OnDisplayProfileApplied(string profileName)
    {
        foreach (var rule in ActiveRules(TriggerEvent.DisplayProfileApplied))
            if (string.IsNullOrWhiteSpace(rule.DisplayProfile) || string.Equals(rule.DisplayProfile, profileName, StringComparison.OrdinalIgnoreCase))
                _ = RunAsync(rule, IntPtr.Zero);
    }

    /// <summary>Runs a rule now ("Run now" on the Triggers page); window actions apply to every matching window.</summary>
    public Task RunNowAsync(TriggerRule rule) => RunAsync(rule, IntPtr.Zero, manual: true);

    // ── System events ───────────────────────────────────────────────────────

    private void OnDisplaySettingsChanged(object? s, EventArgs e)
        => Dispatch(() => { _displaySettle.Stop(); _displaySettle.Start(); });   // monitors waking up change things several times

    private void OnPowerModeChanged(object? s, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            Dispatch(() =>
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                t.Tick += (_, _) => { t.Stop(); Fire(TriggerEvent.SystemWoke); };
                t.Start();
            });
    }

    private void OnSessionSwitch(object? s, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock) Dispatch(() => Fire(TriggerEvent.DesktopUnlocked));
        else if (e.Reason == SessionSwitchReason.SessionLock) Dispatch(() => Fire(TriggerEvent.DesktopLocked));
    }

    private static void Dispatch(Action action) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(action);

    private void Fire(TriggerEvent e)
    {
        foreach (var rule in ActiveRules(e)) _ = RunAsync(rule, IntPtr.Zero);
    }

    private IEnumerable<TriggerRule> ActiveRules(TriggerEvent e)
        => _settings.Enabled ? _settings.Rules.Where(r => r.Enabled && r.Event == e && r.Actions.Count > 0).ToList() : Enumerable.Empty<TriggerRule>();

    private void RunById(string id, IntPtr window)
    {
        var rule = _settings.Rules.FirstOrDefault(r => r.Id == id && r.Enabled);
        if (rule != null && _settings.Enabled) _ = RunAsync(rule, window);
    }

    // ── Programs ────────────────────────────────────────────────────────────

    private static Dictionary<int, string> SnapshotProcesses()
    {
        var result = new Dictionary<int, string>();
        foreach (var p in Process.GetProcesses())
        {
            try { result[p.Id] = p.ProcessName; } catch { }
            p.Dispose();
        }
        return result;
    }

    private void PollProcesses()
    {
        var now = SnapshotProcesses();
        var startedPids = now.Where(p => !_processes.ContainsKey(p.Key)).ToList();
        var started = startedPids.Select(p => p.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var exited = _processes.Where(p => !now.ContainsKey(p.Key)).Select(p => p.Value)
            .Where(name => !now.Values.Contains(name, StringComparer.OrdinalIgnoreCase))   // the last instance ended
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _processes = now;

        foreach (var name in started)
            foreach (var rule in ActiveRules(TriggerEvent.ProgramStarted).Where(r => TextMatch.Name(r.ProcessName, name)))
            {
                // With a command-line filter, one of the new processes of that name must match it.
                if (!string.IsNullOrWhiteSpace(rule.CommandLine) &&
                    !startedPids.Where(p => string.Equals(p.Value, name, StringComparison.OrdinalIgnoreCase))
                        .Any(p => TextMatch.Title(rule.CommandLine, ProcessInfo.CommandLine(p.Key))))
                    continue;
                _ = RunAsync(rule, IntPtr.Zero);
            }
        foreach (var name in exited)
            foreach (var rule in ActiveRules(TriggerEvent.ProgramExited).Where(r => TextMatch.Name(r.ProcessName, name)))
                _ = RunAsync(rule, IntPtr.Zero);
    }

    // ── Windows ─────────────────────────────────────────────────────────────

    private void HookWindows()
    {
        _callback = OnWinEvent;
        void Add(uint e) => _hooks.Add(SetWinEventHook(e, e, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS));
        Add(EVENT_OBJECT_SHOW);
        Add(EVENT_OBJECT_NAMECHANGE);
        Add(EVENT_SYSTEM_FOREGROUND);
        Add(EVENT_SYSTEM_MINIMIZESTART);
        Add(EVENT_OBJECT_DESTROY);
        Add(EVENT_SYSTEM_MINIMIZEEND);
        if (_watchLocation) Add(EVENT_OBJECT_LOCATIONCHANGE);
    }

    private void UnhookWindows()
    {
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }

    private void OnWinEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0) return;
        try
        {
            switch (type)
            {
                case EVENT_OBJECT_SHOW:
                    if (!IsOrdinaryWindow(hwnd)) return;
                    Remember(hwnd);
                    _waitingForTitle[hwnd] = DateTime.UtcNow;
                    WindowEvent(TriggerEvent.WindowOpened, hwnd);
                    break;
                case EVENT_OBJECT_NAMECHANGE:
                    // Many programs show a window first and set its title a moment later.
                    if (_waitingForTitle.TryGetValue(hwnd, out var since))
                    {
                        if ((DateTime.UtcNow - since).TotalSeconds > 5) { _waitingForTitle.Remove(hwnd); return; }
                        Remember(hwnd);
                        WindowEvent(TriggerEvent.WindowOpened, hwnd);
                    }
                    else if (_windows.ContainsKey(hwnd)) Remember(hwnd);
                    break;
                case EVENT_SYSTEM_FOREGROUND:
                    if (!IsOrdinaryWindow(hwnd)) return;
                    Remember(hwnd);
                    WindowEvent(TriggerEvent.WindowFocused, hwnd);
                    break;
                case EVENT_SYSTEM_MINIMIZESTART:
                    if (!_windows.ContainsKey(hwnd) && IsOrdinaryWindow(hwnd)) Remember(hwnd);
                    WindowEvent(TriggerEvent.WindowMinimized, hwnd);
                    break;
                case EVENT_SYSTEM_MINIMIZEEND:
                    if (_windows.ContainsKey(hwnd)) WindowEvent(TriggerEvent.WindowRestored, hwnd);
                    break;
                case EVENT_OBJECT_LOCATIONCHANGE:
                    if (!_windows.ContainsKey(hwnd)) return;
                    bool zoomed = IsZoomed(hwnd);
                    if (zoomed && _zoomed.Add(hwnd)) WindowEvent(TriggerEvent.WindowMaximized, hwnd);
                    else if (!zoomed && _zoomed.Remove(hwnd) && !IsIconic(hwnd)) WindowEvent(TriggerEvent.WindowRestored, hwnd);
                    break;
                case EVENT_OBJECT_DESTROY:
                    if (_windows.ContainsKey(hwnd)) WindowEvent(TriggerEvent.WindowClosed, hwnd);
                    _windows.Remove(hwnd);
                    _zoomed.Remove(hwnd);
                    _waitingForTitle.Remove(hwnd);
                    _done.RemoveWhere(d => d.Window == hwnd);
                    break;
            }
        }
        catch (Exception ex) { Log("event failed: " + ex.Message); }
    }

    private void WindowEvent(TriggerEvent e, IntPtr hwnd)
    {
        if (!_windows.TryGetValue(hwnd, out var info)) return;
        foreach (var rule in ActiveRules(e))
        {
            if (!rule.Matches(info.Process, info.Title, info.Class, () => CommandLineOf(info.Pid))) continue;
            bool once = e == TriggerEvent.WindowOpened || (rule.OncePerWindow && e is TriggerEvent.WindowFocused or TriggerEvent.WindowMinimized);
            if (once && !_done.Add((rule.Id, hwnd))) continue;
            _ = RunAsync(rule, hwnd);
        }
    }

    private void Remember(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        _windows[hwnd] = new WindowInfo(ProcessNameOf(hwnd), WindowTools.Title(hwnd), WindowTools.ClassName(hwnd), (int)pid);
        if (IsZoomed(hwnd)) _zoomed.Add(hwnd);
    }

    private string CommandLineOf(int pid)
    {
        if (_commandLines.TryGetValue(pid, out var line)) return line;
        line = ProcessInfo.CommandLine(pid);
        if (_commandLines.Count > 500) _commandLines.Clear();
        return _commandLines[pid] = line;
    }

    // ── Idle ────────────────────────────────────────────────────────────────

    /// <summary>Minutes without keyboard or mouse input, from GetLastInputInfo.</summary>
    private static double IdleMinutes()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0;
        return unchecked((uint)Environment.TickCount - info.dwTime) / 60000.0;
    }

    private void PollIdle()
    {
        double idle = IdleMinutes();
        foreach (var rule in ActiveRules(TriggerEvent.SystemIdle))
        {
            if (idle >= rule.IdleMinutes && _idleFired.Add(rule.Id)) _ = RunAsync(rule, IntPtr.Zero);
            else if (idle < rule.IdleMinutes) _idleFired.Remove(rule.Id);
        }
        foreach (var rule in ActiveRules(TriggerEvent.SystemActive))
        {
            if (idle >= rule.IdleMinutes) _wentIdle.Add(rule.Id);
            else if (idle < 0.2 && _wentIdle.Remove(rule.Id)) _ = RunAsync(rule, IntPtr.Zero);
        }
    }

    private string ProcessNameOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (_processNames.TryGetValue((int)pid, out var name)) return name;
        try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
        catch { name = string.Empty; }
        if (_processNames.Count > 500) _processNames.Clear();
        _processNames[(int)pid] = name;
        return name;
    }

    private bool IsOrdinaryWindow(IntPtr hwnd)
    {
        if (GetAncestor(hwnd, GA_ROOT) != hwnd || !IsWindowVisible(hwnd)) return false;
        if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _ownProcessId) return false;
        if (WindowPlacementHelper.IsCloaked(hwnd)) return false;
        return WindowPlacementHelper.TryGetVisibleRect(hwnd, out var r) && r.Width > 0 && r.Height > 0;
    }

    /// <summary>Every visible top-level window that passes the rule's filters.</summary>
    private List<IntPtr> MatchingWindows(TriggerRule rule)
    {
        var result = new List<IntPtr>();
        if (!rule.HasWindowFilter) return result;
        EnumWindows((hwnd, _) =>
        {
            if (!IsOrdinaryWindow(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (rule.Matches(ProcessNameOf(hwnd), WindowTools.Title(hwnd), WindowTools.ClassName(hwnd), () => CommandLineOf((int)pid)))
                result.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return result;
    }

    // ── Running a rule ──────────────────────────────────────────────────────

    private async Task RunAsync(TriggerRule rule, IntPtr window, bool manual = false)
    {
        try
        {
            var targets = window != IntPtr.Zero ? new List<IntPtr> { window } : MatchingWindows(rule);
            Log($"'{rule.Name}' ({(manual ? "run now" : rule.Event.ToString())}): {targets.Count} window(s)");

            // A program that has just opened a window often places it itself right afterwards.
            if (rule.Event == TriggerEvent.WindowOpened && window != IntPtr.Zero) await Task.Delay(300);

            foreach (var action in rule.Actions)
            {
                if (action.Type == TriggerActionType.Wait)
                {
                    await Task.Delay(Math.Clamp(action.Number, 0, 600_000));
                    continue;
                }
                if (action.NeedsWindow)
                {
                    foreach (var hwnd in targets.Where(IsWindow)) TryRun(rule, action, hwnd);
                }
                else TryRun(rule, action, IntPtr.Zero);
            }
        }
        catch (Exception ex) { Log($"'{rule.Name}' failed: {ex.Message}"); }
    }

    private void TryRun(TriggerRule rule, TriggerAction action, IntPtr hwnd)
    {
        try { RunAction(action, hwnd); }
        catch (Exception ex) { Log($"'{rule.Name}' {action.Type} failed: {ex.Message}"); }
    }

    private void RunAction(TriggerAction a, IntPtr hwnd)
    {
        var monitors = _monitorService.GetAllMonitors();
        switch (a.Type)
        {
            case TriggerActionType.MoveToMonitor:
                if (FindMonitor(a, monitors) is { } target) App.WindowService.MoveWindowToMonitor(hwnd, target);
                break;
            case TriggerActionType.MoveToMouseMonitor:
                GetCursorPos(out var p);
                if (_monitorService.GetMonitorAt(p.X, p.Y) is { } mouse) App.WindowService.MoveWindowToMonitor(hwnd, mouse);
                break;
            case TriggerActionType.MoveToPart:
            {
                if (FindMonitor(a, monitors) is not { } m) break;
                var split = App.SettingsService.Load().Split;
                var parts = split.For(m)?.PartsIn(m.WorkArea) ?? new List<ScreenRect> { m.WorkArea };
                var part = parts[Math.Clamp(a.Number - 1, 0, parts.Count - 1)];
                Place(hwnd, part);
                break;
            }
            case TriggerActionType.MoveToZone:
            {
                if (FindMonitor(a, monitors) is not { } m) break;
                var layout = App.ZoneService.GetLayoutForMonitor(m, monitors);
                if (layout == null || layout.Zones.Count == 0) { Place(hwnd, m.WorkArea); break; }
                var zone = layout.Zones[Math.Clamp(a.Number - 1, 0, layout.Zones.Count - 1)];
                var (l, t, w, h) = zone.ToPixels(m.WorkArea);
                var rect = new ScreenRect { Left = l, Top = t, Right = l + w, Bottom = t + h };
                Place(hwnd, ZoneGap.Apply(rect, m.WorkArea, ZoneGap.ToPixels(App.SettingsService.Load().Zones.ZoneGap, m)));
                break;
            }
            case TriggerActionType.SetPosition:
            {
                if (FindMonitor(a, monitors) is not { } m) break;
                var area = m.WorkArea;
                int w = Math.Clamp(a.Width, 50, area.Width), h = Math.Clamp(a.Height, 50, area.Height);
                int x = Math.Clamp(area.Left + a.X, area.Left, area.Right - w), y = Math.Clamp(area.Top + a.Y, area.Top, area.Bottom - h);
                Place(hwnd, new ScreenRect { Left = x, Top = y, Right = x + w, Bottom = y + h });
                break;
            }
            case TriggerActionType.Maximize: ShowWindow(hwnd, SW_MAXIMIZE); break;
            case TriggerActionType.Minimize: ShowWindow(hwnd, SW_MINIMIZE); break;
            case TriggerActionType.Restore: ShowWindow(hwnd, SW_RESTORE); break;
            case TriggerActionType.Center:
            {
                if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var r)) break;
                var m = _monitorService.GetMonitorAt(r.Left + r.Width / 2, r.Top + r.Height / 2);
                if (m == null) break;
                int w = Math.Min(r.Width, m.WorkArea.Width), h = Math.Min(r.Height, m.WorkArea.Height);
                int x = m.WorkArea.Left + (m.WorkArea.Width - w) / 2, y = m.WorkArea.Top + (m.WorkArea.Height - h) / 2;
                Place(hwnd, new ScreenRect { Left = x, Top = y, Right = x + w, Bottom = y + h });
                break;
            }
            case TriggerActionType.AlwaysOnTop: if (!WindowTools.IsTopmost(hwnd)) WindowTools.ToggleTopmost(hwnd); break;
            case TriggerActionType.NotAlwaysOnTop: if (WindowTools.IsTopmost(hwnd)) WindowTools.ToggleTopmost(hwnd); break;
            case TriggerActionType.SetOpacity: WindowTools.SetOpacity(hwnd, Math.Clamp(a.Number, 10, 100)); break;
            case TriggerActionType.HideToTray: App.TrayHideService.Hide(hwnd); break;
            case TriggerActionType.Close: PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); break;

            case TriggerActionType.TurnMonitorOff:
                if (FindMonitorExact(a, monitors) is { } off) MonitorPower.TurnOff(off);
                break;
            case TriggerActionType.TurnMonitorOn:
                if (MonitorPower.FindTurnedOff(a.Monitor, a.MonitorName) is { } on) MonitorPower.TurnOn(on);
                break;
            case TriggerActionType.MakeMainMonitor:
                if (FindMonitorExact(a, monitors) is { } main) MonitorPower.MakePrimary(main);
                break;
            case TriggerActionType.ApplyDisplayProfile:
                if (!string.IsNullOrWhiteSpace(a.Text)) App.MonitorProfileService.ApplyProfile(a.Text);
                break;
            case TriggerActionType.SetSoundOutput:
            {
                var output = AudioDeviceService.Find(AudioDeviceService.GetOutputs(), a.Extra, a.Text);
                if (output != null) AudioDeviceService.SetDefaultOutput(output.Id);
                break;
            }
            case TriggerActionType.RestoreDesktopIcons:
            {
                var layout = App.SettingsService.Load().DesktopIcons.Saved.FirstOrDefault(l => l.Name == a.Text);
                if (layout != null) DesktopIconService.Restore(layout);
                break;
            }
            case TriggerActionType.RestoreWindowLayout:
            {
                var profile = App.SettingsService.Load().WindowProfiles.FirstOrDefault(l => l.Name == a.Text);
                if (profile != null) _ = App.WindowService.RestorePositionsAsync(profile);
                break;
            }
            case TriggerActionType.ShowNotification:
                Notification?.Invoke("MonitorFusion", string.IsNullOrWhiteSpace(a.Text) ? Loc.T("Trigger ran") : a.Text);
                break;
            case TriggerActionType.RunProgram:
                if (!string.IsNullOrWhiteSpace(a.Text))
                    Process.Start(new ProcessStartInfo(a.Text, a.Extra) { UseShellExecute = true });
                break;
        }
    }

    /// <summary>Moves a window (restoring it first if it is maximized) so its visible frame covers <paramref name="r"/>.</summary>
    private static void Place(IntPtr hwnd, ScreenRect r)
        => WindowPlacementHelper.MoveToVisibleRect(hwnd, r.Left, r.Top, r.Width, r.Height);

    /// <summary>The action's monitor: by stable key, then by name, else the primary monitor.</summary>
    private static MonitorInfo? FindMonitor(TriggerAction a, List<MonitorInfo> monitors)
        => monitors.FirstOrDefault(m => MonitorKey.For(m) == a.Monitor)
           ?? monitors.FirstOrDefault(m => !string.IsNullOrEmpty(a.MonitorName) && m.FriendlyName == a.MonitorName)
           ?? monitors.FirstOrDefault(m => m.IsPrimary);

    /// <summary>Like <see cref="FindMonitor"/>, but without falling back to the primary monitor (turning off the wrong monitor would be bad).</summary>
    private static MonitorInfo? FindMonitorExact(TriggerAction a, List<MonitorInfo> monitors)
        => monitors.FirstOrDefault(m => MonitorKey.For(m) == a.Monitor)
           ?? monitors.FirstOrDefault(m => !string.IsNullOrEmpty(a.MonitorName) && m.FriendlyName == a.MonitorName);

    private static void Log(string message)
    {
        Debug.WriteLine($"[Triggers] {message}");
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorFusion", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "triggers.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch { }
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    private delegate void WinEventDelegate(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventDelegate cb, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize, dwTime; }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private const int OBJID_WINDOW = 0;
    private const uint GA_ROOT = 2;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80;
    private const int SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_RESTORE = 9;
    private const uint WM_CLOSE = 0x0010;
}
