using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MonitorFusion.App.Services;

/// <summary>Icons and program paths of other applications' windows, cached, for the taskbar.</summary>
internal static class WindowIcons
{
    private static readonly Dictionary<IntPtr, ImageSource?> ByWindow = new();
    private static readonly Dictionary<string, ImageSource?> ByFile = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, string> PathByPid = new();

    /// <summary>The window's own icon (large first, so it stays sharp at 150 %), or its program's icon.</summary>
    public static ImageSource? ForWindow(IntPtr hwnd, string programPath)
    {
        if (ByWindow.TryGetValue(hwnd, out var cached) && cached != null) return cached;
        IntPtr h = Send(hwnd, ICON_BIG);
        if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICON);
        if (h == IntPtr.Zero) h = Send(hwnd, ICON_SMALL2);
        if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICONSM);
        var icon = h != IntPtr.Zero ? FromHandle(h, destroy: false) : null;
        icon ??= ForFile(programPath);
        if (ByWindow.Count > 400) ByWindow.Clear();
        ByWindow[hwnd] = icon;
        return icon;
    }

    /// <summary>The icon of a program or shortcut file.</summary>
    public static ImageSource? ForFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (ByFile.TryGetValue(path, out var cached)) return cached;
        ImageSource? icon = null;
        var info = new SHFILEINFO();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero && info.hIcon != IntPtr.Zero)
            icon = FromHandle(info.hIcon, destroy: true);
        ByFile[path] = icon;
        return icon;
    }

    public static void Forget(IntPtr hwnd) => ByWindow.Remove(hwnd);

    /// <summary>Full path of the program that owns <paramref name="hwnd"/> ("" when it cannot be read).</summary>
    public static string ProgramPath(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (PathByPid.TryGetValue((int)pid, out var path)) return path;
        path = string.Empty;
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process != IntPtr.Zero)
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            if (QueryFullProcessImageName(process, 0, sb, ref size)) path = sb.ToString();
            CloseHandle(process);
        }
        if (PathByPid.Count > 500) PathByPid.Clear();
        PathByPid[(int)pid] = path;
        return path;
    }

    private static ImageSource? FromHandle(IntPtr h, bool destroy)
    {
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch { return null; }
        finally { if (destroy) DestroyIcon(h); }
    }

    private static IntPtr Send(IntPtr hwnd, int which)
        => SendMessageTimeout(hwnd, WM_GETICON, new IntPtr(which), IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out var r) == IntPtr.Zero ? IntPtr.Zero : r;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    private const uint WM_GETICON = 0x007F, SMTO_ABORTIFHUNG = 0x2, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0;
    private const int ICON_SMALL2 = 2, ICON_BIG = 1, GCLP_HICON = -14, GCLP_HICONSM = -34;
}
