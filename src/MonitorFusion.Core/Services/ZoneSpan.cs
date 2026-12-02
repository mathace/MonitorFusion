using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Multi-zone selection while dragging (hold the span key and move across zones): the zone
/// where the selection started and the zone under the cursor define a bounding box, and every
/// zone that reaches into that box is selected. The window then fills the bounding box of the
/// selected zones. Same rule as FancyZones, so a 4-column layout can become 2+1+1 on the fly.
/// </summary>
public static class ZoneSpan
{
    /// <summary>Indexes of the zones selected between <paramref name="anchor"/> and <paramref name="current"/>.</summary>
    public static List<int> Select(int anchor, int current, IReadOnlyList<ScreenRect> zones)
    {
        if (anchor < 0 || anchor >= zones.Count) return new();
        if (current < 0 || current >= zones.Count || current == anchor) return new() { anchor };

        var box = Union(zones[anchor], zones[current]);

        // Selecting can pull in a zone that sticks out of the box (an L-shaped layout);
        // grow the box until it contains every selected zone, so the result is a rectangle.
        var selected = new List<int>();
        for (int pass = 0; pass < zones.Count; pass++)
        {
            selected.Clear();
            var grown = box;
            for (int i = 0; i < zones.Count; i++)
            {
                if (!Overlaps(zones[i], box)) continue;
                selected.Add(i);
                grown = Union(grown, zones[i]);
            }
            if (Same(grown, box)) break;
            box = grown;
        }
        return selected;
    }

    /// <summary>The rectangle a window fills for a selection: the bounding box of its zones.</summary>
    public static ScreenRect Bounds(IEnumerable<int> selection, IReadOnlyList<ScreenRect> zones)
    {
        ScreenRect? result = null;
        foreach (int i in selection)
            result = result == null ? Copy(zones[i]) : Union(result, zones[i]);
        return result ?? new ScreenRect();
    }

    private static bool Overlaps(ScreenRect a, ScreenRect b)
        => Math.Min(a.Right, b.Right) > Math.Max(a.Left, b.Left)
        && Math.Min(a.Bottom, b.Bottom) > Math.Max(a.Top, b.Top);

    private static ScreenRect Union(ScreenRect a, ScreenRect b) => new()
    {
        Left = Math.Min(a.Left, b.Left), Top = Math.Min(a.Top, b.Top),
        Right = Math.Max(a.Right, b.Right), Bottom = Math.Max(a.Bottom, b.Bottom),
    };

    private static ScreenRect Copy(ScreenRect r) => new() { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };

    private static bool Same(ScreenRect a, ScreenRect b)
        => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
}
