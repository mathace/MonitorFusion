using System.Runtime.InteropServices;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// One-shot tools for another application's window: keep it on top, make it see-through,
/// roll it up to its title bar. Changes this class makes can be undone with
/// <see cref="RestoreAll"/> (called when MonitorFusion exits), so no window is left
/// half-transparent or rolled up.
/// </summary>
public static class WindowTools
{
    private static readonly object Gate = new();
    private static readonly Dictionary<IntPtr, bool> AddedLayeredStyle = new();   // window → we added WS_EX_LAYERED
    private static readonly Dictionary<IntPtr, int> RolledUpHeight = new();       // window → visible height before rolling up

    /// <summary>The window a hotkey should act on: the foreground window, unless it is the desktop or taskbar.</summary>
    public static IntPtr ActiveWindow()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow()) return IntPtr.Zero;
        string cls = ClassName(hwnd);
        return cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? IntPtr.Zero : hwnd;
    }

    // ── Always on top ───────────────────────────────────────────────────────

    public static bool IsTopmost(IntPtr hwnd) => (GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) != 0;

    /// <summary>Toggles "always on top"; returns the new state.</summary>
    public static bool ToggleTopmost(IntPtr hwnd)
    {
        bool make = !IsTopmost(hwnd);
        SetWindowPos(hwnd, make ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        return IsTopmost(hwnd);
    }

    // ── Transparency ────────────────────────────────────────────────────────

    /// <summary>Steps the opacity 100 → 85 → 70 → 55 → 100 %; returns the new opacity in percent, or -1 if the window cannot be made see-through.</summary>
    public static int CycleOpacity(IntPtr hwnd)
    {
        int now = GetOpacity(hwnd);
        int next = now > 85 ? 85 : now > 70 ? 70 : now > 55 ? 55 : 100;
        return SetOpacity(hwnd, next) ? next : -1;
    }

    /// <summary>Current opacity in percent (100 when the window is not see-through).</summary>
    public static int GetOpacity(IntPtr hwnd)
    {
        if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_LAYERED) == 0) return 100;
        if (!GetLayeredWindowAttributes(hwnd, out _, out byte alpha, out uint flags) || (flags & LWA_ALPHA) == 0) return 100;
        return (int)Math.Round(alpha * 100 / 255.0);
    }

    public static bool SetOpacity(IntPtr hwnd, int percent)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        bool layered = (ex & WS_EX_LAYERED) != 0;
        lock (Gate)
        {
            bool ours = AddedLayeredStyle.ContainsKey(hwnd);

            // A window that draws itself with per-pixel alpha (UpdateLayeredWindow) is left alone:
            // giving it a constant alpha would break its own drawing.
            if (layered && !ours && !GetLayeredWindowAttributes(hwnd, out _, out _, out _)) return false;

            if (percent >= 100)
            {
                if (ours && AddedLayeredStyle[hwnd])
                    SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex & ~WS_EX_LAYERED));
                else if (layered)
                    SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
                AddedLayeredStyle.Remove(hwnd);
                return true;
            }

            if (!layered) SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED));
            if (!ours) AddedLayeredStyle[hwnd] = !layered;
            byte alpha = (byte)Math.Clamp((int)Math.Round(percent * 255 / 100.0), 26, 255);
            return SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
        }
    }

    // ── Roll up ─────────────────────────────────────────────────────────────

    public static bool IsRolledUp(IntPtr hwnd) { lock (Gate) return RolledUpHeight.ContainsKey(hwnd); }

    /// <summary>Shrinks the window to its title bar, or unrolls it; returns true when it is now rolled up.</summary>
    public static bool ToggleRollUp(IntPtr hwnd)
    {
        if (!WindowPlacementHelper.TryGetVisibleRect(hwnd, out var r)) return false;
        lock (Gate)
        {
            if (RolledUpHeight.Remove(hwnd, out int height))
            {
                WindowPlacementHelper.MoveToVisibleRect(hwnd, r.Left, r.Top, r.Width, height);
                return false;
            }
            if (IsZoomed(hwnd) || IsIconic(hwnd)) return false;

            uint dpi = GetDpiForWindow(hwnd);
            if (dpi == 0) dpi = 96;
            int titleBar = GetSystemMetricsForDpi(SM_CYCAPTION, dpi) + GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpi)
                           + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi);
            if (r.Height <= titleBar + 4) return false;
            RolledUpHeight[hwnd] = r.Height;
            WindowPlacementHelper.MoveToVisibleRect(hwnd, r.Left, r.Top, r.Width, titleBar);
            return true;
        }
    }

    /// <summary>Unrolls rolled-up windows and makes see-through windows opaque again.</summary>
    public static void RestoreAll()
    {
        List<IntPtr> rolled, seeThrough;
        lock (Gate)
        {
            rolled = RolledUpHeight.Keys.ToList();
            seeThrough = AddedLayeredStyle.Keys.ToList();
        }
        foreach (var hwnd in rolled)
            if (IsWindow(hwnd)) ToggleRollUp(hwnd);
        foreach (var hwnd in seeThrough)
            if (IsWindow(hwnd)) SetOpacity(hwnd, 100);
        lock (Gate)
        {
            RolledUpHeight.Clear();
            AddedLayeredStyle.Clear();
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    public static string ClassName(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(256);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string Title(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(512);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOPMOST = 0x8, WS_EX_LAYERED = 0x80000;
    private const uint LWA_ALPHA = 0x2;
    private static readonly IntPtr HWND_TOPMOST = new(-1), HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
    private const int SM_CYCAPTION = 4, SM_CYSIZEFRAME = 33, SM_CXPADDEDBORDER = 92;
}
