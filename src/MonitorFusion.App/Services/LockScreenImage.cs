using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace MonitorFusion.App.Services;

/// <summary>
/// Sets the picture behind the Windows lock screen through the PersonalizationCSP policy
/// values, the way an administrator would. That needs administrator approval (Windows shows its
/// own prompt) and makes the lock-screen picture "managed" in Windows Settings until it is
/// removed here again. The picture is copied to ProgramData, where the lock screen can read it.
/// </summary>
internal static class LockScreenImage
{
    private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP";
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MonitorFusion", "LockScreen");

    /// <summary>The picture MonitorFusion set, or null when Windows chooses the lock screen itself.</summary>
    public static string? Current
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(Key);
            return key?.GetValue("LockScreenImageStatus") is int status && status == 1 ? key.GetValue("LockScreenImagePath") as string : null;
        }
    }

    /// <summary>Copies <paramref name="picture"/> and sets it. Returns false if the administrator prompt was declined.</summary>
    public static bool Set(string picture)
    {
        Directory.CreateDirectory(Folder);
        string target = Path.Combine(Folder, "lockscreen" + Path.GetExtension(picture).ToLowerInvariant());
        foreach (var old in Directory.GetFiles(Folder, "lockscreen.*")) File.Delete(old);
        File.Copy(picture, target, overwrite: true);

        string reg = $@"reg add ""HKLM\{Key}""";
        return RunElevated(
            $@"{reg} /v LockScreenImageStatus /t REG_DWORD /d 1 /f && {reg} /v LockScreenImagePath /t REG_SZ /d ""{target}"" /f && {reg} /v LockScreenImageUrl /t REG_SZ /d ""{target}"" /f")
            && Current != null;
    }

    /// <summary>Gives the lock screen back to Windows.</summary>
    public static bool Remove()
    {
        string reg = $@"reg delete ""HKLM\{Key}""";
        RunElevated($@"{reg} /v LockScreenImageStatus /f & {reg} /v LockScreenImagePath /f & {reg} /v LockScreenImageUrl /f");
        return Current == null;
    }

    private static bool RunElevated(string commands)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + commands)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            p?.WaitForExit(20000);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;   // the administrator prompt was declined
        }
    }
}
