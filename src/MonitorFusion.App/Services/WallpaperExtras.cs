using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using MonitorFusion.Core;
using MonitorFusion.Core.Models;

namespace MonitorFusion.App.Services;

/// <summary>
/// Wallpaper sources besides picture files: solid colours and gradients (drawn at the
/// monitor's resolution), Bing's picture of the day and pictures from a web address
/// (downloaded into the cache), plus system information written onto the picture.
/// Drawing happens on the UI thread with WPF; downloads are asynchronous and the wallpaper is
/// applied again once something new arrives.
/// </summary>
internal static class WallpaperExtras
{
    private static readonly string Cache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonitorFusion", "WallpaperCache");
    private static readonly HttpClient Http = CreateClient();
    private static DispatcherTimer? _timer;
    private static string? _lastInfo;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MonitorFusion-Wallpaper");
        return c;
    }

    /// <summary>Hooks into the wallpaper service and keeps web pictures and system information fresh.</summary>
    public static void Install()
    {
        Directory.CreateDirectory(Cache);
        App.WallpaperService.ResolveSource = Resolve;
        App.WallpaperService.Decorate = Decorate;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        _timer.Tick += async (_, _) => await RefreshAsync(force: false);
        _timer.Start();
        _ = RefreshAsync(force: false);
    }

    /// <summary>
    /// Downloads what is due (Bing once a day, web pictures after their refresh time) and applies
    /// the active profile again when something changed or system information is shown.
    /// </summary>
    public static async Task RefreshAsync(bool force)
    {
        var settings = App.SettingsService.Load();
        var profile = settings.WallpaperProfiles.FirstOrDefault(p => p.Name == settings.ActiveWallpaperProfile);
        if (profile == null) return;

        bool changed = false, showsInfo = false;
        foreach (var config in profile.Monitors.Values)
        {
            try
            {
                if (config.SourceKind == WallpaperSourceKind.BingDaily) changed |= await DownloadBingAsync(force);
                else if (config.SourceKind == WallpaperSourceKind.WebAddress && !string.IsNullOrWhiteSpace(config.Url))
                    changed |= await DownloadUrlAsync(config.Url, config.RefreshMinutes, force);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[WallpaperExtras] download failed: {ex.Message}"); }
            showsInfo |= config.ShowSystemInfo;
        }
        // System information is redrawn when it changed (address, uptime by the hour).
        string info = showsInfo ? SystemInfoText() : string.Empty;
        bool infoChanged = info != _lastInfo;
        _lastInfo = info;
        if (changed || (showsInfo && infoChanged) || force) App.WallpaperService.ApplyProfile(profile);
    }

    // ── Sources ─────────────────────────────────────────────────────────────

    public static string? Resolve(WallpaperMonitorConfig c, MonitorInfo m) => c.SourceKind switch
    {
        WallpaperSourceKind.Picture => File.Exists(c.Source) ? c.Source : null,
        WallpaperSourceKind.SolidColor => RenderColour(m, c.Color1, null, c.Gradient),
        WallpaperSourceKind.Gradient => RenderColour(m, c.Color1, c.Color2, c.Gradient),
        WallpaperSourceKind.BingDaily => Newest("bing-*.jpg"),
        WallpaperSourceKind.WebAddress => string.IsNullOrWhiteSpace(c.Url) ? null : Existing(UrlFile(c.Url)),
        _ => null,
    };

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    private static string? Newest(string pattern)
        => Directory.Exists(Cache) ? new DirectoryInfo(Cache).GetFiles(pattern).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName : null;

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    /// <summary>A solid colour or a gradient at the monitor's exact resolution (cached).</summary>
    private static string RenderColour(MonitorInfo m, string colour1, string? colour2, GradientDirection direction)
    {
        int w = m.Bounds.Width, h = m.Bounds.Height;
        string file = Path.Combine(Cache, $"fill_{Hash($"{w}x{h}|{colour1}|{colour2}|{direction}")}.png");
        if (File.Exists(file)) return file;

        Brush brush = colour2 == null
            ? new SolidColorBrush(Parse(colour1))
            : new LinearGradientBrush(Parse(colour1), Parse(colour2), direction switch
            {
                GradientDirection.Horizontal => 0,
                GradientDirection.Diagonal => 35,
                _ => 90,
            });
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
        Save(visual, w, h, file, png: true);
        return file;
    }

    public static Color Parse(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Colors.Black; }
    }

    // ── Downloads ───────────────────────────────────────────────────────────

    /// <summary>Bing's picture of the day in UHD, once a day. Returns true when a new picture arrived.</summary>
    private static async Task<bool> DownloadBingAsync(bool force)
    {
        string today = DateTime.Now.ToString("yyyyMMdd");
        string file = Path.Combine(Cache, $"bing-{today}.jpg");
        if (File.Exists(file) && !force) return false;

        string market = CultureInfo.CurrentCulture.Name is { Length: > 0 } name ? name : "en-US";
        string json = await Http.GetStringAsync($"https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1&mkt={Uri.EscapeDataString(market)}");
        using var doc = JsonDocument.Parse(json);
        string? urlBase = doc.RootElement.GetProperty("images")[0].GetProperty("urlbase").GetString();
        if (string.IsNullOrEmpty(urlBase)) return false;

        var bytes = await Http.GetByteArrayAsync($"https://www.bing.com{urlBase}_UHD.jpg");
        await File.WriteAllBytesAsync(file, bytes);
        foreach (var old in new DirectoryInfo(Cache).GetFiles("bing-*.jpg").Where(f => f.FullName != file)) old.Delete();
        return true;
    }

    private static string UrlFile(string url) => Path.Combine(Cache, $"web_{Hash(url)}.img");

    private static async Task<bool> DownloadUrlAsync(string url, int refreshMinutes, bool force)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http")) return false;
        string file = UrlFile(url);
        if (!force && File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromMinutes(Math.Max(5, refreshMinutes)))
            return false;

        using var response = await Http.GetAsync(uri);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/") != true) return false;   // not a picture
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length > 50_000_000) return false;
        await File.WriteAllBytesAsync(file, bytes);
        return true;
    }

    // ── System information ──────────────────────────────────────────────────

    /// <summary>Draws the picture at the monitor's size (honouring Fill / Fit / Stretch / Center) with the system information on it.</summary>
    public static (string Path, bool ExactSize) Decorate(string path, WallpaperMonitorConfig c, MonitorInfo m)
    {
        if (!c.ShowSystemInfo) return (path, false);
        int w = m.Bounds.Width, h = m.Bounds.Height;
        string text = SystemInfoText();
        string file = Path.Combine(Cache, $"info_{Hash($"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{w}x{h}|{c.Sizing}|{c.SystemInfoCorner}|{text}")}.jpg");
        foreach (var old in new DirectoryInfo(Cache).GetFiles($"info_*.jpg").Where(f => DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromDays(1))) old.Delete();
        if (File.Exists(file)) return (file, true);

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path);
        image.EndInit();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
            dc.DrawImage(image, Place(image.PixelWidth, image.PixelHeight, w, h, c.Sizing));

            // The text scales with the monitor's DPI so it reads the same on every monitor.
            double scale = m.DpiScale > 0 ? m.DpiScale / 100.0 : 1.0;
            var face = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 15 * scale, Brushes.White, scale)
            {
                LineHeight = 22 * scale,
            };
            // Measure first, then align the lines inside a box of exactly that width.
            double tw = formatted.WidthIncludingTrailingWhitespace;
            formatted.MaxTextWidth = tw + 1;
            formatted.TextAlignment = c.SystemInfoCorner is ScreenCorner.TopRight or ScreenCorner.BottomRight ? TextAlignment.Right : TextAlignment.Left;
            double pad = 18 * scale, margin = 36 * scale, th = formatted.Height;
            double boxW = tw + 2 * pad, boxH = th + 2 * pad;
            double x = c.SystemInfoCorner is ScreenCorner.TopRight or ScreenCorner.BottomRight ? w - margin - boxW : margin;
            double y = c.SystemInfoCorner is ScreenCorner.BottomLeft or ScreenCorner.BottomRight ? h - margin - boxH - 48 * scale : margin;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), null, new Rect(x, y, boxW, boxH), 8 * scale, 8 * scale);
            dc.DrawText(formatted, new Point(x + pad, y + pad));
        }
        Save(visual, w, h, file, png: false);
        return (file, true);
    }

    /// <summary>Where an image of size iw × ih goes on a w × h screen for each sizing.</summary>
    private static Rect Place(double iw, double ih, double w, double h, WallpaperSizing sizing)
    {
        switch (sizing)
        {
            case WallpaperSizing.Stretch:
            case WallpaperSizing.Span:
                return new Rect(0, 0, w, h);
            case WallpaperSizing.Center:
            case WallpaperSizing.Tile:
                return new Rect((w - iw) / 2, (h - ih) / 2, iw, ih);
            case WallpaperSizing.Fit:
            {
                double f = Math.Min(w / iw, h / ih);
                return new Rect((w - iw * f) / 2, (h - ih * f) / 2, iw * f, ih * f);
            }
            default:
            {
                double f = Math.Max(w / iw, h / ih);
                return new Rect((w - iw * f) / 2, (h - ih * f) / 2, iw * f, ih * f);
            }
        }
    }

    public static string SystemInfoText()
    {
        var lines = new List<string> { Environment.MachineName };
        lines.Add(WindowsVersion());
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) is string cpu)
            lines.Add(cpu.Trim());
        var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref memory)) lines.Add(Loc.F("{0} GB memory", Math.Round(memory.ullTotalPhys / 1073741824.0)));
        var ip = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && RemoteControlService.IsPrivate(a.Address))
            .Select(a => a.Address.ToString()).FirstOrDefault();
        if (ip != null) lines.Add(ip);
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        lines.Add(up.Days > 0 ? Loc.F("Up {0} d {1} h", up.Days, up.Hours) : Loc.F("Up {0} h", up.Hours));
        return string.Join("\n", lines);
    }

    private static string WindowsVersion()
    {
        const string key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string product = Registry.GetValue(key, "ProductName", "Windows") as string ?? "Windows";
        string display = Registry.GetValue(key, "DisplayVersion", "") as string ?? "";
        int build = int.TryParse(Registry.GetValue(key, "CurrentBuildNumber", "0") as string, out int b) ? b : 0;
        if (build >= 22000) product = product.Replace("Windows 10", "Windows 11");   // the registry still says 10 on 11
        return $"{product} {display}".Trim();
    }

    private static void Save(DrawingVisual visual, int w, int h, string file, bool png)
    {
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        BitmapEncoder encoder = png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 94 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string temp = file + ".tmp";
        using (var stream = File.Create(temp)) encoder.Save(stream);
        File.Move(temp, file, overwrite: true);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
}
