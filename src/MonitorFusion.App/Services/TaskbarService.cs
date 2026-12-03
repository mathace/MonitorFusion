using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using MonitorFusion.App.Views;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>A window shown on a MonitorFusion taskbar.</summary>
internal sealed record TaskbarItem(IntPtr Handle, string Title, string ProgramPath, ScreenRect Rect, bool Minimized);

/// <summary>
/// Runs MonitorFusion's taskbars, one per monitor (by default not on the main monitor, which
/// has the Windows taskbar). It watches window changes with one WinEvent hook and refreshes
/// all taskbars at most four times a second; window order is kept stable (first seen first).
/// </summary>
public class TaskbarService
{
    private readonly MonitorDetectionService _monitorService;
    private readonly SettingsService _settingsService;
    private readonly Dictionary<string, TaskbarWindow> _taskbars = new();
    private readonly List<IntPtr> _order = new();
    private readonly DispatcherTimer _refresh;
    private WinEventDelegate? _callback;
    private IntPtr _hook, _foregroundHook;
    private bool _isRunning;

    public TaskbarService(MonitorDetectionService monitorService, SettingsService settingsService)
    {
        _monitorService = monitorService;
        _settingsService = settingsService;
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _refresh.Tick += (_, _) => { _refresh.Stop(); RefreshButtons(); };
        SystemEvents.DisplaySettingsChanged += (_, _) =>
        {
            if (_isRunning) Application.Current.Dispatcher.BeginInvoke(RebuildTaskbars);
        };
    }

    public void Start()
    {
        if (_isRunning) return;
        _isRunning = true;
        _callback = OnWinEvent;
        _hook = SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_NAMECHANGE, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        RebuildTaskbars();
    }

    public void Stop()
    {
        if (!_isRunning) return;
        _isRunning = false;
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        _hook = _foregroundHook = IntPtr.Zero;
        _refresh.Stop();
        foreach (var taskbar in _taskbars.Values) taskbar.Close();
        _taskbars.Clear();
    }

    public void ReloadSettings()
    {
        Stop();
        if (_settingsService.Load().Taskbar.Enabled) Start();
    }

    private void OnWinEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != OBJID_WINDOW || idChild != 0) return;
        if (type == EVENT_OBJECT_DESTROY) WindowIcons.Forget(hwnd);
        if (!_refresh.IsEnabled) _refresh.Start();   // throttled: at most every 250 ms
    }

    private void RebuildTaskbars()
    {
        foreach (var taskbar in _taskbars.Values) taskbar.Close();
        _taskbars.Clear();
        var settings = _settingsService.Load().Taskbar;
        if (!settings.Enabled) return;

        foreach (var monitor in _monitorService.GetAllMonitors())
        {
            if (monitor.IsPrimary && !settings.ShowOnAllMonitors) continue;
            var taskbar = new TaskbarWindow(monitor, settings);
            taskbar.Show();
            _taskbars[MonitorKey.For(monitor)] = taskbar;
        }
        RefreshButtons();
    }

    /// <summary>Gives every taskbar the windows on its monitor (or all windows), in a stable order.</summary>
    internal void RefreshButtons()
    {
        if (!_isRunning || _taskbars.Count == 0) return;
        var windows = SwitcherWindows.List(IntPtr.Zero);
        var alive = windows.Select(w => w.Handle).ToHashSet();
        _order.RemoveAll(h => !alive.Contains(h));
        foreach (var w in windows.AsEnumerable().Reverse())   // Z order is newest first; append oldest first
            if (!_order.Contains(w.Handle)) _order.Add(w.Handle);

        var byHandle = windows.ToDictionary(w => w.Handle);
        var items = _order.Where(byHandle.ContainsKey).Select(h =>
        {
            var w = byHandle[h];
            return new TaskbarItem(h, w.Title, WindowIcons.ProgramPath(h), w.Rect, w.Minimized);
        }).ToList();

        var settings = _settingsService.Load().Taskbar;
        IntPtr foreground = GetForegroundWindow();
        foreach (var taskbar in _taskbars.Values)
        {
            var mine = settings.ShowOnlyCurrentMonitorWindows
                ? items.Where(i => taskbar.Monitor.Bounds.Contains(i.Rect.Left + i.Rect.Width / 2, i.Rect.Top + i.Rect.Height / 2)).ToList()
                : items;
            taskbar.ShowWindows(mine, foreground);
        }
    }

    /// <summary>Pins or unpins a program on every taskbar.</summary>
    internal void TogglePin(string programPath)
    {
        var all = _settingsService.Load();
        if (all.Taskbar.Pinned.RemoveAll(p => string.Equals(p, programPath, StringComparison.OrdinalIgnoreCase)) == 0)
            all.Taskbar.Pinned.Add(programPath);
        _settingsService.Save(all);
        foreach (var t in _taskbars.Values) t.UpdatePinned(all.Taskbar.Pinned);
        RefreshButtons();
    }

    private delegate void WinEventDelegate(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventDelegate cb, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private const int OBJID_WINDOW = 0;
}
