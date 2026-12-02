using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

public enum ZoneDirection { Left, Right, Up, Down }

/// <summary>
/// Picks the zone a window should move to when the user presses a direction key.
/// Pure geometry on physical-pixel rectangles, so it works across monitors: the zones of
/// every monitor are passed in together and the nearest one in the requested direction wins.
/// </summary>
public static class ZoneNavigator
{
    /// <summary>How much of the window must coincide with a zone to count as "snapped into it".</summary>
    public const double SnappedOverlap = 0.85;

    /// <summary>
    /// Returns the index of the zone to move to, or -1 to stay put.
    /// A window that is not in any zone goes to the zone under its centre (or the nearest zone);
    /// a window already in a zone moves to the nearest zone in <paramref name="direction"/>.
    /// </summary>
    public static int FindTarget(ScreenRect window, IReadOnlyList<ScreenRect> zones, ZoneDirection direction)
    {
        if (zones.Count == 0) return -1;

        int current = FindOccupiedZone(window, zones);
        if (current < 0)
            return ZoneUnder(window, zones);

        var from = zones[current];
        double fx = CenterX(from), fy = CenterY(from);

        int best = -1;
        double bestScore = double.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            if (i == current) continue;
            var z = zones[i];
            double zx = CenterX(z), zy = CenterY(z);

            // Distance along the requested direction (must be positive) and how far the zone
            // sits off that line. Zones that share a row/column are strongly preferred.
            double along, perpGap, perpOffset;
            switch (direction)
            {
                case ZoneDirection.Left:
                    along = fx - zx; perpGap = Gap(from.Top, from.Bottom, z.Top, z.Bottom); perpOffset = Math.Abs(zy - fy); break;
                case ZoneDirection.Right:
                    along = zx - fx; perpGap = Gap(from.Top, from.Bottom, z.Top, z.Bottom); perpOffset = Math.Abs(zy - fy); break;
                case ZoneDirection.Up:
                    along = fy - zy; perpGap = Gap(from.Left, from.Right, z.Left, z.Right); perpOffset = Math.Abs(zx - fx); break;
                default:
                    along = zy - fy; perpGap = Gap(from.Left, from.Right, z.Left, z.Right); perpOffset = Math.Abs(zx - fx); break;
            }
            if (along <= 1) continue;
            // Must lie more in the requested direction than off to the side: pressing Up in a
            // G9 column must not jump to the Dell just because its centre sits a bit higher.
            if (perpGap > along) continue;

            double score = along + perpGap * 3 + perpOffset * 0.25;
            if (score < bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    /// <summary>The zone the window fills (intersection over union above <see cref="SnappedOverlap"/>), or -1.</summary>
    public static int FindOccupiedZone(ScreenRect window, IReadOnlyList<ScreenRect> zones)
    {
        int best = -1;
        double bestIou = SnappedOverlap;
        for (int i = 0; i < zones.Count; i++)
        {
            double iou = IntersectionOverUnion(window, zones[i]);
            if (iou >= bestIou) { bestIou = iou; best = i; }
        }
        return best;
    }

    private static int ZoneUnder(ScreenRect window, IReadOnlyList<ScreenRect> zones)
    {
        int cx = (window.Left + window.Right) / 2, cy = (window.Top + window.Bottom) / 2;
        int best = -1;
        double bestDist = double.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            if (zones[i].Contains(cx, cy)) return i;
            double dx = CenterX(zones[i]) - cx, dy = CenterY(zones[i]) - cy;
            double d = dx * dx + dy * dy;
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    private static double CenterX(ScreenRect r) => (r.Left + r.Right) / 2.0;
    private static double CenterY(ScreenRect r) => (r.Top + r.Bottom) / 2.0;

    /// <summary>Distance between two intervals on one axis; 0 when they overlap.</summary>
    private static double Gap(int aStart, int aEnd, int bStart, int bEnd)
        => Math.Max(0, Math.Max(aStart, bStart) - Math.Min(aEnd, bEnd));

    private static double IntersectionOverUnion(ScreenRect a, ScreenRect b)
    {
        long iw = Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left));
        long ih = Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));
        long inter = iw * ih;
        long union = (long)a.Width * a.Height + (long)b.Width * b.Height - inter;
        return union <= 0 ? 0 : (double)inter / union;
    }
}
