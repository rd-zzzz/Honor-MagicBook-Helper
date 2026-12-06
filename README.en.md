# Honor PC Helper — a lightweight open-source alternative to HONOR PC Manager

[Русский](README.ru.md) | [中文](README.md)

> **This repository is a standalone product line for Honor PC Helper, with the version counter restarted at `v1.0.0`**: it grew out of the community build of [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper) (whose last release was 1.15.0) and continues from there, gradually moving the settings that live in the tray menu into a visual control panel. The interface and interaction ideas are inspired by [G-Helper](https://github.com/seerge/g-helper), a similar tool for ASUS laptops, but do not follow its single-window flat layout. Built binaries are on the [latest release](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest) page.

[![Latest release](https://img.shields.io/github/v/release/rd-zzzz/Honor-MagicBook-Helper?label=download)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/rd-zzzz/Honor-MagicBook-Helper/total)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-blue)](#requirements)

**Honor PC Helper** is a lightweight, open-source alternative to HONOR PC Manager. It controls HONOR MagicBook hardware from the Windows tray: battery charge limit, keyboard backlight, performance mode, display refresh rate, touchpad haptics and edge gestures, the touchscreen switch, the microphone and camera function keys, and driver updates from HONOR's catalogs. It drives the HONOR BIOS WMI interface directly, so HONOR PC Manager does not have to be installed or running.

One portable `.exe` (~49 MB, self-contained): no installer, no service, no telemetry. The only background network request is the app's own update check against GitHub Releases — 2 minutes after start, then every 6 hours. HONOR's driver catalogs are queried only while **Drivers** is open.

![Honor PC Helper tray menu on a HONOR MagicBook: charge limit, keyboard backlight, performance mode and touchpad settings](Assets/Screenshot-en.png)

## Tray menu

| Menu item | Options | Effect |
| --- | --- | --- |
| **Open control panel** | — | Opens the visual control panel: overview, battery, keyboard, touchpad/touchscreen, display, performance mode, HONOR services, drivers & updates |
| **Charge limit** | Disabled (0–100%), Home 40–70%, Office 70–90%, Travel 95–100% | Writes both thresholds into the EC. They survive reboot and stay in effect while the app is not running |
| **Keyboard → Backlight** | Off, Weak, Strong | Sets the backlight level. Changes made from the keyboard are reflected in the menu |
| **Keyboard → Timeout** | Never, 15 s, 30 s, 1 min (default), 5 min | Idle timeout after which the firmware turns the backlight off |
| **Keyboard → Schedule** | On/off, turn-on hour, turn-off hour, level | Turns the backlight on and off at whole hours. Changing the level by hand suspends the schedule until the next boundary |
| **Touchpad → Vibration strength** | Low, Medium, High | Haptic feedback of the force pad. Shown only on models that have one |
| **Touchpad → Edge gestures** | Brightness (left edge), Volume (right edge) | Enables or disables the vertical one-finger edge swipes |
| **Touchscreen** | On/off checkbox | Disables the HID touch screen device, the same switch Device Manager has. The state survives a reboot; the item is shown only on models with a touchscreen |
| **Performance mode** | On/off checkbox | Same switch as **Fn+P**. Requires AC power and at least 20% charge; turned off on sleep and when the charger is unplugged. The tray icon is filled while it is on. On models with HUNTER mode (MagicBook Pro 16 HUNTER) the item is greyed out while HUNTER is on: that mode is switched only in PC Manager |
| **Refresh rate** | On/off checkbox, On battery: 60/120 Hz, On AC power: 60/120 Hz, Skip in full screen | Switches the panel refresh rate when the charger is plugged or unplugged. Off by default, and only acts while a single display is connected: with an external monitor or a wireless display the rate is left as it is. Full-screen games and video keep their rate |
| **Update to …** | — | Appears while a newer release exists. Downloads and installs it; the app restarts |
| **HONOR services** | Disable / re-enable | Stops and disables (or restores) autostart for the MBAMainService, GuardService, OSDServer and HnUpdateService services, **and terminates the HONOR background processes still running under the install directory** (tray, notification centre, decision engines), matched by where their executable lives rather than by name. Keeps the bundled QiAnXin protection, display enhancement and driver-side components; the SDK has its own toggle below. Verified on a MagicBook Pro 14 with HONOR PC Manager 20.0.0.60 |
| **HONOR security SDK** | Disable / re-enable | Separately disables (or restores) the QAXDefender.SDK antivirus SDK bundled with PC Manager. Kept apart from "HONOR services" so that turning off real-time protection is never a side effect |
| **Drivers** | — | Opens the driver and BIOS window, see [Drivers](#drivers) |
| **Start with Windows** | On/off checkbox | Adds or removes an `HKCU\…\Run` entry |

Hovering the tray icon shows the live state: mode, backlight level, charge range, charge/discharge power in watts, CPU and battery temperature, both fan speeds (with the target speed, where the firmware reports one). The mode is read back from the firmware too, so a change made in PC Manager shows up. Sensors are polled at most once every 10 seconds and only while the pointer is on the icon.

## Control panel

**Open control panel**, the first tray item, opens a window with sidebar navigation. The menus stay as the quick single-setting entry.

- Pages: overview, battery, keyboard, touchpad/touchscreen, display, performance mode, HONOR services, drivers & updates.
- The four overview strips are clickable and use the same normalised state as the tray tooltip, so the two cannot disagree.
- Results are shown inline instead of in dialogs: applied, UAC cancelled, hardware refusal and a busy command slot all land in the section's status line; failures point at the log.
- Flat visuals (inspired by G-Helper): 1px card borders, no rounded corners, no shadows. The window does not follow a live theme switch, same as the drivers window.
- Closing destroys the window; it does not add sensor polling of its own, but reuses the tray's.

## Function keys

**F3** turns the touchpad off and on. The firmware does the switching itself and the event carries the resulting state, so the app only reports it: there is neither an LED in the key nor a system indicator.

**F7** mutes and unmutes the default recording device — the same mute Windows sound settings show — and sets the LED in the key to match. The LED follows a mute made anywhere else, such as from the volume mixer, and is restored at startup and after wake.

**F8** turns the camera off and on and shows a card with the new state. The device stays connected and the switch works mid-call: apps receive a black frame. The state survives a reboot. The first press may ask for administrator rights once.

**F12** opens the screen snip overlay, the same as Win+Shift+S. Windows itself cannot assign anything to this key: it sends a firmware event and a scan code with no virtual key behind it.

**Fn+R** cycles the display refresh rate through the rates the current resolution supports. With HONOR PC Manager installed this was its OSD; the app repeats the same choice.

**Fn+P** switches performance mode — the same switch as the tray menu item — and shows a card with the result.

Key presses report through a small semi-transparent card in the lower part of the screen: shell balloons do not replace the previous message but queue up, so with two quick presses the second one arrived seconds late. Backlight level, haptics and edge gestures are reapplied after resume (including modern standby) and after the touchpad reconnects. The charge limit is checked after resume as well, and the chosen range is written back when the EC has dropped it. The refresh rate is checked after resume too: the driver brings back the firmware default.

Interface language follows the Windows display language: English, Russian, Simplified Chinese.

## Requirements

- Windows 10 or 11, x64
- A HONOR laptop that exposes the HONOR BIOS WMI interface (`OemWMIMethod` in `root\WMI`) — the MagicBook family ships with it
- No .NET runtime: the release build is self-contained
- HONOR PC Manager is **not required**. If it is installed, uninstall all of its components — the main app, background service, startup entry and hotkey/OSD modules — and keep the HONOR drivers. Running both at once makes them compete for the same hardware controls; the F7 microphone-mute hotkey has conflicted in practice

Developed and verified on a HONOR MagicBook Pro 14 2026 (`ZQC-P`, BIOS 1.10, Windows 11 26200). The available features depend on the machine and the BIOS: touchpad haptics and edge gestures exist only on force-pad models, some machines expose fewer sensors. Anything the firmware does not answer is hidden from the menu.

## Install and run

1. Download `HonorPCHelper.exe` from the [latest release](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest).
2. Run it — no installation, no dependencies. The icon appears in the system tray.
3. Left-click or right-click the icon to open the menu.

### Administrator rights

Hardware commands go through a Task Scheduler task named **Honor PC Helper Privileged Hardware**, which runs this same exe as the current user with the highest privileges and applies one pending command. The task is created the first time you change a hardware setting — that is the one and only UAC prompt. From then on every change, including sensor reads, goes through the task without elevation.

The left-edge brightness gesture additionally needs a one-time permission on the ACPI-WMI data block `abbc0f5b-8ea1-11d1-a000-c90629100000` (`HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security`). The privileged task grants it to your account on first use; until then brightness falls back to `WmiSetBrightness`, which changes brightness in 3% steps without the Windows OSD.

## Drivers

**Drivers** in the tray menu opens a window with the BIOS version and the driver and software list. The device inventory is built in the background a minute after startup, out of the way of other startup apps, so the list is usually already populated when you open it.

- The machine is matched against HONOR's catalogs by BIOS `DeviceTypeEx`/`CVersion`, board and product identifiers, CPU model and memory size.
- Packages come from HONOR's update platform (`update.platform.hihonorcloud.com`) and, as a fallback, from the official support catalogs (`selfservice-ap/eu/cn.honor.com`). Links that answer 404/410 are dropped.
- Green means the installed version matches the offered one, red means an update, grey means the local version could not be determined. A version counts as an update only when both numbers are comparable.
- Clicking a version downloads the package, verifies it and asks where to save it: the download URL (including every redirect target) must belong to an official HONOR domain, SHA-256 is checked when the server publishes one, and every `.exe` must carry a valid digital signature. Archives are unpacked with path-traversal protection.
- **The installer is never started for you.** You get a verified file and decide whether to run it.
- **Driver export and import.** The buttons in the list header save every third-party driver in the system to a single zip (`pnputil /export-driver`) and put them back from such an archive or from a single `.inf` (`pnputil /add-driver … /subdirs /install`). Both run in a child process elevated once per operation through UAC; after an import the list is rebuilt, and a required restart is reported separately.

The same window shows the Honor PC Helper version and offers the update when a newer release exists.

## Updating the app

The app checks GitHub Releases in the background — 2 minutes after start, then every 6 hours — and whenever the Drivers window is open. While a newer version is available, a red dot sits in the top-right corner of the tray icon and an **Update to …** item appears in the menu; it opens the Drivers window and starts the install.

The update is downloaded, then checked against the release asset size, the `sha256` digest published by GitHub, the PE header and the version resource. The running exe is renamed aside, the new build takes its place and starts as the ordinary user process — no administrator prompt, unless the exe lives in a write-protected folder such as `Program Files`. If anything fails, the previous build is put back. Leftovers are removed at the next start.

## Where it keeps things

| What | Where |
| --- | --- |
| Settings and cached state | `HKCU\Software\HonorPCHelper` |
| Autostart entry | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorPCHelper` |
| Camera state | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings\CameraStatus` |
| Log (1 MB, rotated to `.1`) | `%LocalAppData%\HonorPCHelper\HonorPCHelper.log` |
| Downloads (removed at next start) | `%LocalAppData%\HonorPCHelper\DriverUpdates`, `…\AppUpdates` |
| Privileged task | Task Scheduler → `Honor PC Helper Privileged Hardware` |

Charge thresholds and the backlight timeout are stored by the firmware itself, not by this app.

## Command line

Without arguments the app runs as a tray icon.

| Argument | Purpose |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | Applies the setting with elevation and registers the privileged task |
| `--set-battery-thresholds <start,end>` | Writes any pair of charge thresholds, such as `40,80`, with elevation and registers the privileged task |
| `--set-keyboard-backlight <Off\|Low\|High>` | Same, for the backlight level |
| `--set-keyboard-backlight-timeout <seconds>` | Same, for the idle timeout (0 = never) |
| `--set-power-unlock <true\|false>` | Same, for performance mode |
| `--set-camera-off <true\|false>` | Same, for the camera switch |
| `--set-touchscreen-off <true\|false>` | Same, for the touchscreen switch |
| `--apply-…` | The same settings, applied silently by the privileged task |
| `--install-privileged-tasks` | Creates the privileged task without changing anything |
| `--uninstall-privileged-tasks` | Removes it (run from an elevated prompt) |
| `--export-drivers <archive.zip>` | Exports the driver store into an archive (requires administrator rights) |
| `--import-drivers <archive.zip\|folder\|file.inf>` | Adds the drivers to the store and installs them on the devices |
| `--restart-after <pid>` | Used by the updater: waits for the old process, then starts the tray |

Exit codes: `0` success, `1` failure, `2` the argument value was not understood.

## Troubleshooting

**Do I need HONOR PC Manager?** No. In fact, uninstall all of its components — the main app, background service, startup entry and hotkey/OSD modules — and keep only the HONOR drivers. Running both at once makes them compete for the same hardware controls: the F7 microphone-mute hotkey has conflicted in practice, which can leave the shortcut dead or the LED out of sync. Honor PC Helper is meant as a lightweight replacement that reduces the resident resource footprint and some of the bugs of the original suite. After uninstalling PC Manager, the charge limit, keyboard backlight, performance mode and refresh rate still work; only a few features, such as switching HUNTER mode, need it.

**Some menu items are missing.** Those features are not exposed by your BIOS or your touchpad.

**A setting does not apply.** Look at `%LocalAppData%\HonorPCHelper\HonorPCHelper.log`; every rejected BIOS command is logged with its error code. If the privileged task was deleted or the exe was moved, the next change re-registers it with one UAC prompt.

**Fn+P is not reflected in the menu.** The app listens to `OemWMIEvent`; if the WMI event subscription could not start, the reason is in the log.

**F7, F8 or F12 does nothing.** They ride on the same `OemWMIEvent` subscription as Fn+P, so check the log for that first. The event codes are `0x287` (microphone), `0x288` (camera) and `0x28E` (screenshot) on a MagicBook Pro 14; if yours sends something else, open an issue with the codes your machine reports.

**F8 shows the notification but the camera keeps filming.** The model ships a camera without the Device MFT that reads `CameraStatus`. Open an issue with the laptop model and the camera's device ID from Device Manager.

**The brightness edge swipe changes brightness but shows no OSD.** The ACPI-WMI permission has not been granted yet — change any hardware setting once so the privileged task exists, then swipe again.

**The driver check reports nothing.** The app ignores the system proxy, but a firewall can still block `hihonorcloud.com` and `honor.com`.

## Uninstall

1. Untick **Start with Windows**, then **Exit**.
2. From an elevated prompt: `HonorPCHelper.exe --uninstall-privileged-tasks`.
3. Delete `HKCU\Software\HonorPCHelper`, `%LocalAppData%\HonorPCHelper` and the exe.

Set the charge limit to **Disabled** before removing the app if you want the battery to charge to 100% again — the thresholds live in the EC and stay there.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```powershell
.\build.ps1
```

The result is a single self-contained, compressed `dist\HonorPCHelper.exe`.

## Supporting the original author

The hardware layer (WMI/ACPI calls, EC writes, driver matching, the privileged task channel) is almost entirely the work of [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper) and its author. This repository continues from that community build; its additions are the notification card, the Fn+R / F3 / Fn+P hints, disabling HONOR services along with their leftover processes, and the visual control panel. The interface and interaction ideas are inspired by [G-Helper](https://github.com/seerge/g-helper); neither its code nor its layout was copied. If it let you remove HONOR PC Manager, you can support upstream development on Ko-fi. This repository does not accept donations.

[![Support the original author on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

Not affiliated with, endorsed by or supported by HONOR. HONOR and MagicBook are trademarks of their respective owners.
