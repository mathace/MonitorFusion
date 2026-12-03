using System.Diagnostics;
using Microsoft.Win32;

namespace MonitorFusion.App.Services;

/// <summary>
/// Small Windows settings that DisplayFusion also offers. The right-click menu one is per user;
/// the lock screen one is a machine policy, so changing it asks for administrator approval
/// (Windows shows its own prompt) and needs Windows 11 Pro or higher.
/// </summary>
internal static class WindowsTweaks
{
    // An empty InprocServer32 for this CLSID makes Explorer fall back to the full (Windows 10) menu.
    private const string ClassicMenuKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    private const string LockScreenKey = @"SOFTWARE\Policies\Microsoft\Windows\Personalization";

    public static bool ClassicContextMenu
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(ClassicMenuKey + @"\InprocServer32");
            return key != null && string.IsNullOrEmpty(key.GetValue(null) as string);
        }
        set
        {
            if (value)
            {
                using var key = Registry.CurrentUser.CreateSubKey(ClassicMenuKey + @"\InprocServer32");
                key.SetValue(null, string.Empty);
            }
            else Registry.CurrentUser.DeleteSubKeyTree(ClassicMenuKey, throwOnMissingSubKey: false);
        }
    }

    /// <summary>Restarts Explorer (the taskbar and desktop) so a right-click menu change shows up. Open Explorer windows close.</summary>
    public static void RestartExplorer()
    {
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            try { p.Kill(); p.WaitForExit(5000); } catch { }
            p.Dispose();
        }
        // Windows usually restarts the shell by itself; start it if it did not.
        Thread.Sleep(1500);
        if (Process.GetProcessesByName("explorer").Length == 0)
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
    }

    public static bool LockScreenDisabled
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(LockScreenKey);
            return key?.GetValue("NoLockScreen") is int v && v == 1;
        }
    }

    /// <summary>Sets the machine policy with an elevated reg.exe. Returns false if the approval prompt was declined.</summary>
    public static bool SetLockScreenDisabled(bool disabled)
    {
        string args = disabled
            ? $@"add ""HKLM\{LockScreenKey}"" /v NoLockScreen /t REG_DWORD /d 1 /f"
            : $@"delete ""HKLM\{LockScreenKey}"" /v NoLockScreen /f";
        try
        {
            using var p = Process.Start(new ProcessStartInfo("reg.exe", args)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            p?.WaitForExit(15000);
            return LockScreenDisabled == disabled;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;   // the user said no to the administrator prompt
        }
    }
}
