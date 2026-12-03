# MonitorFusion

**Free, open-source multi-monitor tool for Windows 10 and 11.**
Zones, split monitors, per-monitor wallpapers and taskbars, display profiles, triggers and hotkeys, in one small tray program.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D4?logo=windows)](https://github.com/mathace/MonitorFusion)
[![Release](https://img.shields.io/github/v/release/mathace/MonitorFusion?logo=github)](https://github.com/mathace/MonitorFusion/releases/latest)

**[⬇ Download](https://github.com/mathace/MonitorFusion/releases/latest)** · [Features](#features) · [Hotkeys](#hotkeys) · [Build from source](#build-from-source) · [Report a bug](https://github.com/mathace/MonitorFusion/issues) · [Code signing policy](CODE_SIGNING.md)

> Made for super-ultrawide and mixed-DPI setups: developed on a 57" Samsung Odyssey Neo G9 (7680 × 2160 at 150%) next to a monitor at 100%.
> Based on [MonitorFusion by Eyasu Lingerih](https://github.com/EyasuLingerih/MonitorFusion).

## Install

1. Download **MonitorFusion-Setup-x.y.z.exe** from the [latest release](https://github.com/mathace/MonitorFusion/releases/latest).
2. Run it. No admin rights and no .NET install needed.
3. MonitorFusion starts in the notification area. Double-click its tray icon to open it.

Windows 10 (1809 or later) or 11, 64-bit. MonitorFusion looks for a new release once a day and installs it when you say so.

## Features

### Monitors

- **Split monitors:** divide a monitor into parts (e.g. 1 : 2 : 1) that act like separate screens. A maximized window fills only its part; hold **Shift** to fill the whole monitor.
- **Monitor margins:** keep space free along any edge, the way the taskbar does.
- **Mouse between monitors:** the pointer never sticks where a shorter monitor ends. Optional wrap-around, and a hotkey that locks the pointer inside the active window.
- **Taskbar on every monitor:** that monitor's windows grouped by program, live previews, pinned programs, Start button, clock and a show-desktop strip. Can hide itself.
- **Alt+Tab per monitor:** lists only the windows of the monitor with the mouse, with live previews.
- **Display profiles:** save and restore resolution, refresh rate, orientation and arrangement, optionally with a sound output, wallpaper and desktop icon arrangement.
- **From the tray:** switch resolution (with a 15-second safety revert), turn a monitor off and on, choose the main monitor, open a live mirror of a monitor, a part or an area.

### Windows

- **Zones:** drag a window over a zone to snap it in; hold **Ctrl** to cover several zones. Templates for 32:9 included, adjustable gap between windows.
- **Keyboard:** move windows between zones and monitors, center, maximize or stretch them across all monitors.
- **Magnetic snapping** to monitor edges, the taskbar and neighbouring windows.
- **Window layouts:** save all window positions and restore them later.
- **Back after reconnect:** when a monitor sleeps or is unplugged and Windows moves its windows away, they return as soon as it is back.
- **Window tools:** always on top, see-through, hide to the notification area, roll up to the title bar, live mirror. Optional frame around the active window and a size readout while moving; dialogs open on their window's monitor.

### Desktop

- **Wallpaper per monitor:** a picture, a solid colour, a gradient, Bing's picture of the day or a picture from a web address, with adjustments, rotation, system information and the lock screen picture.
- **Screen saver per monitor:** a clock, black, a slideshow or the dimmed desktop.
- **Desktop icons stay in place** after a resolution change; arrangements can also be saved by name.
- **Focus mode:** dim the monitors you are not using, in any colour.
- **Sound output switching** from the tray or with a hotkey.

### Automation

- **Triggers:** rules that run steps when a window opens, becomes active, is maximized or closes, a program starts or exits, the displays change, the PC wakes, is idle or is locked, or on a timer. Steps can move windows to a monitor, part or zone, apply a display profile, switch the sound output, show a notification, run a program and more.
- **Remote control** from a phone's browser on the home network, protected by a PIN. Off by default.

### Everything else

- Follows the Windows light/dark theme and accent colour.
- Works correctly when monitors use different scaling.
- English interface by default, Hungarian (Magyar) in Settings › Language.
- Optional Windows tweaks: the full right-click menu on Windows 11, skipping the lock screen.

## Hotkeys

| Action | Shortcut |
|--------|----------|
| Move window to the neighbouring zone | Ctrl+Alt+Win + arrow keys |
| Move window to the next / previous monitor | Shift+Win+Alt + → / ← |
| Maximize / minimize window | Ctrl+Win + ↑ / ↓ |
| Center window on its monitor | Ctrl+Win+C |
| Stretch window across all monitors | Ctrl+Win+S |
| Save / restore window positions | Ctrl+Win+F5 / F6 |
| Next wallpaper | Ctrl+Win+W |
| Focus mode on/off | Ctrl+Win+Z |
| Lock the mouse inside the active window / release it | Ctrl+Alt+Win+L |
| Next sound output | Ctrl+Alt+Win+A |
| Always on top on/off | Ctrl+Alt+Win+T |
| See-through (85 / 70 / 55 / 100 %) | Ctrl+Alt+Win+O |
| Hide window to the notification area | Ctrl+Alt+Win+H |
| Roll window up / unroll | Ctrl+Alt+Win+R |
| Live mirror of the window | Ctrl+Alt+Win+M |

Every shortcut can be changed or turned off on the Hotkeys page.

## Build from source

You need Windows 10/11 (64-bit) and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
git clone https://github.com/mathace/MonitorFusion.git
cd MonitorFusion
dotnet run --project src/MonitorFusion.App
```

The installer needs [Inno Setup 6](https://jrsoftware.org/isinfo.php): run `scripts\build-installer.bat`. Pushing a tag such as `v1.2.0` builds the installer on GitHub Actions and publishes a release.

<details>
<summary><b>Translations</b></summary>

Translations live in `src/MonitorFusion.Core/Resources/<language>.json`, keyed by the English text. Start MonitorFusion with these environment variables to try a language and get a list of untranslated texts in `%APPDATA%\MonitorFusion\logs`:

```powershell
$env:MONITORFUSION_LANGUAGE = "hu"
$env:MONITORFUSION_LOC_MISSING = "1"
dotnet run --project src/MonitorFusion.App
```

</details>

<details>
<summary><b>Architecture</b></summary>

```
MonitorFusion.Core   Win32 interop, models and services (no UI dependency)
MonitorFusion.App    WPF application (WPF-UI Fluent controls), tray icon, overlays
```

| Service | Purpose |
|---------|---------|
| `MonitorDetectionService` | Monitors, stable IDs (device path + EDID), DPI, available modes |
| `WindowManagementService` | Moving, snapping, centering windows by their visible frame |
| `WindowPlacementHelper` | Places windows by their visible frame (DWM), across DPI changes |
| `ZoneService` / `ZoneNavigator` / `ZoneSpan` / `ZoneGap` | Zone snapping, keyboard navigation, multi-zone spans, spacing |
| `SplitMaximizeService` | Maximized windows fill one part of a split monitor |
| `MarginService` | Monitor margins, registered as desktop toolbars so Windows shrinks the work area |
| `CursorService` / `CursorRouter` | Pointer crossing between monitors (low-level mouse hook), wrap-around, cursor lock |
| `DesktopIconService` / `DesktopIconWatcher` | Desktop icon positions through the shell view; per-display-setup restore |
| `UpdateService` / `WindowsTweaks` | Update check and install from GitHub releases; Windows tweaks |
| `RemoteControlService` | Remote control: small HTTP server for the home network (PIN sign-in, rate-limited), page in `Assets/remote.html` |
| `DisplayTopology` / `MonitorPower` | Turning monitors off and on, choosing the main monitor (SetDisplayConfig) |
| `TriggerService` | Trigger rules: WinEvent hook, process poll, system events; runs the steps |
| `WindowTools` / `TrayHideService` / `WindowWatcher` | Window tools; active-window frame, size readout, dialogs onto their parent |
| `AudioDeviceService` | Sound outputs (Core Audio) and switching the default output |
| `DisplayRestoreService` / `WindowLayoutSnapshotter` | Window restore after a monitor reconnects |
| `MonitorProfileService` / `DisplayModeChoices` | Display profiles and quick resolution switching |
| `WallpaperExtras` / `LockScreenImage` | Generated and downloaded wallpapers, system information overlay, lock screen picture |
| `ScreenSaverService` | Per-monitor screen saver |
| `WallpaperService` / `WicImageProcessor` | Per-monitor wallpapers and image adjustments (Windows Imaging Component) |
| `HotkeyService` | Global hotkeys (`RegisterHotKey`) |
| `SettingsService` | JSON settings in `%APPDATA%\MonitorFusion` |

Logs are written to `%APPDATA%\MonitorFusion\logs`.

</details>

## License

MIT, see [LICENSE](LICENSE).
