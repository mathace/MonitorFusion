# MonitorFusion

Free and open-source multi-monitor tool for Windows 10 and 11: zones, window snapping, per-monitor wallpapers, display profiles and hotkeys. This fork is tuned for super-ultrawide and mixed-DPI setups (developed on a 57" Samsung Odyssey Neo G9 at 7680 × 2160 and 150% next to a 100% monitor).

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D4?logo=windows)](https://github.com/mathace/MonitorFusion)
[![Release](https://img.shields.io/github/v/release/mathace/MonitorFusion?logo=github)](https://github.com/mathace/MonitorFusion/releases/latest)

**[Download installer](https://github.com/mathace/MonitorFusion/releases/latest) · [Report a bug](https://github.com/mathace/MonitorFusion/issues) · [Code signing policy](CODE_SIGNING.md)**

Based on [MonitorFusion by Eyasu Lingerih](https://github.com/EyasuLingerih/MonitorFusion).

---

## Install

Download **MonitorFusion-Setup-x.y.z.exe** from the [latest release](https://github.com/mathace/MonitorFusion/releases/latest) and run it.

- No prerequisites: .NET is bundled
- Windows 10 (1809+) and 11, 64-bit
- No admin rights required
- Optional: start with Windows, desktop shortcut, desktop right-click entry

---

## Features

| Feature | What it does |
|---------|--------------|
| **Zones** | Split each monitor into zones (templates for 32:9 included). Drag a window over a zone to snap it in; hold **Ctrl** while dragging to cover several zones; adjustable space between windows. |
| **Split monitors** | Divide a monitor into parts (e.g. 1 : 2 : 1) that act like separate screens: a maximized window fills only its part. Maximize again to put it back; hold **Shift** to fill the whole monitor. |
| **Monitor margins** | Keep space free along any monitor edge, like the taskbar does: maximized windows, zones and parts stay clear of it. |
| **Mouse between monitors** | The pointer never sticks where a shorter monitor ends (or monitors of different heights are matched proportionally). Optional wrap-around at the desktop ends, and **Ctrl+Alt+Win+L** locks the pointer inside the active window. |
| **Desktop icons** | Keeps desktop icons in place: the arrangement of each display setup is remembered and put back after a resolution change. Arrangements can also be saved by name. |
| **Triggers** | Rules that run steps on their own: when a window opens, becomes active, is minimized, maximized, restored or closes, a program starts or exits, the displays change, a display profile is applied, the PC wakes, is idle or used again, the desktop is locked or unlocked, or on a timer. Steps include moving windows to a monitor, part, zone or exact position, maximizing, keeping on top, see-through, applying a display profile, switching the sound output, restoring icons or a window layout, notifications and running programs. |
| **Alt+Tab per monitor** | Optional: Alt+Tab lists only the windows of the monitor with the mouse (or the active window), with live previews. Parts of a split monitor can count as monitors. Windows' own switcher stays on Ctrl+Alt+Tab and Win+Tab. |
| **Remote control** | Optional: control MonitorFusion from a phone's browser on the home network, signed in with a PIN: sound output, display profiles, window layouts, desktop icons, triggers, focus mode, monitors off, lock the PC. No app to install. |
| **Updates** | Once a day MonitorFusion asks GitHub for a newer release; it is installed from the tray or Settings (download checked against GitHub's SHA-256). |
| **Windows tweaks** | The full right-click menu on Windows 11, and skipping the lock screen (Windows Pro, asks for administrator approval). |
| **Window tools** | Shortcuts for the active window: always on top, see-through, hide to the notification area, roll up to the title bar, live mirror. Optional frame around the active window and a size readout while moving; dialogs that open on another monitor move onto their window. |
| **Sound output** | Switch the default sound output from the tray or with **Ctrl+Alt+Win+A**. |
| **Zone hotkeys** | **Ctrl+Alt+Win+arrows** move the active window to the neighbouring zone, across monitors. |
| **Window restore after a monitor reconnects** | Remembers where windows are. When a monitor sleeps or is unplugged and Windows moves its windows away, they go back as soon as it returns. |
| **Quick resolution switching** | Tray icon → Display: switch a monitor's mode (e.g. 7680 × 2160 ↔ 5120 × 1440) with a 15-second "keep these settings?" safety revert. |
| **Monitors on/off, main monitor** | Tray icon → Display: turn a monitor off and on again without unplugging it, or make it the main monitor. Also available as trigger steps. |
| **Live screen mirror** | Tray icon → Display → Mirror: a live copy of a whole monitor, one part of a split monitor or a dragged-out area, in a window you can put anywhere. |
| **Display profiles** | Save and restore resolution, refresh rate, orientation and arrangement of every display, optionally together with a sound output, wallpaper profile and desktop icon arrangement. |
| **Magnetic snapping** | Windows stick to monitor edges, the taskbar and neighbouring windows. |
| **Window layouts** | Save all window positions and restore them from the tray or with a hotkey. |
| **Per-monitor wallpapers** | A different picture per monitor: a file, a solid colour, a gradient, Bing's picture of the day or a picture from a web address; adjustments (brightness, blur, …), rotation, system information on the desktop, and the lock screen picture. |
| **Screen saver per monitor** | A clock, black, a picture slideshow or the dimmed desktop, chosen per monitor; not during full-screen programs; can lock the PC when it ends. |
| **Taskbar on other monitors** | Buttons for the windows on that monitor (grouped by program, with live previews and a right-click menu), pinned programs, Start button, clock and a show-desktop strip for that monitor only; can hide itself. |
| **Focus mode** | Dim the monitors you are not using, or always the chosen ones, in any colour. |

Everything follows the Windows light/dark theme and accent colour, and works correctly when monitors use different scaling.

The interface is in English by default and can be switched to Hungarian (Magyar) in Settings › Language. Translations live in `src/MonitorFusion.Core/Resources/<language>.json`, keyed by the English text; start MonitorFusion with `MONITORFUSION_LANGUAGE=hu` and `MONITORFUSION_LOC_MISSING=1` to try a language and get a list of untranslated texts in `%APPDATA%\MonitorFusion\logs`.

### Default hotkeys

| Action | Shortcut |
|--------|----------|
| Move window to the zone on the left / right / above / below | Ctrl+Alt+Win + ← / → / ↑ / ↓ |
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

All shortcuts can be changed or turned off on the Hotkeys page.

---

## Build from source

Requirements: Windows 10/11 (64-bit) and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The repository's `nuget.config` points at nuget.org, so no NuGet setup is needed.

```bash
git clone https://github.com/mathace/MonitorFusion.git
cd MonitorFusion
dotnet run --project src/MonitorFusion.App
```

Installer (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```bat
scripts\build-installer.bat
```

Pushing a tag such as `v1.2.0` builds the installer on GitHub Actions and publishes a release.

---

## Architecture

```
MonitorFusion.Core   — Win32 interop, models and services (no UI dependency)
MonitorFusion.App    — WPF application (WPF-UI Fluent controls), tray icon, overlays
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

---

## License

MIT, see [LICENSE](LICENSE).
