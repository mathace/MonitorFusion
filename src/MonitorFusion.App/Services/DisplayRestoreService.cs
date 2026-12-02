using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Puts windows back after the display setup changes and then returns to a known state —
/// typically a large monitor that disconnects while asleep: Windows moves its windows to the
/// remaining monitor and leaves them there when it comes back.
///
/// While the setup is stable, window positions are recorded every few seconds, one snapshot
/// per display topology. On a display change (or system suspend/resume) recording pauses
/// until the setup has stayed unchanged for a short settle delay, because monitors can
/// connect and disconnect several times while waking. If the settled topology has a
/// snapshot, the windows that moved are restored from it.
/// </summary>
public sealed class DisplayRestoreService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private readonly SettingsService _settingsService;
    private readonly object _lock = new();
    private readonly Dictionary<string, LayoutSnapshot> _snapshots = new();
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;

    // Only one restore at a time. Moving windows can take seconds (busy apps), and a waking
    // monitor keeps sending display events meanwhile, so the settle timer can fire again
    // while a restore is still running.
    private readonly SemaphoreSlim _restoreGate = new(1, 1);

    private DisplayRestoreSettings _settings = new();
    private Timer? _snapshotTimer;
    private Timer? _settleTimer;
    private string _stableTopology = string.Empty;
    private bool _changePending;   // a display/power change happened and has not settled yet
    private int _changeGeneration; // bumped on every change, so a restore can tell if another arrived
    private bool _suspended;       // system is going to sleep
    private bool _running;

    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MonitorFusion", "logs", "display-restore.log");

    public DisplayRestoreService(MonitorDetectionService monitorService, SettingsService settingsService)
    {
        _monitorService = monitorService;
        _settingsService = settingsService;
    }

    public void Start()
    {
        lock (_lock)
        {
            _settings = _settingsService.Load().DisplayRestore;
            if (!_settings.Enabled || _running) return;
            _running = true;

            _stableTopology = WindowLayoutSnapshotter.TopologyOf(_monitorService.GetAllMonitors());
            int interval = Math.Max(1, _settings.SnapshotIntervalSeconds) * 1000;
            _snapshotTimer = new Timer(_ => TakeSnapshot(), null, 0, interval);
            _settleTimer = new Timer(_ => OnSettled(), null, Timeout.Infinite, Timeout.Infinite);
        }

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Log($"started; topology {_stableTopology}");
    }

    public void Stop()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        lock (_lock)
        {
            if (!_running) return;
            _running = false;
            _snapshotTimer?.Dispose(); _snapshotTimer = null;
            _settleTimer?.Dispose();   _settleTimer = null;
            _snapshots.Clear();
            _changePending = false;
        }
        Log("stopped");
    }

    /// <summary>Applies changed settings (enable/disable, intervals).</summary>
    public void ReloadSettings()
    {
        Stop();
        Start();
    }

    public void Dispose() => Stop();

    // ── Recording ─────────────────────────────────────────────────────────────

    private void TakeSnapshot()
    {
        try
        {
            lock (_lock)
            {
                if (!_running || _changePending || _suspended) return;

                var monitors = _monitorService.GetAllMonitors();
                string topology = WindowLayoutSnapshotter.TopologyOf(monitors);

                // The setup changed but the event has not arrived yet: windows may already be
                // moving, so this is not a state worth remembering.
                if (topology != _stableTopology) { BeginChange("topology changed before event"); return; }

                _snapshots[topology] = WindowLayoutSnapshotter.Capture(monitors, _ownProcessId);
            }
        }
        catch (Exception ex) { Log($"snapshot failed: {ex.Message}"); }
    }

    // ── Change detection ──────────────────────────────────────────────────────

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        lock (_lock) BeginChange("display settings changed");
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        lock (_lock)
        {
            if (e.Mode == PowerModes.Suspend)
            {
                _suspended = true;
                Log("system suspending; recording paused");
            }
            else if (e.Mode == PowerModes.Resume)
            {
                _suspended = false;
                BeginChange("system resumed");
            }
        }
    }

    /// <summary>Pauses recording and (re)starts the settle timer. Call with the lock held.</summary>
    private void BeginChange(string reason)
    {
        if (!_running) return;
        if (!_changePending) Log($"{reason}; waiting for the display setup to settle");
        _changePending = true;
        _changeGeneration++;
        _settleTimer?.Change(Math.Max(500, _settings.SettleDelayMs), Timeout.Infinite);
    }

    private void OnSettled()
    {
        if (!_restoreGate.Wait(0))
        {
            // The running restore finishes first; this one runs after another settle delay.
            lock (_lock)
            {
                if (!_running) return;
                Log("a restore is still running; trying again after the settle delay");
                _settleTimer?.Change(Math.Max(500, _settings.SettleDelayMs), Timeout.Infinite);
            }
            return;
        }

        try { SettleAndRestore(); }
        finally { _restoreGate.Release(); }
    }

    private void SettleAndRestore()
    {
        LayoutSnapshot? snapshot;
        string topology;
        int generation;
        lock (_lock)
        {
            if (!_running || _suspended) return;
            generation = _changeGeneration;

            var monitors = _monitorService.GetAllMonitors();
            topology = WindowLayoutSnapshotter.TopologyOf(monitors);

            // (Any further display event restarts the settle timer, so reaching this point
            // means nothing changed for the whole settle delay.)
            bool topologyChanged = topology != _stableTopology;
            _stableTopology = topology;
            _snapshots.TryGetValue(topology, out snapshot);

            Log(topologyChanged
                ? $"settled on {topology} ({monitors.Count} monitor(s))"
                : "settled on the same setup as before");
        }

        try
        {
            if (snapshot == null)
            {
                Log("no saved layout for this setup yet; nothing to restore");
            }
            else
            {
                // Outside the lock: moving other apps' windows can block on a busy app.
                var result = WindowLayoutSnapshotter.Restore(snapshot, Log);
                Log($"restore from snapshot of {snapshot.TakenAt:HH:mm:ss}: {result.Restored} moved, " +
                    $"{result.Unchanged} already in place, {result.Gone} closed since");

                // Some apps finish their own DPI/monitor handling a moment later and move
                // again; a second pass catches those.
                if (result.Restored > 0)
                {
                    Thread.Sleep(1000);
                    var second = WindowLayoutSnapshotter.Restore(snapshot, Log);
                    if (second.Restored > 0)
                        Log($"second pass: {second.Restored} moved again");
                }
            }
        }
        catch (Exception ex) { Log($"restore failed: {ex.Message}"); }
        finally
        {
            // Recording resumes with the restored layout — unless another change arrived while
            // restoring, in which case its own settle timer is already running.
            lock (_lock)
                if (_changeGeneration == generation) _changePending = false;
        }
    }

    // ── Log ───────────────────────────────────────────────────────────────────

    private static readonly object LogLock = new();

    private static void Log(string message)
    {
        Debug.WriteLine($"[DisplayRestore] {message}");
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > 512 * 1024)
                    File.Move(LogPath, LogPath + ".old", overwrite: true);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never break restoring */ }
    }
}
