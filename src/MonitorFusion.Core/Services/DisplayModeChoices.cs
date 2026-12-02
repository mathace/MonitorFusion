using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>One entry of the quick resolution menu.</summary>
public sealed record ModeChoice(int Width, int Height, int RefreshRate, string Aspect, bool IsCurrent)
{
    public string Label => $"{Width} × {Height}  ·  {RefreshRate} Hz  ·  {Aspect}";
}

/// <summary>
/// Turns the long list of modes a monitor reports into a short menu: one entry per
/// resolution at its highest refresh rate (the current resolution at the current rate),
/// largest first, with the aspect ratio so 32:9 and 16:9 modes are easy to tell apart.
/// </summary>
public static class DisplayModeChoices
{
    private static readonly HashSet<string> Widescreen = new() { "32:9", "21:9", "16:9", "16:10" };

    public static List<ModeChoice> Build(IEnumerable<DisplayMode> modes, MonitorInfo current, int maxEntries = 10, int minWidth = 1280)
    {
        var byResolution = modes
            .Where(m => m.Width >= minWidth && m.Height > 0 && m.RefreshRate > 1)
            .GroupBy(m => (m.Width, m.Height));

        var choices = new List<ModeChoice>();
        foreach (var group in byResolution)
        {
            bool isCurrent = group.Key.Width == current.Width && group.Key.Height == current.Height;
            int hz = isCurrent && group.Any(m => m.RefreshRate == current.RefreshRate)
                ? current.RefreshRate
                : group.Max(m => m.RefreshRate);
            choices.Add(new ModeChoice(group.Key.Width, group.Key.Height, hz, AspectOf(group.Key.Width, group.Key.Height), isCurrent));
        }

        if (choices.Count == 0) return choices;

        // The monitor's own aspect ratio (that of its largest mode) comes first: for a 32:9
        // G9 that is 7680×2160, 5120×1440, 3840×1080. Other widescreen modes from 1920 px
        // wide follow; small and 4:3 / 5:4 modes are left out unless they are the current one.
        string native = choices.OrderByDescending(c => (long)c.Width * c.Height).First().Aspect;
        var ordered = choices
            .Where(c => c.IsCurrent || c.Aspect == native || (Widescreen.Contains(c.Aspect) && c.Width >= 1920))
            .OrderByDescending(c => c.Aspect == native)
            .ThenByDescending(c => (long)c.Width * c.Height)
            .ThenByDescending(c => c.Width)
            .ToList();
        var top = ordered.Take(maxEntries).ToList();
        // The current mode always stays in the menu, even if it is a small one.
        if (!top.Any(c => c.IsCurrent) && ordered.FirstOrDefault(c => c.IsCurrent) is { } cur)
            top[^1] = cur;
        return top;
    }

    /// <summary>Common name of an aspect ratio ("32:9", "16:9", "21:9", …) or the reduced ratio.</summary>
    public static string AspectOf(int width, int height)
    {
        double r = (double)width / height;
        (double Ratio, string Name)[] known =
        {
            (32.0 / 9, "32:9"), (32.0 / 10, "32:10"), (21.0 / 9, "21:9"), (16.0 / 9, "16:9"),
            (16.0 / 10, "16:10"), (4.0 / 3, "4:3"), (5.0 / 4, "5:4"), (3.0 / 2, "3:2"),
        };
        foreach (var (ratio, name) in known)
            if (Math.Abs(r - ratio) < 0.02) return name;
        // 2560×1080 and 3440×1440 are marketed as 21:9 although they are 64:27 / 43:18
        if (r > 2.3 && r < 2.45) return "21:9";
        int g = Gcd(width, height);
        return $"{width / g}:{height / g}";
    }

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
}
