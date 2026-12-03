using System.Runtime.InteropServices;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Smooths the cursor's way between monitors (see <see cref="CursorRouter"/>) and can lock it
/// inside one window.
///
/// The crossing uses a low-level mouse hook, which sees where the cursor is about to go before
/// Windows clamps it to the desktop. It runs on its own thread with its own message loop, so
/// a busy UI thread can never make the mouse stutter.
/// </summary>
public sealed class CursorService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;

    private Thread? _hookThread;
    private uint _hookThreadId;
    private LowLevelMouseProc? _proc;   // kept alive while hooked

    // Read by the hook thread; replaced as a whole, never modified.
    private volatile ScreenRect[] _monitors = Array.Empty<ScreenRect>();
    private volatile CursorOptions _options = new(EdgeCrossingMode.Off, false, false);

    private sealed record CursorOptions(EdgeCrossingMode Mode, bool WrapHorizontal, bool WrapVertical)
    {
        public bool Active => Mode != EdgeCrossingMode.Off || WrapHorizontal || WrapVertical;
    }

    // Cursor lock
    private IntPtr _lockedWindow;
    private Timer? _lockTimer;

    public CursorService(MonitorDetectionService monitorService) => _monitorService = monitorService;

    /// <summary>Raised (on a worker thread) when the cursor lock turns on or off, e.g. because the window closed.</summary>
    public event Action<bool>? CursorLockChanged;

    // ── Edge crossing ───────────────────────────────────────────────────────

    /// <summary>Applies new settings; the hook is installed only while something is turned on.</summary>
    public void Configure(MouseSettings settings)
    {
        _options = new CursorOptions(settings.EdgeCrossing, settings.WrapHorizontal, settings.WrapVertical);
        ReloadMonitors();
        if (_options.Active) StartHook();
        else StopHook();
    }

    /// <summary>Re-reads monitor positions (call after a display change).</summary>
    public void ReloadMonitors()
        => _monitors = _monitorService.GetAllMonitors().Select(m => m.Bounds).ToArray();

    private void StartHook()
    {
        if (_hookThread != null) return;
        var ready = new ManualResetEventSlim();
        _hookThread = new Thread(() =>
        {
            _hookThreadId = GetCurrentThreadId();
            _proc = HookProc;
            IntPtr hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "MonitorFusion mouse hook", Priority = ThreadPriority.AboveNormal };
        _hookThread.Start();
        ready.Wait(2000);
    }

    private void StopHook()
    {
        if (_hookThread == null) return;
        PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _hookThread.Join(2000);
        _hookThread = null;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEMOVE && _lockedWindow == IntPtr.Zero)
        {
            var options = _options;
            if (options.Active)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (GetCursorPos(out var current))
                {
                    var target = CursorRouter.Route(_monitors, (current.X, current.Y), (info.pt.X, info.pt.Y),
                        options.Mode, options.WrapHorizontal, options.WrapVertical);
                    if (target is { } t)
                    {
                        SetCursorPos(t.X, t.Y);
                        return (IntPtr)1;   // swallow the original move
                    }
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    // ── Cursor lock ─────────────────────────────────────────────────────────

    public bool IsCursorLocked => _lockedWindow != IntPtr.Zero;

    /// <summary>
    /// Locks the cursor inside the active window, or releases it. The lock pauses while another
    /// window is in front (e.g. after Alt+Tab) and ends when the window closes.
    /// </summary>
    public bool ToggleCursorLock()
    {
        if (IsCursorLocked) { ReleaseCursorLock(); return false; }

        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow()) return false;
        _lockedWindow = hwnd;
        ApplyLock();
        _lockTimer = new Timer(_ => ApplyLock(), null, 250, 250);
        CursorLockChanged?.Invoke(true);
        return true;
    }

    public void ReleaseCursorLock()
    {
        if (!IsCursorLocked) return;
        _lockTimer?.Dispose();
        _lockTimer = null;
        _lockedWindow = IntPtr.Zero;
        ClipCursor(IntPtr.Zero);
        CursorLockChanged?.Invoke(false);
    }

    /// <summary>
    /// Windows drops a cursor clip on many occasions (focus changes, Ctrl+Alt+Del, other apps),
    /// so it is applied again a few times a second while the window is in front.
    /// </summary>
    private void ApplyLock()
    {
        IntPtr hwnd = _lockedWindow;
        if (hwnd == IntPtr.Zero) return;
        if (!IsWindow(hwnd)) { ReleaseCursorLock(); return; }
        if (GetForegroundWindow() != hwnd || IsIconic(hwnd)) { ClipCursor(IntPtr.Zero); return; }

        if (!GetClientRect(hwnd, out var client)) return;
        var topLeft = new POINT { X = client.Left, Y = client.Top };
        var bottomRight = new POINT { X = client.Right, Y = client.Bottom };
        ClientToScreen(hwnd, ref topLeft);
        ClientToScreen(hwnd, ref bottomRight);
        if (bottomRight.X - topLeft.X < 16 || bottomRight.Y - topLeft.Y < 16) return;

        var clip = new RECT { Left = topLeft.X, Top = topLeft.Y, Right = bottomRight.X, Bottom = bottomRight.Y };
        if (GetClipCursor(out var currentClip) && currentClip.Equals(clip)) return;
        ClipCursor(ref clip);
    }

    public void Dispose()
    {
        ReleaseCursorLock();
        StopHook();
    }

    // ── Win32 ───────────────────────────────────────────────────────────────

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);
    [DllImport("user32.dll")] private static extern bool ClipCursor(ref RECT r);
    [DllImport("user32.dll")] private static extern bool ClipCursor(IntPtr r);
    [DllImport("user32.dll")] private static extern bool GetClipCursor(out RECT r);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private record struct RECT(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;
    private const uint WM_QUIT = 0x0012;
}
