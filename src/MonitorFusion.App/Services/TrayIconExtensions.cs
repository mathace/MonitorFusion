using H.NotifyIcon;
using H.NotifyIcon.Core;

namespace MonitorFusion.App.Services;

/// <summary>Kind of a notification shown from a tray icon.</summary>
internal enum BalloonIcon { Info, Warning }

internal static class TrayIconExtensions
{
    /// <summary>Shows a Windows notification from the tray icon.</summary>
    public static void ShowBalloonTip(this TaskbarIcon icon, string title, string message, BalloonIcon kind)
        => icon.ShowNotification(title, message, kind == BalloonIcon.Warning ? NotificationIcon.Warning : NotificationIcon.Info);

    /// <summary>
    /// Puts the icon into the notification area now, even though its window is hidden.
    /// Efficiency mode stays off: it would slow down MonitorFusion's mouse and window hooks.
    /// </summary>
    public static void CreateNow(this TaskbarIcon icon) => icon.ForceCreate(enablesEfficiencyMode: false);
}
