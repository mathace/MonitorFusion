namespace MonitorFusion.Core.Models;

/// <summary>
/// A collection of zones defined for one specific monitor.
/// Each monitor can have one active layout; layouts survive resolution changes
/// because zones are stored as fractions (0.0–1.0) of the monitor's dimensions.
/// </summary>
public class ZoneLayout
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "Custom Layout";

    /// <summary>GDI device name (e.g. \\.\DISPLAY1). Can be renumbered by Windows; kept for old settings.</summary>
    public string MonitorDeviceId { get; set; } = string.Empty;

    /// <summary>Device interface path of the monitor (see <see cref="MonitorInfo.StableId"/>).</summary>
    public string MonitorStableId { get; set; } = string.Empty;

    /// <summary>EDID hardware ID of the monitor (see <see cref="MonitorInfo.HardwareId"/>).</summary>
    public string MonitorHardwareId { get; set; } = string.Empty;

    public List<ZoneDefinition> Zones { get; set; } = new();

    /// <summary>Records which monitor this layout belongs to, using every identifier available.</summary>
    public void AssignTo(MonitorInfo monitor)
    {
        MonitorDeviceId   = monitor.DeviceId;
        MonitorStableId   = monitor.StableId;
        MonitorHardwareId = monitor.HardwareId;
    }

    /// <summary>
    /// Finds the layout saved for <paramref name="monitor"/>. Tries the stable device path
    /// first, then the hardware ID (only when exactly one connected monitor has it, so two
    /// identical monitors are not confused), then the legacy GDI device name for layouts
    /// saved before stable IDs existed.
    /// </summary>
    public static ZoneLayout? FindFor(IEnumerable<ZoneLayout> layouts, MonitorInfo monitor,
        IReadOnlyCollection<MonitorInfo> connected)
    {
        var list = layouts as IList<ZoneLayout> ?? layouts.ToList();

        if (!string.IsNullOrEmpty(monitor.StableId))
        {
            var byStable = list.FirstOrDefault(l =>
                string.Equals(l.MonitorStableId, monitor.StableId, StringComparison.OrdinalIgnoreCase));
            if (byStable != null) return byStable;
        }

        if (!string.IsNullOrEmpty(monitor.HardwareId) &&
            connected.Count(m => string.Equals(m.HardwareId, monitor.HardwareId,
                StringComparison.OrdinalIgnoreCase)) == 1)
        {
            var byHardware = list.FirstOrDefault(l =>
                string.Equals(l.MonitorHardwareId, monitor.HardwareId, StringComparison.OrdinalIgnoreCase));
            if (byHardware != null) return byHardware;
        }

        return list.FirstOrDefault(l =>
            string.IsNullOrEmpty(l.MonitorStableId) && l.MonitorDeviceId == monitor.DeviceId);
    }
}

/// <summary>
/// A single rectangular zone defined as fractions of its monitor's size.
/// </summary>
public class ZoneDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;

    /// <summary>Left edge as a fraction of monitor width (0.0 = left, 1.0 = right)</summary>
    public double LeftPct { get; set; }

    /// <summary>Top edge as a fraction of monitor height (0.0 = top, 1.0 = bottom)</summary>
    public double TopPct { get; set; }

    /// <summary>Width as a fraction of monitor width</summary>
    public double WidthPct { get; set; }

    /// <summary>Height as a fraction of monitor height</summary>
    public double HeightPct { get; set; }

    /// <summary>
    /// Converts this zone to absolute screen pixel coordinates inside <paramref name="area"/>
    /// (normally the monitor's work area, so zones stay clear of the taskbar).
    /// Edges are rounded independently, so adjacent zones share an edge with no gap or overlap.
    /// </summary>
    public (int Left, int Top, int Width, int Height) ToPixels(ScreenRect area)
    {
        int left   = area.Left + (int)Math.Round(LeftPct * area.Width);
        int top    = area.Top  + (int)Math.Round(TopPct  * area.Height);
        int right  = area.Left + (int)Math.Round((LeftPct + WidthPct)  * area.Width);
        int bottom = area.Top  + (int)Math.Round((TopPct  + HeightPct) * area.Height);
        return (left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Returns true if the given screen point is inside this zone within <paramref name="area"/>.
    /// </summary>
    public bool HitTest(int screenX, int screenY, ScreenRect area)
    {
        var (left, top, width, height) = ToPixels(area);
        return screenX >= left && screenX < left + width
            && screenY >= top  && screenY < top  + height;
    }
}

/// <summary>
/// Global settings for the zone layout feature.
/// </summary>
public class ZoneSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Show the zone highlight overlay whenever a window is being dragged.</summary>
    public bool ShowOverlayOnDrag { get; set; } = true;

    /// <summary>Show a slim per-zone taskbar at the bottom of each zone.</summary>
    public bool ShowZoneTaskbars { get; set; } = false;

    /// <summary>
    /// Modifier key that must be held to activate zone snapping.
    /// "None" = always active, "Shift" = hold Shift, "Ctrl" = hold Ctrl.
    /// </summary>
    public string TriggerModifier { get; set; } = "None";

    /// <summary>
    /// Space between snapped windows and around the work-area edges, in DIPs (scaled by each
    /// monitor's DPI, so it looks the same on a 150% and a 100% display). 0 = windows touch.
    /// </summary>
    public int ZoneGap { get; set; } = 0;

    /// <summary>
    /// Key that stretches a dragged window over several zones: Ctrl, or Shift when Ctrl is
    /// already the activation key.
    /// </summary>
    public static string SpanKeyFor(string triggerModifier) => triggerModifier == "Ctrl" ? "Shift" : "Ctrl";

    /// <summary>All zone layouts, one per monitor.</summary>
    public List<ZoneLayout> Layouts { get; set; } = new();
}
