using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Keeps the desktop icons in place across resolution and monitor changes. While the display
/// setup is stable, the icon arrangement is recorded for that setup every few seconds. When
/// the setup changes, recording stops at once (so Windows' reshuffle is never recorded) and,
/// once the displays have settled, the arrangement last seen for the new setup is put back.
/// </summary>
internal sealed class DesktopIconWatcher : IDisposable
{
    private static readonly TimeSpan RecordInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(4);

    private readonly MonitorDetectionService _monitorService;
    private readonly SettingsService _settingsService;
    private readonly DispatcherTimer _recordTimer;
    private readonly DispatcherTimer _settleTimer;
    private bool _running;
    private bool _settling;
    private DesktopIconLayout? _pendingLayout;
    private string _lastError = string.Empty;   // a display profile's layout, used instead of the automatic one

    public DesktopIconWatcher(MonitorDetectionService monitorService, SettingsService settingsService)
    {
        _monitorService = monitorService;
        _settingsService = settingsService;
        _recordTimer = new DispatcherTimer { Interval = RecordInterval };
        _recordTimer.Tick += (_, _) => Record();
        _settleTimer = new DispatcherTimer { Interval = SettleDelay };
        _settleTimer.Tick += (_, _) => OnSettled();
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Record();
        _recordTimer.Start();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _recordTimer.Stop();
        _settleTimer.Stop();
    }

    public void Dispose() => Stop();

    /// <summary>
    /// Puts <paramref name="layout"/> back once the displays have settled after a profile was
    /// applied (straight away if the profile did not change the displays).
    /// </summary>
    public void RestoreWhenSettled(DesktopIconLayout layout)
    {
        _pendingLayout = layout;
        _recordTimer.Stop();
        _settling = true;
        _settleTimer.Stop();
        _settleTimer.Start();
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
        => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_running) return;
            _recordTimer.Stop();         // Windows is about to move the icons around
            _settling = true;
            _settleTimer.Stop();
            _settleTimer.Start();        // restarted by every further change while monitors wake up
        });

    private void OnSettled()
    {
        _settleTimer.Stop();
        _settling = false;
        try
        {
            var settings = _settingsService.Load().DesktopIcons;
            var layout = _pendingLayout;
            _pendingLayout = null;
            if (layout == null && settings.AutoRestore &&
                settings.PerDisplaySetup.TryGetValue(CurrentTopology(), out var remembered))
                layout = remembered;

            if (layout != null)
            {
                var result = DesktopIconService.Restore(layout);
                Log($"restored '{layout.Name}' for {CurrentTopology()}: {result}");
            }
        }
        catch (Exception ex) { Log("restore failed: " + ex.Message); }

        if (_running)
        {
            _recordTimer.Start();
            Record();
        }
    }

    private void Record()
    {
        if (_settling) return;
        try
        {
            var all = _settingsService.Load();
            if (!all.DesktopIcons.AutoRestore) return;
            var layout = DesktopIconService.Capture("Automatic");
            if (layout == null)
            {
                if (_lastError != DesktopIconService.LastError) Log("cannot read the desktop: " + DesktopIconService.LastError);
                _lastError = DesktopIconService.LastError;
                return;
            }
            _lastError = string.Empty;
            if (layout.Icons.Count == 0) return;

            string topology = CurrentTopology();
            if (all.DesktopIcons.PerDisplaySetup.TryGetValue(topology, out var known) &&
                DesktopIconService.SameArrangement(known, layout))
                return;

            all.DesktopIcons.PerDisplaySetup[topology] = layout;
            _settingsService.Save(all);
        }
        catch (Exception ex) { Log("record failed: " + ex.Message); }
    }

    private string CurrentTopology() => WindowLayoutSnapshotter.TopologyOf(_monitorService.GetAllMonitors());

    private static void Log(string message)
    {
        System.Diagnostics.Debug.WriteLine($"[DesktopIcons] {message}");
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorFusion", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "desktop-icons.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch { }
    }
}
