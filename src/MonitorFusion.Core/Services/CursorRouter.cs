using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>How the cursor crosses between monitors whose edges do not line up.</summary>
public enum EdgeCrossingMode
{
    /// <summary>Windows' own behaviour: the cursor stops where a monitor has no neighbour.</summary>
    Off,
    /// <summary>Where a neighbour is shorter, the cursor jumps across to its nearest point instead of sticking.</summary>
    Jump,
    /// <summary>Monitors of different heights are mapped onto each other proportionally (top to top, bottom to bottom).</summary>
    Scale,
}

/// <summary>
/// Decides where the cursor goes when it leaves a monitor. Pure geometry, so it can be tested
/// without moving the real cursor. Coordinates are physical pixels.
/// </summary>
public static class CursorRouter
{
    private const int Touch = 2;   // monitors closer than this count as neighbours

    /// <summary>
    /// Where the cursor should go when it moves from <paramref name="from"/> towards
    /// <paramref name="attempted"/> (the position Windows reports before it clamps the cursor),
    /// or null to let Windows handle the move.
    /// </summary>
    public static (int X, int Y)? Route(IReadOnlyList<ScreenRect> monitors, (int X, int Y) from, (int X, int Y) attempted,
        EdgeCrossingMode mode, bool wrapHorizontal, bool wrapVertical)
    {
        var source = Find(monitors, from.X, from.Y);
        if (source == null) return null;

        var target = Find(monitors, attempted.X, attempted.Y);
        if (target != null)
        {
            // Crossing onto a neighbour Windows allows: only remapped when heights are matched.
            if (mode != EdgeCrossingMode.Scale || target == source) return null;
            if (attempted.X >= source.Right || attempted.X < source.Left)
            {
                int y = ScaleAlong(from.Y, source.Top, source.Height, target.Top, target.Height);
                return y == attempted.Y ? null : (attempted.X, y);
            }
            if (attempted.Y >= source.Bottom || attempted.Y < source.Top)
            {
                int x = ScaleAlong(from.X, source.Left, source.Width, target.Left, target.Width);
                return x == attempted.X ? null : (x, attempted.Y);
            }
            return null;
        }

        // The cursor is pushed off the edge of its monitor into a place no monitor covers.
        if (attempted.X >= source.Right)
            return CrossSideways(monitors, source, from, attempted, toRight: true, mode, wrapHorizontal);
        if (attempted.X < source.Left)
            return CrossSideways(monitors, source, from, attempted, toRight: false, mode, wrapHorizontal);
        if (attempted.Y >= source.Bottom)
            return CrossVertically(monitors, source, from, attempted, down: true, mode, wrapVertical);
        if (attempted.Y < source.Top)
            return CrossVertically(monitors, source, from, attempted, down: false, mode, wrapVertical);
        return null;
    }

    private static (int, int)? CrossSideways(IReadOnlyList<ScreenRect> monitors, ScreenRect source,
        (int X, int Y) from, (int X, int Y) attempted, bool toRight, EdgeCrossingMode mode, bool wrap)
    {
        int y = Math.Clamp(attempted.Y, source.Top, source.Bottom - 1);
        int overshoot = toRight ? attempted.X - (source.Right - 1) : source.Left - attempted.X;

        ScreenRect? next = null;
        if (mode != EdgeCrossingMode.Off)
        {
            // Neighbours that touch this edge: the one nearest the cursor's height.
            next = monitors
                .Where(m => m != source && (toRight ? Math.Abs(m.Left - source.Right) <= Touch : Math.Abs(m.Right - source.Left) <= Touch))
                .Where(m => m.Bottom > source.Top && m.Top < source.Bottom)
                .OrderBy(m => DistanceAlong(y, m.Top, m.Bottom))
                .FirstOrDefault();
        }

        if (next == null && wrap)
        {
            // Wrap round to the far side of the desktop: of the monitors forming that edge,
            // the one nearest the cursor's height (this monitor itself when it is alone).
            int far = toRight ? monitors.Min(m => m.Left) : monitors.Max(m => m.Right);
            next = monitors
                .Where(m => Math.Abs((toRight ? m.Left : m.Right) - far) <= Touch)
                .OrderBy(m => DistanceAlong(y, m.Top, m.Bottom))
                .FirstOrDefault();
        }
        if (next == null) return null;

        int ny = mode == EdgeCrossingMode.Scale
            ? ScaleAlong(from.Y, source.Top, source.Height, next.Top, next.Height)
            : Math.Clamp(y, next.Top, next.Bottom - 1);
        int nx = toRight ? next.Left + overshoot - 1 : next.Right - overshoot;
        return (Math.Clamp(nx, next.Left, next.Right - 1), ny);
    }

    private static (int, int)? CrossVertically(IReadOnlyList<ScreenRect> monitors, ScreenRect source,
        (int X, int Y) from, (int X, int Y) attempted, bool down, EdgeCrossingMode mode, bool wrap)
    {
        int x = Math.Clamp(attempted.X, source.Left, source.Right - 1);
        int overshoot = down ? attempted.Y - (source.Bottom - 1) : source.Top - attempted.Y;

        ScreenRect? next = null;
        if (mode != EdgeCrossingMode.Off)
        {
            next = monitors
                .Where(m => m != source && (down ? Math.Abs(m.Top - source.Bottom) <= Touch : Math.Abs(m.Bottom - source.Top) <= Touch))
                .Where(m => m.Right > source.Left && m.Left < source.Right)
                .OrderBy(m => DistanceAlong(x, m.Left, m.Right))
                .FirstOrDefault();
        }

        if (next == null && wrap)
        {
            int far = down ? monitors.Min(m => m.Top) : monitors.Max(m => m.Bottom);
            next = monitors
                .Where(m => Math.Abs((down ? m.Top : m.Bottom) - far) <= Touch)
                .OrderBy(m => DistanceAlong(x, m.Left, m.Right))
                .FirstOrDefault();
        }
        if (next == null) return null;

        int nx = mode == EdgeCrossingMode.Scale
            ? ScaleAlong(from.X, source.Left, source.Width, next.Left, next.Width)
            : Math.Clamp(x, next.Left, next.Right - 1);
        int ny = down ? next.Top + overshoot - 1 : next.Bottom - overshoot;
        return (nx, Math.Clamp(ny, next.Top, next.Bottom - 1));
    }

    private static ScreenRect? Find(IReadOnlyList<ScreenRect> monitors, int x, int y)
    {
        foreach (var m in monitors)
            if (m.Contains(x, y)) return m;
        return null;
    }

    private static int DistanceAlong(int v, int start, int end)
        => v < start ? start - v : v >= end ? v - (end - 1) : 0;

    /// <summary>Maps <paramref name="v"/> from one span onto another of a different length.</summary>
    private static int ScaleAlong(int v, int fromStart, int fromLength, int toStart, int toLength)
    {
        if (fromLength <= 1 || toLength <= 1) return toStart;
        double f = (double)(v - fromStart) / (fromLength - 1);
        return toStart + (int)Math.Round(Math.Clamp(f, 0, 1) * (toLength - 1));
    }
}
