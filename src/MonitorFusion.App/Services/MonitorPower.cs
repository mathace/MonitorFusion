using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Turning monitors off and on and choosing the main monitor, shared by the tray menu, the
/// triggers and the remote control. Turned-off monitors are remembered in the settings, so
/// they can be turned on again even after MonitorFusion restarts.
/// </summary>
internal static class MonitorPower
{
    public static (bool Ok, string Message) TurnOff(MonitorInfo monitor)
    {
        var all = App.MonitorService.GetAllMonitors();
        var (ok, message, saved) = DisplayTopology.TurnOff(monitor, all);
        if (ok && saved != null)
        {
            var settings = App.SettingsService.Load();
            settings.TurnedOffMonitors.RemoveAll(m => m.DeviceName == saved.DeviceName || (saved.StableId != "" && m.StableId == saved.StableId));
            settings.TurnedOffMonitors.Add(saved);
            App.SettingsService.Save(settings);
        }
        return (ok, message);
    }

    public static (bool Ok, string Message) TurnOn(TurnedOffMonitor saved)
    {
        var (ok, message) = DisplayTopology.TurnOn(saved);
        if (ok)
        {
            var settings = App.SettingsService.Load();
            settings.TurnedOffMonitors.RemoveAll(m => m.DeviceName == saved.DeviceName);
            App.SettingsService.Save(settings);
        }
        return (ok, message);
    }

    public static (bool Ok, string Message) MakePrimary(MonitorInfo monitor)
        => DisplayTopology.MakePrimary(monitor, App.MonitorService.GetAllMonitors());

    /// <summary>A turned-off monitor by its stable key or name (for triggers).</summary>
    public static TurnedOffMonitor? FindTurnedOff(string key, string name)
        => App.SettingsService.Load().TurnedOffMonitors.FirstOrDefault(m =>
               (!string.IsNullOrEmpty(key) && (m.StableId == key || m.DeviceName == key)) || (!string.IsNullOrEmpty(name) && m.Name == name));
}
