using System.Runtime.InteropServices;
using System.Windows.Threading;
using MonitorFusion.App.Views;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// MonitorFusion's own Alt+Tab, limited to the windows of one monitor (or one part of a split
/// monitor). A low-level keyboard hook on its own thread takes Alt+Tab, Shift+Alt+Tab, the
/// arrow keys, Enter and Esc while the switcher is open; releasing Alt switches. Windows' own
/// switcher stays on Ctrl+Alt+Tab and Win+Tab, and takes over whenever this one is off.
/// </summary>
internal sealed class AltTabService : IDisposable
{
    private readonly MonitorDetectionService _monitorService;
    private volatile bool _enabled;
    private WindowToolsSettings _settings = new();

    private Thread? _hookThread;
    private uint _hookThreadId;
    private LowLevelKeyboardProc? _proc;

    // Set by the hook thread the moment it takes Alt+Tab, so the following keys are swallowed
    // even before the UI thread has drawn the switcher.
    private volatile bool _open;

    private SwitcherWindow? _window;
    private List<SwitcherItem> _items = new();
    private int _selected;
    private readonly DispatcherTimer _altWatch;
    private readonly Dispatcher _ui = System.Windows.Application.Current.Dispatcher;

    public AltTabService(MonitorDetectionService monitorService)
    {
        _monitorService = monitorService;
        // If the Alt release is ever missed (a hook timeout), switch as soon as Alt is up.
        _altWatch = new DispatcherTimer(DispatcherPriority.Input, _ui) { Interval = TimeSpan.FromMilliseconds(100) };
        _altWatch.Tick += (_, _) => { if (!KeyDown(VK_MENU)) Commit(); };
    }

    public void Configure(WindowToolsSettings settings)
    {
        _settings = settings;
        _enabled = settings.AltTab != AltTabMode.Off;
        if (_enabled) StartHook();
        else StopHook();
    }

    public void Dispose() => StopHook();

    // ── Hook ────────────────────────────────────────────────────────────────

    private void StartHook()
    {
        if (_hookThread != null) return;
        var ready = new ManualResetEventSlim();
        _hookThread = new Thread(() =>
        {
            _hookThreadId = GetCurrentThreadId();
            _proc = HookProc;
            IntPtr hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "MonitorFusion Alt+Tab hook", Priority = ThreadPriority.AboveNormal };
        _hookThread.Start();
        ready.Wait(2000);
    }

    private void StopHook()
    {
        if (_hookThread == null) return;
        PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _hookThread.Join(2000);
        _hookThread = null;
        if (_open) _ui.BeginInvoke(Cancel);
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || !_enabled) return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        if ((k.flags & LLKHF_INJECTED) != 0) return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        int msg = wParam.ToInt32();
        bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN, up = msg is WM_KEYUP or WM_SYSKEYUP;
        bool alt = (k.flags & LLKHF_ALTDOWN) != 0 || KeyDown(VK_MENU);

        if (k.vkCode == VK_TAB)
        {
            if (down && alt && !KeyDown(VK_CONTROL) && !KeyDown(VK_LWIN) && !KeyDown(VK_RWIN))
            {
                bool back = KeyDown(VK_SHIFT);
                if (!_open)
                {
                    _open = true;
                    _ui.BeginInvoke(() => Open(back));
                }
                else _ui.BeginInvoke(() => Move(back ? -1 : 1));
                return (IntPtr)1;
            }
            if (up && _open) return (IntPtr)1;
        }

        if (_open)
        {
            switch (k.vkCode)
            {
                case VK_ESCAPE:
                    if (down) { _open = false; _ui.BeginInvoke(Cancel); }
                    return (IntPtr)1;
                case VK_RETURN:
                    if (down) { _open = false; _ui.BeginInvoke(Commit); }
                    return (IntPtr)1;
                case VK_LEFT: case VK_UP:
                    if (down) _ui.BeginInvoke(() => Move(-1));
                    return (IntPtr)1;
                case VK_RIGHT: case VK_DOWN:
                    if (down) _ui.BeginInvoke(() => Move(1));
                    return (IntPtr)1;
                case VK_LMENU: case VK_RMENU: case VK_MENU:
                    if (up) { _open = false; _ui.BeginInvoke(Commit); }
                    break;   // the Alt key itself always goes through
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    // ── Switcher (UI thread) ────────────────────────────────────────────────

    private void Open(bool backwards)
    {
        try
        {
            // Without this, releasing Alt would open the menu bar of the window in front.
            TapUnassignedKey();

            var monitors = _monitorService.GetAllMonitors();
            GetCursorPos(out var p);
            (int x, int y) = (p.X, p.Y);
            IntPtr foreground = GetForegroundWindow();
            if (_settings.AltTab == AltTabMode.ActiveMonitor && WindowPlacementHelper.TryGetVisibleRect(foreground, out var fr))
                (x, y) = (fr.Left + fr.Width / 2, fr.Top + fr.Height / 2);

            var split = _settings.AltTabPartsAsMonitors ? App.SettingsService.Load().Split : null;
            var area = SwitcherWindows.AreaAt(x, y, monitors, split)
                       ?? monitors.First(m => m.IsPrimary).Bounds;
            var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(area.Left + area.Width / 2, area.Top + area.Height / 2))
                          ?? monitors.First(m => m.IsPrimary);

            var all = SwitcherWindows.List(IntPtr.Zero);
            _items = _settings.AltTab == AltTabMode.AllWindows ? all : SwitcherWindows.In(all, area);

            // Like Windows: start on the window used before the current one.
            _selected = _items.Count == 0 ? 0
                : backwards ? _items.Count - 1
                : _items[0].Handle == foreground && _items.Count > 1 ? 1 : 0;

            _window = new SwitcherWindow(_items, _selected, area, monitor);
            _window.TileClicked += i => { _selected = i; _open = false; Commit(); };
            _window.ShowCentred();
            _altWatch.Start();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AltTab] open failed: {ex.Message}");
            _open = false;
            Close();
        }
    }

    private void Move(int step)
    {
        if (_window == null || _items.Count == 0) return;
        _selected = ((_selected + step) % _items.Count + _items.Count) % _items.Count;
        _window.Select(_selected);
    }

    private void Commit()
    {
        _open = false;
        var target = _window != null && _items.Count > 0 ? _items[Math.Clamp(_window.Selected, 0, _items.Count - 1)].Handle : IntPtr.Zero;
        Close();
        if (target == IntPtr.Zero || !IsWindow(target)) return;

        if (IsIconic(target)) ShowWindow(target, SW_RESTORE);
        if (!SetForegroundWindow(target) || GetForegroundWindow() != target)
            SwitchToThisWindow(target, true);   // what Windows' own switcher uses
    }

    private void Cancel()
    {
        _open = false;
        Close();
    }

    private void Close()
    {
        _altWatch.Stop();
        _window?.Close();
        _window = null;
    }

    private static void TapUnassignedKey()
    {
        var inputs = new INPUT[2];
        inputs[0] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_UNASSIGNED } };
        inputs[1] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_UNASSIGNED, dwFlags = KEYEVENTF_KEYUP } };
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    private static bool KeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    // ── Win32 ───────────────────────────────────────────────────────────────

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr hwnd, bool altTab);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public int vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public int type; public KEYBDINPUT ki; private readonly long _pad; }   // 40 bytes, as on x64
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const uint WM_QUIT = 0x12;
    private const int LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20;
    private const int VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_ESCAPE = 0x1B;
    private const int VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const int VK_LMENU = 0xA4, VK_RMENU = 0xA5;
    private const ushort VK_UNASSIGNED = 0xE8;
    private const int INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x2;
    private const int SW_RESTORE = 9;
}
