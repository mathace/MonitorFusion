using System.Runtime.InteropServices;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Turns monitors off and on in Windows (detaches them from the desktop, as "Disconnect this
/// display" in Settings does, without unplugging anything) and makes a monitor the main one.
/// Every change can be tried first with <c>test: true</c>, which only asks Windows whether it
/// would accept it.
/// </summary>
public static class DisplayTopology
{
    /// <summary>Detaches <paramref name="monitor"/> from the desktop and returns what is needed to bring it back.</summary>
    public static (bool Ok, string Message, TurnedOffMonitor? Saved) TurnOff(MonitorInfo monitor, IReadOnlyCollection<MonitorInfo> all, bool test = false)
    {
        if (monitor.IsPrimary)
            return (false, Loc.T("The main monitor cannot be turned off. Make another monitor the main one first."), null);
        if (all.Count < 2)
            return (false, Loc.T("The last monitor cannot be turned off."), null);
        if (!GetCurrent(monitor.DeviceId, out var mode))
            return (false, Loc.T("Windows did not report this monitor's settings."), null);

        var saved = new TurnedOffMonitor
        {
            DeviceName = monitor.DeviceId,
            Name = monitor.FriendlyName,
            StableId = monitor.StableId,
            Width = mode.dmPelsWidth,
            Height = mode.dmPelsHeight,
            Frequency = mode.dmDisplayFrequency,
            X = mode.dmPositionX,
            Y = mode.dmPositionY,
        };

        // A size of 0 × 0 at its position detaches the display.
        mode.dmPelsWidth = 0;
        mode.dmPelsHeight = 0;
        mode.dmFields = MonitorDetectionService.DM_POSITION | MonitorDetectionService.DM_PELSWIDTH | MonitorDetectionService.DM_PELSHEIGHT;
        var (ok, message) = Apply(monitor.DeviceId, ref mode, test);
        return (ok, ok && !test ? Loc.F("{0} turned off", monitor.FriendlyName) : message, ok ? saved : null);
    }

    /// <summary>Attaches a turned-off monitor again, with the mode and position it had.</summary>
    public static (bool Ok, string Message) TurnOn(TurnedOffMonitor saved, bool test = false)
    {
        var mode = new MonitorDetectionService.DEVMODE { dmSize = (short)Marshal.SizeOf<MonitorDetectionService.DEVMODE>() };
        if (!EnumDisplaySettings(saved.DeviceName, ENUM_REGISTRY_SETTINGS, ref mode))
            EnumDisplaySettings(saved.DeviceName, ENUM_CURRENT_SETTINGS, ref mode);
        mode.dmSize = (short)Marshal.SizeOf<MonitorDetectionService.DEVMODE>();
        mode.dmPelsWidth = saved.Width;
        mode.dmPelsHeight = saved.Height;
        mode.dmPositionX = saved.X;
        mode.dmPositionY = saved.Y;
        mode.dmFields = MonitorDetectionService.DM_POSITION | MonitorDetectionService.DM_PELSWIDTH | MonitorDetectionService.DM_PELSHEIGHT;
        if (saved.Frequency > 0)
        {
            mode.dmDisplayFrequency = saved.Frequency;
            mode.dmFields |= MonitorDetectionService.DM_DISPLAYFREQUENCY;
        }
        var (ok, message) = Apply(saved.DeviceName, ref mode, test);
        return (ok, ok && !test ? Loc.F("{0} turned on", saved.Name) : message);
    }

    /// <summary>
    /// Makes <paramref name="monitor"/> the main monitor (taskbar clock, new windows, games). The
    /// desktop origin moves to its top-left corner, so every monitor's position shifts with it.
    /// </summary>
    public static (bool Ok, string Message) MakePrimary(MonitorInfo monitor, IReadOnlyCollection<MonitorInfo> all, bool test = false)
    {
        if (monitor.IsPrimary) return (true, Loc.F("{0} is already the main monitor", monitor.FriendlyName));

        // The whole arrangement goes to Windows at once (SetDisplayConfig), so it can be validated
        // first and is applied in one step. The main monitor is the one at 0,0.
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0)
            return (false, Loc.T("Windows did not report the display arrangement."));
        var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
            return (false, Loc.T("Windows did not report the display arrangement."));

        int dx = monitor.Bounds.Left, dy = monitor.Bounds.Top;
        bool found = false;
        for (int i = 0; i < modeCount; i++)
        {
            if (modes[i].infoType != DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE) continue;
            if (modes[i].positionX == dx && modes[i].positionY == dy) found = true;
            modes[i].positionX -= dx;
            modes[i].positionY -= dy;
        }
        if (!found) return (false, Loc.T("This monitor was not found in the display arrangement."));

        uint flags = SDC_USE_SUPPLIED_DISPLAY_CONFIG | (test ? SDC_VALIDATE : SDC_APPLY | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES);
        int result = SetDisplayConfig(pathCount, paths, modeCount, modes, flags);
        if (result != 0) return (false, Loc.F("Windows refused the change (error {0}).", result));
        return (true, test ? Loc.T("Windows would accept this") : Loc.F("{0} is now the main monitor", monitor.FriendlyName));
    }

    private static (bool, string) Apply(string device, ref MonitorDetectionService.DEVMODE mode, bool test)
    {
        uint flags = test ? MonitorDetectionService.CDS_TEST
            : MonitorDetectionService.CDS_UPDATEREGISTRY | MonitorDetectionService.CDS_NORESET;
        int result = MonitorDetectionService.ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, flags, IntPtr.Zero);
        if (result != 0) return (false, Describe(result));
        if (test) return (true, Loc.T("Windows would accept this"));
        int commit = MonitorDetectionService.ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        return commit == 0 ? (true, string.Empty) : (false, Describe(commit));
    }

    private static string Describe(int result) => result switch
    {
        1 => Loc.T("Windows needs a restart to apply this."),
        -1 => Loc.T("The graphics driver refused the change."),
        -2 => Loc.T("This display mode is not supported."),
        -4 => Loc.T("Windows could not save the change."),
        -5 => Loc.T("Windows rejected the request."),
        -6 => Loc.T("Windows rejected the change as invalid."),
        _ => Loc.F("Windows refused the change (code {0}).", result),
    };

    private static bool GetCurrent(string device, out MonitorDetectionService.DEVMODE mode)
    {
        mode = new MonitorDetectionService.DEVMODE { dmSize = (short)Marshal.SizeOf<MonitorDetectionService.DEVMODE>() };
        return EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref mode);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]   // must match DEVMODE's CharSet.Auto
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref MonitorDetectionService.DEVMODE devMode);

    private const int ENUM_CURRENT_SETTINGS = -1, ENUM_REGISTRY_SETTINGS = -2;

    // ── SetDisplayConfig ────────────────────────────────────────────────────

    /// <summary>Opaque to this code: only passed back to Windows unchanged.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 72)]
    private struct DISPLAYCONFIG_PATH_INFO { private readonly long _start; }

    /// <summary>Mode entry; for source modes (desktop images) the position sits at offset 28.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct DISPLAYCONFIG_MODE_INFO
    {
        [FieldOffset(0)] public uint infoType;
        [FieldOffset(4)] public uint id;
        [FieldOffset(8)] public long adapterId;
        [FieldOffset(16)] public uint width;
        [FieldOffset(20)] public uint height;
        [FieldOffset(24)] public uint pixelFormat;
        [FieldOffset(28)] public int positionX;
        [FieldOffset(32)] public int positionY;
    }

    private const uint QDC_ONLY_ACTIVE_PATHS = 2;
    private const uint DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE = 1;
    private const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20, SDC_VALIDATE = 0x40, SDC_APPLY = 0x80,
                       SDC_SAVE_TO_DATABASE = 0x200, SDC_ALLOW_CHANGES = 0x400;

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);
    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DISPLAYCONFIG_PATH_INFO[] paths,
        ref uint modeCount, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr topologyId);
    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint pathCount, [In] DISPLAYCONFIG_PATH_INFO[] paths,
        uint modeCount, [In] DISPLAYCONFIG_MODE_INFO[] modes, uint flags);
}
