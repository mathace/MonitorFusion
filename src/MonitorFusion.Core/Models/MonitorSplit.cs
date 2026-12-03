namespace MonitorFusion.Core.Models;

/// <summary>
/// Splitting monitors into side-by-side parts that behave like separate screens: a window
/// maximized on a split monitor fills only the part it is in.
/// </summary>
public class MonitorSplitSettings
{
    /// <summary>Master switch: when off, maximizing works as usual on every monitor.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The split of each monitor, keyed by <see cref="MonitorKey.For"/>.</summary>
    public Dictionary<string, MonitorSplit> Monitors { get; set; } = new();

    /// <summary>The split configured for <paramref name="monitor"/>, or null when it is not split.</summary>
    public MonitorSplit? For(MonitorInfo monitor)
        => MonitorKey.TryGet(Monitors, monitor, out var split) && split.IsSplit ? split : null;
}

/// <summary>
/// One monitor's split: the relative widths of its parts from left to right, e.g. 1, 2, 1
/// for a wide centre part between two side strips.
/// </summary>
public class MonitorSplit
{
    public List<double> Columns { get; set; } = new();

    /// <summary>True when there are at least two parts with a usable width.</summary>
    public bool IsSplit => Columns.Count(c => c > 0) >= 2;

    /// <summary>Ready-made splits offered in the settings (relative widths).</summary>
    public static readonly IReadOnlyList<double[]> Templates = new[]
    {
        new double[] { 1, 1 },
        new double[] { 1, 1, 1 },
        new double[] { 1, 2, 1 },
        new double[] { 2, 1 },
        new double[] { 1, 2 },
        new double[] { 1, 1, 1, 1 },
    };

    /// <summary>Short label such as "1 : 2 : 1".</summary>
    public static string Describe(IEnumerable<double> columns)
        => string.Join(" : ", columns.Select(c => c.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// Parses "1:2:1" (also "1 2 1", "1,2,1" or "1/2/1"). Returns null unless it yields at
    /// least two positive widths, none more than 20 times another.
    /// </summary>
    public static List<double>? Parse(string text)
    {
        var parts = text.Split(new[] { ':', ' ', ',', ';', '/', '|' }, StringSplitOptions.RemoveEmptyEntries);
        var result = new List<double>();
        foreach (var p in parts)
        {
            if (!double.TryParse(p.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double v) || v <= 0 || v > 1000)
                return null;
            result.Add(v);
        }
        if (result.Count < 2 || result.Count > 8) return null;
        if (result.Max() / result.Min() > 20) return null;
        return result;
    }

    /// <summary>
    /// The parts inside <paramref name="area"/> (normally the monitor's work area), left to
    /// right. Edges are rounded once, so neighbouring parts share an edge exactly.
    /// </summary>
    public List<ScreenRect> PartsIn(ScreenRect area)
    {
        var widths = Columns.Where(c => c > 0).ToList();
        var parts = new List<ScreenRect>();
        if (widths.Count < 2) { parts.Add(area); return parts; }

        double total = widths.Sum(), acc = 0;
        int left = area.Left;
        foreach (var w in widths)
        {
            acc += w;
            int right = area.Left + (int)Math.Round(acc / total * area.Width);
            parts.Add(new ScreenRect { Left = left, Top = area.Top, Right = right, Bottom = area.Bottom });
            left = right;
        }
        return parts;
    }

    /// <summary>
    /// Index of the part a window belongs to: the part containing <paramref name="x"/>,<paramref name="y"/>,
    /// or the nearest one when the point is outside them all (e.g. a window that arrived from
    /// another monitor).
    /// </summary>
    public static int PartAt(IReadOnlyList<ScreenRect> parts, int x, int y)
    {
        int best = 0;
        long bestDistance = long.MaxValue;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            long dx = x < p.Left ? p.Left - x : x >= p.Right ? x - (p.Right - 1) : 0;
            long dy = y < p.Top ? p.Top - y : y >= p.Bottom ? y - (p.Bottom - 1) : 0;
            long d = dx * dx + dy * dy;
            if (d == 0) return i;
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        return best;
    }
}
