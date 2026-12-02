namespace MonitorFusion.Core.Models;

/// <summary>
/// Keys per-monitor settings (wallpapers, nicknames) by the monitor's stable device path
/// instead of its \\.\DISPLAYn name, which Windows can renumber on wake or replug.
/// Settings saved under the old \\.\DISPLAYn key are still found, and moved to the stable
/// key the next time they are written.
/// </summary>
public static class MonitorKey
{
    /// <summary>The key new settings are stored under.</summary>
    public static string For(MonitorInfo monitor)
        => string.IsNullOrEmpty(monitor.StableId) ? monitor.DeviceId : monitor.StableId;

    /// <summary>Looks up the value for <paramref name="monitor"/>: stable key first, then the legacy key.</summary>
    public static bool TryGet<T>(IDictionary<string, T> map, MonitorInfo monitor, out T value)
    {
        if (!string.IsNullOrEmpty(monitor.StableId) && map.TryGetValue(monitor.StableId, out value!))
            return true;
        return map.TryGetValue(monitor.DeviceId, out value!);
    }

    /// <summary>
    /// Like <see cref="TryGet{T}"/>, but a value found under the legacy key is moved to the
    /// stable key, so later edits are saved under the identifier that survives renumbering.
    /// </summary>
    public static bool TryGetAndMigrate<T>(IDictionary<string, T> map, MonitorInfo monitor, out T value)
    {
        if (!TryGet(map, monitor, out value)) return false;
        Set(map, monitor, value);
        return true;
    }

    /// <summary>Stores <paramref name="value"/> under the stable key, dropping any legacy entry.</summary>
    public static void Set<T>(IDictionary<string, T> map, MonitorInfo monitor, T value)
    {
        Remove(map, monitor);
        map[For(monitor)] = value;
    }

    /// <summary>Removes the value for <paramref name="monitor"/> under both keys.</summary>
    public static void Remove<T>(IDictionary<string, T> map, MonitorInfo monitor)
    {
        map.Remove(monitor.DeviceId);
        if (!string.IsNullOrEmpty(monitor.StableId))
            map.Remove(monitor.StableId);
    }
}
