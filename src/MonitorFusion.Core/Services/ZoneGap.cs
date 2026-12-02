using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Space between snapped windows. Edges shared with a neighbouring zone move in by half the
/// gap, edges on the border of the work area by the full gap, so two windows side by side end
/// up exactly <c>gap</c> apart and every window keeps <c>gap</c> from the screen edges.
/// </summary>
public static class ZoneGap
{
    /// <summary>
    /// Shrinks <paramref name="zone"/> (a zone or a union of zones inside
    /// <paramref name="workArea"/>) by the gap. <paramref name="gapPx"/> is in physical pixels.
    /// </summary>
    public static ScreenRect Apply(ScreenRect zone, ScreenRect workArea, int gapPx)
    {
        if (gapPx <= 0) return new ScreenRect { Left = zone.Left, Top = zone.Top, Right = zone.Right, Bottom = zone.Bottom };

        int half = gapPx / 2, rest = gapPx - half; // odd gaps: the two halves still add up to gapPx
        int left   = zone.Left   + (zone.Left   <= workArea.Left   ? gapPx : rest);
        int top    = zone.Top    + (zone.Top    <= workArea.Top    ? gapPx : rest);
        int right  = zone.Right  - (zone.Right  >= workArea.Right  ? gapPx : half);
        int bottom = zone.Bottom - (zone.Bottom >= workArea.Bottom ? gapPx : half);

        // Never collapse a zone: keep at least a small window if the gap is huge.
        if (right - left < 32) { int c = (zone.Left + zone.Right) / 2; left = c - 16; right = c + 16; }
        if (bottom - top < 32) { int c = (zone.Top + zone.Bottom) / 2; top = c - 16; bottom = c + 16; }
        return new ScreenRect { Left = left, Top = top, Right = right, Bottom = bottom };
    }

    /// <summary>Gap in physical pixels for a monitor: <paramref name="gapDip"/> scaled by its DPI.</summary>
    public static int ToPixels(int gapDip, MonitorInfo monitor)
        => gapDip <= 0 ? 0 : (int)Math.Round(gapDip * (monitor.DpiScale > 0 ? monitor.DpiScale / 100.0 : 1.0));
}
