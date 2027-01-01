# Honor MagicBook Helper — a lightweight open-source alternative to HONOR PC Manager

[![Latest release](https://img.shields.io/github/v/release/rd-zzzz/Honor-MagicBook-Helper?label=Download)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/rd-zzzz/Honor-MagicBook-Helper/total)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases)
[![Build](https://github.com/rd-zzzz/Honor-MagicBook-Helper/actions/workflows/build.yml/badge.svg)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/actions/workflows/build.yml)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20x64-blue)](#system-requirements)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)

[简体中文](README.md) | **English** | [Русский](README.ru.md)

**Honor MagicBook Helper** talks to the laptop's BIOS directly to manage everyday HONOR MagicBook hardware controls (charge limit, keyboard backlight, performance mode, refresh rate, eye comfort and colour modes, touchpad, audio, and driver updates), so **HONOR PC Manager is not needed** (excludes HUNTER-exclusive mode and PC Manager's software-layer scheduling). This project is based on [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper), building on its hardware interface and tray foundation.

- **Portable**: a single `HonorMagicBookHelper.exe` of about 48 MB. No installer, no .NET runtime to install.
- **Lightweight**: a tray icon and a panel that opens on demand. No background service.
- **No data collection**: no telemetry. It goes online only to check for updates and look up drivers; see [Network and privacy](#network-and-privacy).

![Honor MagicBook Helper control panel](Assets/Screenshot.en.png)

> [!NOTE]
> **Scope & notice**: This is an unofficial open-source tool, not affiliated with HONOR. It has been tested in full only on the **HONOR MagicBook Pro 14 2026 (`ZQC-P`, BIOS 1.12)**. Hardware changes are executed by the laptop's BIOS/EC and availability on other models depends on their BIOS—please evaluate for your model. Compatibility reports from other models (using the sanitized self-test in Settings) are welcome via [Issues](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues).

## Independent fork: Honor Control

[Honor Control](https://github.com/nanji0710/Honor-Control) is an independent fork of this project by [nanji0710](https://github.com/nanji0710). It is rewritten in Rust with a native Win32/GDI+ panel, targets HONOR WIN H7 and other gaming laptops, and adds Smart, Performance, and HUNTER performance modes, graphics mode switching, HNSDK fan levels, GPU overclocking, CPU power and temperature limits, and 2026 touchpad gestures. The author currently validates it mainly on the HONOR WIN H7 (NWB2-G, BIOS 3.06). It is not a new version of this program: code, tested models, features, and update channels are maintained separately by that fork. See its README for details and known limitations.

## Contents

- [Independent fork: Honor Control](#independent-fork-honor-control)
- [Features](#features)
- [Getting started](#getting-started)
- [Function keys](#function-keys)
- [Drivers and BIOS](#drivers-and-bios)
- [Network and privacy](#network-and-privacy)
- [FAQ](#faq)
- [Uninstall](#uninstall)
- [Known limitations](#known-limitations)
- [Advanced](#advanced)
- [Developers and feedback](#developers-and-feedback)
- [License and acknowledgements](#license-and-acknowledgements)

## Features

| Area | What it does | Where |
| --- | --- | --- |
| Battery & performance | Four charge limits (Off / Home 40–70% / Office 70–90% / Travel 95–100%), one-time 100% charge, battery condition/cycle count & Windows report export, power on when lid opens; performance mode, Windows power mode with AC/battery auto-switching; low-battery, low-power charger, and port power error alerts | Panel, tray, Fn+P |
| Keyboard | Three backlight levels, auto-off timeout & schedule; F1–F12 hotkey mode; Windows key lock (Enabled / Keep combos / Block all); remap F7 / F8 / F10 / F12 / Fn+R / YOYO (HONOR's assistant key) to any of 23 actions | Panel, tray, Fn+Space, Ctrl+Win |
| Display & colour | Discovers all supported refresh rates (AC/battery auto-switch, skip fullscreen, or manual); Keep awake (prevent sleep with timer); DDC/CI brightness sliders & sync for external monitors; 13 calibrated colour modes synced with Windows colour profiles | Panel, tray, Fn+R |
| Eye comfort | Eye comfort with 3 colour temperatures, e-book / comfort display, natural light, hourly schedule; detects HDR & auto colour management; BIOS factory colour profile recovery when missing | Panel, tray |
| Touch | Press sensitivity, vibration strength, edge swipes for brightness/volume, two-finger panel gesture, corner press to minimise/close windows (closes only the current tab in tabbed browsers such as Edge and Chrome); dedicated touchscreen toggle | Panel, tray, F3 |
| Audio & privacy keys | Five speaker profiles (Dynamic, Standard or Auto depending on the backend / Movie / Music / Game / Call), three microphone modes (Single / Group / Surroundings), call noise reduction; one-key mic & camera toggles | Panel, tray, F7 / F8 |
| System status | CPU temp/load/power, fan speed, battery temp & charge/discharge power, memory, drive C free space, network speed, plus customizable shortcut tiles on the Overview page | Overview page, tray hover |
| HONOR services | Stop or restore HONOR PC Manager background services and QiAnXin protection (risky actions ask for confirmation) | Panel, tray |
| Drivers & BIOS | Look up BIOS and driver updates in HONOR's official catalogue, download in your default browser; back up third-party drivers to `.zip` or a folder, and restore from `.zip`, `.inf`, or folder in Settings or the Drivers window | Settings page, Drivers and BIOS window |
| Magnetic camera | On models with magnetic camera events, notifications show connection, orientation, privacy restrictions and storage. The app never opens the camera or changes privacy settings. | Notifications |
| Internal display colour | When factory tables and ICC data are missing, validated internal display EDID data can provide an approximate colour profile. The display page labels the estimate. | Display |
| Hardware self-test | Reports charge and lighting capabilities, control visibility, cache age and the ICC directory source. Unknown touchpads are listed for diagnosis only and receive no commands. | Settings |
| Offline audio diagnostics | The self-test distinguishes installed audio components, registry settings, service status and live interface checks. | Settings |
| Utilities & settings | Hardware compatibility self-test, Windows dark/light mode & per-theme wallpaper, 3-language UI, notification cards, always-on-top, Updates & About, Uninstall cleanup | Settings page, tray |

A feature only appears when your model supports it (for example, a model without a pressure-sensitive touchpad hides vibration settings). **Charge limits, backlight level and timeout** are checked separately. A firmware rejection hides a control only without evidence of support. Temporary read failures keep controls available, including cancellation of one-time charging and backlight schedules. **High performance mode** (BIOS `0x0F04`) is shown by default on all HONOR models and hides automatically if the current firmware explicitly rejects `0x0E04` reads or `0x0F04` writes, while Windows power mode continues to work independently. Stale readings are refreshed before automatic activation. On unplug, low battery or suspend, the app can use the last valid capability record to exit high performance mode. Use the high performance switch to retry a temporary read failure.

**Open the panel** by left-clicking the tray icon or pressing **F10**. Use either shortcut again to close it. The panel slides up from the bottom at the centre or left, or opens as a movable, resizable window. The pin keeps it on top. Cards show the results of your changes. **Esc** exits tile editing or closes the panel when you are not editing.

Right-click the tray icon for quick settings or hover over it for live readings. The interface supports Simplified Chinese, English and Russian and follows Windows by default.

The Quick access card on the Overview page shows six tiles by default: battery protection, performance mode, refresh rate, eye comfort, keyboard backlight, and Windows theme. Click a tile's body to switch or cycle its setting, or click the arrow button in its top-right corner to open the corresponding settings page. Click **Edit** in the card's top-right corner to drag tiles to reorder them, click a tile to move, replace, or remove it, press `Esc` to leave edit mode, add tiles (candidates appear according to your hardware's support, up to 8 tiles), remove hidden unavailable tiles that still occupy slots, or restore the defaults in one click. Clicking the refresh rate tile switches rates immediately and does not change the saved AC / battery rules for automatic switching, so the next switch between AC and battery still follows the saved rule.

## Getting started

### System requirements

- Windows 10 or 11 (x64)
- An HONOR MagicBook laptop
- HONOR PC Manager is **not** needed. If installed, uninstalling its main program is recommended (HONOR drivers can stay), otherwise both apps react to the function keys.

### Install and run

1. Download `HonorMagicBookHelper.exe` from the [latest release](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest).
2. Double-click it; an icon appears in the system tray.
3. Left-click to open the control panel, right-click for the tray menu. **Start with Windows** is enabled by default on first launch and can be turned off in the menu or Settings.

### SmartScreen and file verification

Release binaries are built directly from public source by [GitHub Actions](.github/workflows/build.yml) without a commercial code-signing certificate, so Windows SmartScreen or antivirus tools may warn on first launch. You can verify the downloaded file's SHA-256 against the digest shown on the GitHub Releases page, or build it yourself via `.\build.ps1` (see [Developers and feedback](#developers-and-feedback)):

```powershell
Get-FileHash .\HonorMagicBookHelper.exe -Algorithm SHA256
```

### Administrator rights

- **Everyday controls** such as refresh rate, touchpad gestures and call noise reduction work without administrator rights.
- **Elevated operations** such as setting the charge limit may trigger a UAC prompt on first use. After approval, the app tries to register the **Honor MagicBook Helper Privileged Hardware** scheduled task. It uses that task for later operations and may prompt again if the task is unavailable or cannot start. Driver import and export each request elevation separately.
- **Brightness gestures** use a one-time permission. Until granted, swiping along the left edge of the touchpad adjusts brightness in 3% steps without the Windows brightness indicator.

The task uses the full path to the executable. Keep the app in a fixed folder where only you or an administrator can change the files. Moving or renaming the executable may require another UAC prompt to register the new path.

If the command was cancelled, you can retry. If the setting may still be applying, wait a few seconds and check its status before trying again.

## Function keys

| Key | Default action |
| --- | --- |
| **F3** | Turns the touchpad off or on |
| **F7** | Mutes or unmutes the microphone and updates the key light on supported models |
| **F8** | Turns the camera off or on (works mid-call; state survives reboot) |
| **F10** | Opens or closes the control panel (taken over once HONOR PC Manager is uninstalled) |
| **YOYO** | Opens or closes the control panel (HONOR's assistant key) |
| **F12** | Region screenshot, same as Win+Shift+S |
| **Fn+Space** | Cycles keyboard backlight (off / low / high) |
| **Fn+R** | Switches display refresh rate |
| **Fn+P** | Turns high performance mode on or off (requires AC power and ≥ 20% battery) |
| **Ctrl+Win** | Toggles Windows key lock on release (disarms if a third key is pressed, e.g. virtual desktop shortcuts; toggleable on Keyboard page) |

Pressing a function key shows a notification card at the bottom of the screen. In exclusive fullscreen games the card switches to a lightweight translucent style. You can turn cards off in Settings. If your model lacks an indicator or the firmware cannot update it, leave cards on to confirm microphone and camera status.

On the Keyboard page, assign **F7, F8, F10, F12, Fn+R and YOYO** to any of 23 actions or choose "None". Firmware handles the brightness, volume, backlight and touchpad keys directly. You can assign their actions to the keys listed above. After waking from sleep, the app restores backlight, touchpad, charge limit and refresh rate settings.

## Drivers and BIOS

Choose **Drivers** in the tray menu, or open **Settings → Drivers and BIOS** in the control panel, to view your BIOS version and driver list:

- Looks up BIOS, driver, and software updates for your model in HONOR's official catalogue: green means up to date, red means an update is available, grey means the installed version could not be read.
- The window title shows the matched HONOR catalog model. BIOS downloads require an exact board match or a verified model mapping. You can still check drivers when BIOS is skipped.
- Select **Match by serial** to the left of **Back up**, enter the verification code and confirm. HONOR China identifies the product family. The app checks the configuration locally and keeps the previous list if it cannot verify a match. The button requires a valid serial number. The status line shows the lookup method, updates found and any incomplete checks.
- Click a version to open an official HONOR HTTPS link in your default browser. BIOS downloads require confirmation. The browser handles redirects, storage and progress. The app cannot verify the saved file. Check the model, digital signature and published SHA-256 if available before installation.
- **Nothing is installed automatically.** You decide whether to run any downloaded file.
- From **Settings → Drivers and BIOS** or the driver window, use **Back up / Restore** to save third-party system drivers to a fast-compressed `.zip` archive or a new backup subfolder, or restore them from a `.zip`, a single `.inf`, or a driver folder (each operation requires one UAC confirmation, backups show live progress, and closing either window does not cancel an active transfer).
- Updates for the app itself live in **Settings → About**; opening the driver window only checks once whether a newer app version exists.

## Network and privacy

The app has no telemetry. Ordinary checks and refreshes do not send the serial number. Every network request is listed below (connections to HONOR servers bypass the system proxy; GitHub self-update requests use the system proxy when configured and fall back to a direct connection if unreachable):

| When | Connects to | Why |
| --- | --- | --- |
| 2 minutes after start, then every 6 hours; on clicking **Check for updates** or opening the driver window | GitHub Releases | Checks for a new version of the app and downloads the update; requests go through the system proxy when one is configured and fall back to a direct connection when it cannot carry them |
| When the driver window opens | HONOR update platform `update.platform.hihonorcloud.com`, `update.hihonorcdn.com`, and official support site `selfservice-{ap,eu,cn}.honor.com` | Sends model name, region code, installed driver/BIOS versions, language, and OS version to look up updates |
| Opening and confirming Match by serial | `selfservice-cn.honor.com`, `selfservice-cn.hihonor.com` | Fetch a verification image. Only **Send once** submits the serial number, code and session ID once to `selfservice-cn.honor.com`. No saved permission or automatic retry. Further catalog requests omit the serial number |
| Clicking a driver or BIOS version | Official HONOR HTTPS address | The default browser downloads the file. App updates stay in the app |

**Self-updates**: When a new version is available, a red dot appears on the tray icon and **Update to …** appears in the menu and panel top bar. Downloaded updates are verified (size, SHA-256, version metadata) before replacing the exe and restarting; any failure restores the previous version.

## FAQ

<details>
<summary><b>Do I need to keep HONOR PC Manager?</b></summary>
<br>

No. Uninstalling its main program and background services is recommended (keep only the HONOR drivers). Running both causes conflicts over the same hardware controls, which can break function keys or LED states. After uninstalling, only **HUNTER mode** (the gaming performance mode on MagicBook Pro 16 HUNTER) still requires PC Manager.

If you do not want to uninstall it yet, try **HONOR services → Disable HONOR services** in the tray menu first. Switch PC Manager back to normal mode beforehand—see the next question.
</details>

<details>
<summary><b>Why does the battery drain faster after disabling PC Manager?</b></summary>
<br>

Two common reasons:

1. **Leftover performance power plan**: PC Manager binds performance mode to its own "Honor Performance" Windows power plan. Once disabled or uninstalled, Windows stays on whichever plan was active last. You can switch back to Balanced with one click on the **Battery & performance** page, or run:
   ```powershell
   powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e
   ```
2. **Software-layer TurboX scheduling stops**: HONOR's **TurboX** (its system power/performance framework) has two layers. The lower BIOS/EC thermal-power baseline and Intel IPF/DTT dynamic tuning keep running after PC Manager is disabled, while PC Manager's upper-layer software plugins (per-scenario dynamic power hints, background process throttling/suspension, conference camera frame-rate reduction, and browser power policies) stop (their kernel drivers remain loaded but idle). Actual battery impact depends on background workload and has not been benchmarked across scenarios.
</details>

<details>
<summary><b>Why are some menu items missing?</b></summary>
<br>

Your model does not support or has not verified those features, so the app hides them. Charge limit and keyboard backlight are the exception: they always appear, and unsupported operations fail with the reason written to the log. BIOS high performance mode appears by default on all HONOR models. It is hidden if the current firmware explicitly rejects a read or write. If the firmware refuses a change while you select a Windows power mode, only the Windows mode is applied when conditions still allow it.
</details>

<details>
<summary><b>Why did a setting not take effect?</b></summary>
<br>

Open the log from the Settings page (`%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log`); hardware rejections are logged there with error codes. If you moved the exe file, seeing one more UAC prompt on the next hardware change is expected.
</details>

<details>
<summary><b>Why does exporting the battery report say the Diagnostic Policy Service is disabled?</b></summary>
<br>

Windows battery reports require the **Diagnostic Policy Service**, which some system optimizers disable. Click **Enable DPS and retry** under the export button on the Battery page to enable only that service and retry, or set it to Automatic and start it manually in `services.msc`.
</details>

<details>
<summary><b>What if a function key does nothing?</b></summary>
<br>

First verify that HONOR PC Manager is uninstalled or its services are disabled. If the key still does nothing, check the log for `Unhandled HONOR WMI event 0x…` and [open an issue](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) with that line and your laptop model.
</details>

<details>
<summary><b>Why does F8 say the camera is off while it still works?</b></summary>
<br>

Your model's camera may not support this toggle mechanism. Please open an issue with your laptop model and the camera's device ID from Device Manager.
</details>

<details>
<summary><b>Why do corner presses or the two-finger swipe not open the panel?</b></summary>
<br>

Those touchpad gestures require HONOR PC Manager's background services to be stopped so they do not conflict. Uninstall PC Manager or disable HONOR services from the tray menu.
</details>

<details>
<summary><b>Why is the driver list empty?</b></summary>
<br>

Check whether a firewall blocks `hihonorcloud.com`, `hihonorcdn.com`, `hihonor.com`, or `honor.com`. Note that driver lookups do not use the system proxy.
</details>

## Uninstall

1. If you want the battery to charge to 100% again, set **Charge limit** to **Off** first (the limit is stored in hardware and persists after deleting the app).
2. Open **Settings → Uninstall** and select **Clean up and exit**. After confirmation, the app performs the administrative cleanup below, removes its autostart entry, local settings and cache, then exits.
3. Delete `HonorMagicBookHelper.exe`.

For **administrative cleanup** alone, run `HonorMagicBookHelper.exe --uninstall-privileged-tasks` from an elevated terminal. It removes the scheduled task, revokes the current user's ACPI-WMI and camera registry permissions, and cleans up temporary driver transfer files. If the recorded touchscreen controller is disabled, the app tries to re-enable it before removing the record. Running the command alone preserves autostart and user settings. Both cleanup methods leave the BIOS/EC charge limit unchanged.

## Known limitations

- **Limited tested models**: Tested in full only on HONOR MagicBook Pro 14 2026 (`ZQC-P`, BIOS 1.12); feature support on other models depends on BIOS.
- **HUNTER mode**: On MagicBook Pro 16 HUNTER, HUNTER mode can only be switched in HONOR PC Manager; while HUNTER is active, this app's performance mode switch is unavailable.
- **TurboX software layer**: Disabling PC Manager keeps BIOS/EC and Intel IPF/DTT active, but stops PC Manager's software-layer power policies—see [FAQ](#faq).
- **Eye comfort with HDR**: Eye comfort has no effect while HDR or Windows automatic colour management is on; the page shows the active state. On AMD GPUs, eye comfort tries driver white-point adjustment first (pending live verification on AMD Ryzen hardware) and falls back to the standard gamma curve if unsupported.
- **E-book, comfort display & colour modes**: Require Intel graphics; e-book mode and comfort display are mutually exclusive. Colour modes use HONOR factory calibration files when present, falling back to approximate calculation from the screen's ICC profile, and are hidden if neither exists (you can try restoring the factory profile from BIOS on the Eye comfort page). Switching colour profiles in Windows Settings does not change the picture—use the Display & colour page.
- **Screen care & AI defocus eye protection not included**: The first is not shown by PC Manager on the tested model; the second requires a permanent full-screen background process, which goes against this app's no-background-service design.
- **Audio limits**: Speaker profiles support Nahimic, HONOR Histen (paired with Awinic), standalone Awinic, and DTS:X Ultra (`DtsApo4Service` local RPC, pending live verification; Dynamic is shown as Standard on Histen / Awinic and Auto on DTS), and may require restarting playback in some players to take effect; microphone modes support Realtek, Senary (Elevoc local RPC / native `IPropertyStore`), and ForteMedia (`FMAPOService` local RPC); call noise reduction (downlink playback) supports Realtek COM and Senary Elevoc local RPC (pending live verification on Senary), and unsupported models hide these controls automatically.
- **Windows key lock scope**: The low-level keyboard hook runs in the unprivileged tray process (no kernel driver or resident elevated service), so Windows bypasses it while Task Manager or an elevated window has focus. `Fn + Win` emits no separate firmware event, so the built-in shortcut uses `Ctrl + Win`.

## Advanced

<details>
<summary><b>Where data is stored (registry, logs, and local cache)</b></summary>
<br>

| What | Where |
| --- | --- |
| Settings & preferences | `HKCU\Software\HonorMagicBookHelper` |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorMagicBookHelper` |
| Camera switch state & permission grant | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings` (including `CameraStatus`) |
| Direct hotkey WMI permission grant | `HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security\abbc0f5b-8ea1-11d1-a000-c90629100000` |
| Stored touchscreen controller ID | `HKLM\SOFTWARE\HonorMagicBookHelper` (`TouchscreenControllerId`) |
| Log (up to 1 MB, 3 old logs kept) | `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log` |
| Battery report (overwritten each export) | `%LocalAppData%\HonorMagicBookHelper\battery-report.html` |
| Hardware self-test report (sanitized text) | `%LocalAppData%\HonorMagicBookHelper\hardware-self-test.txt` |
| Colour pipeline recovery markers & backup | `%LocalAppData%\HonorMagicBookHelper\` (`pixel-transformation.bin`, `onedlut-active.flag`, `icc-profile.txt`, `amd-adl-whitepoint.bin`) |
| Driver transfer results, progress and lock file | `driver-transfer-{runId}.json`, `driver-transfer-progress-{runId}.json`, `driver-transfer.json` and `driver-transfer.lock` in `%ProgramData%\HonorMagicBookHelper\` |
| Driver staging folder | `%ProgramData%\HonorMagicBookHelper\Staging\`. Cleanup also removes the legacy folder `%Temp%\HonorMagicBookHelper\` |
| PC Manager call noise reduction state | `HKCU\SOFTWARE\HONOR\PCManager\SmartAudio\CallNoiseStatus`, updated only when the subkey already exists and a manual change succeeds |
| Temporary downloads (auto-cleaned) | `%LocalAppData%\HonorMagicBookHelper\AppUpdates` |
| Scheduled task | Task Scheduler → `Honor MagicBook Helper Privileged Hardware` |

The charge limit, backlight timeout, and F1–F12 hotkey mode live in hardware; the app also stores your preferences in `HKCU\Software\HonorMagicBookHelper` to restore them after wake-up if firmware resets them.

</details>

<details>
<summary><b>Command-line arguments (scripting and internal calls)</b></summary>
<br>

For scripted use, run the following commands from an elevated terminal. The `--set-*` commands also try to register the scheduled task even if the hardware rejects the setting.

| Argument | Purpose |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | Sets the charge limit |
| `--set-battery-thresholds <start,end>` | Sets the charge range, e.g. `40,80`. Use integers from 0 to 100 with start ≤ end. The pair `0,0` is invalid |
| `--set-keyboard-backlight <Off\|Low\|High>` | Sets the backlight level |
| `--set-keyboard-backlight-timeout <seconds>` | Accepts whole seconds from 0 to 65535. `0` keeps the backlight on. Values above 300 are capped at 300 seconds |
| `--set-fn-lock <Multimedia\|FunctionKeys>` | Switches F1–F12 hotkey mode |
| `--set-power-unlock <true\|false>` | Turns performance mode on or off and saves the manual preference |
| `--set-lid-open-power-on <true\|false>` | Turns power on when lid opens on or off |
| `--set-camera-off <true\|false>` | `true` turns the camera off, `false` turns it on |
| `--set-touchscreen-off <true\|false>` | `true` disables the touchscreen, `false` enables it |
| `--install-privileged-tasks` | Registers the privileged scheduled task for the current executable path |
| `--uninstall-privileged-tasks` | Runs [administrative cleanup](#uninstall), including an attempt to re-enable a disabled touchscreen if recorded |
| `--export-drivers <archive.zip\|folder>` | Exports third-party drivers |
| `--import-drivers <archive.zip\|folder\|file.inf>` | Imports and installs drivers |

For these commands, `0` means success, `1` means failure and `2` indicates invalid arguments or incomplete cleanup.

The app uses the following arguments internally. The scheduler uses `--apply-scheduled-backlight-elevated` to change brightness with elevated privileges while preserving the manual backlight preference.

`--set-honor-services`, `--set-honor-security-sdk`, `--set-audio-profile`, `--set-microphone-scene`, `--set-bios-color-profile`, `--apply-*`, `--grant-*`, `--read-sensors`, `--write-battery-report`, `--enable-diagnostic-policy`, `--remove-privileged-task`, `--run-pending-hardware-command`, `--restart-after`

</details>

## Developers and feedback

On Windows, install PowerShell 7 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Run these commands in PowerShell 7 from the repository root.

```powershell
.\verify.ps1 && .\build.ps1
```

After verification passes, build the app. The output is `dist\HonorMagicBookHelper.exe`. The build excludes test code. See the [verification guide](Tests/README.md) (in Chinese).

- **Model compatibility & issues**: [Issues](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) and Pull Requests are welcome. When reporting compatibility on another MagicBook model, please run the **hardware compatibility self-test** in Settings and attach the sanitized report.
- Code conventions, architecture rules, and commit workflow: [`AGENTS.md`](AGENTS.md) (in Chinese).
- Version history: [`RELEASE_NOTES.md`](RELEASE_NOTES.md).

## License and acknowledgements

This repository is licensed under the [MIT License](LICENSE). It is based on [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper), which is also under the [MIT License](https://github.com/Wintego/Honor-PC-Helper?tab=MIT-1-ov-file); the upstream copyright and permission notice are preserved in [LICENSE](LICENSE).

Thanks to Wintego for open-sourcing [Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper). This project's hardware interface and tray foundation come from upstream, and it continues to iterate from there with a control panel as well as additional display, audio, and hotkey features.

This repository does not accept donations. If this tool let you uninstall HONOR PC Manager, please consider donating to support the original author:

[![Support the original author on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

This project is not affiliated with, endorsed, or supported by HONOR. HONOR and MagicBook are trademarks of their respective owners.
