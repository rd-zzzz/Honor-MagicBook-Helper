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

## Contents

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
| Touch | Press sensitivity, vibration strength, edge swipes for brightness/volume, two-finger panel gesture, corner press to minimise/close windows; dedicated touchscreen toggle | Panel, tray, F3 |
| Audio & privacy keys | Five speaker profiles (Dynamic or Standard / Movie / Music / Game / Call), three microphone modes (Single / Group / Surroundings); one-key mic & camera toggles | Panel, tray, F7 / F8 |
| System status | CPU temp/load/power, fan speed, battery temp & charge/discharge power, memory, drive C free space, network speed, plus 4 quick-jump status tiles | Overview page, tray hover |
| HONOR services | Stop or restore HONOR PC Manager background services and QiAnXin protection (risky actions ask for confirmation) | Panel, tray |
| Drivers & BIOS | Look up BIOS and driver updates in HONOR's official catalogue, download with verification; export/import third-party driver backups | Drivers and BIOS window |
| Utilities & settings | Hardware compatibility self-test, Windows dark/light mode & per-theme wallpaper, 3-language UI, notification cards, always-on-top, Updates & About, Uninstall cleanup | Settings page, tray |

A feature only appears when your model supports it (for example, a model without a pressure-sensitive touchpad hides vibration settings). **Charge limit, keyboard backlight, and high performance mode** are the exception: they are always shown, and on unsupported models the BIOS rejects the change with the reason logged.

**How to use**: Left-click the tray icon or press **F10** to toggle the control panel (**Esc** closes it). It opens centred above the taskbar or as a resizable floating window, with a top-right pin button for always-on-top and inline card status messages; right-click the tray icon for quick single toggles or hover for live sensor readings. The UI supports Simplified Chinese, English, and Russian, following Windows by default.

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

The first time you change a hardware setting, Windows shows a UAC prompt once. The app creates a scheduled task named **Honor MagicBook Helper Privileged Hardware** so every later change runs without another prompt. The touchpad left-edge brightness swipe uses the same task for a one-time grant (before granting, brightness still changes in fixed 3% steps without the Windows OSD).

## Function keys

| Key | Default action |
| --- | --- |
| **F3** | Turns the touchpad off or on |
| **F7** | Mutes or unmutes the microphone; key light follows |
| **F8** | Turns the camera off or on (works mid-call; state survives reboot) |
| **F10** | Opens or closes the control panel (taken over once HONOR PC Manager is uninstalled) |
| **YOYO** | Opens or closes the control panel (HONOR's assistant key) |
| **F12** | Region screenshot, same as Win+Shift+S |
| **Fn+Space** | Cycles keyboard backlight (off / low / high) |
| **Fn+R** | Switches display refresh rate |
| **Fn+P** | Turns high performance mode on or off (requires AC power and ≥ 20% battery) |
| **Ctrl+Win** | Toggles Windows key lock on release (disarms if a third key is pressed, e.g. virtual desktop shortcuts; toggleable on Keyboard page) |

Pressing these keys shows a small notification card at the bottom of the screen (automatically switching to a lightweight translucent style in exclusive-fullscreen games; can be turned off in Settings, though the mic and camera keys have no LED of their own, so disabling cards removes visual feedback). **F7, F8, F10, F12, Fn+R, and the YOYO key** can be remapped on the Keyboard page to any of 23 actions or set to "None"; brightness, volume, backlight, and touchpad keys are handled by firmware and cannot be rebound, though their actions can be assigned to the remappable keys. After wake from sleep, the app restores backlight, touchpad, charge limit, and refresh rate settings.

## Drivers and BIOS

Choose **Drivers** in the tray menu, or open **Settings → Drivers and BIOS** in the control panel, to view your BIOS version and driver list:

- Looks up BIOS, driver, and software updates for your model in HONOR's official catalogue: green means up to date, red means an update is available, grey means the installed version could not be read.
- Click a version number to download. Only official HONOR domains are accepted; SHA-256 is verified when provided by the server, and every downloaded `.exe` has its digital signature checked.
- **Nothing is installed automatically.** You decide whether to run any downloaded file.
- Export third-party system drivers to a zip backup and reinstall from a zip or `.inf` file (each operation requires one UAC confirmation).
- Updates for the app itself live in **Settings → About**; opening the driver window only checks once whether a newer app version exists.

## Network and privacy

The app has no telemetry and never sends serial numbers or unique device IDs. Every network request is listed below (connections to HONOR servers bypass the system proxy; GitHub self-update requests use the system proxy when configured and fall back to a direct connection if unreachable):

| When | Connects to | Why |
| --- | --- | --- |
| 2 minutes after start, then every 6 hours; on clicking **Check for updates** or opening the driver window | GitHub Releases | Checks for a new version of the app and downloads the update; requests go through the system proxy when one is configured and fall back to a direct connection when it cannot carry them |
| When the driver window opens | HONOR update platform `update.platform.hihonorcloud.com`, `update.hihonorcdn.com`, and official support site `selfservice-{ap,eu,cn}.honor.com` | Sends model name, region code, installed driver/BIOS versions, language, and OS version to look up updates |
| When you click download or update | The addresses above | Downloads the file |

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

Your model does not support those features, so the app hides them. Charge limit, keyboard backlight, and high performance mode are the exception: they always appear, and unsupported operations fail with the reason written to the log.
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
2. Open **Settings → Uninstall** in the control panel and click **Clean up and exit**. After confirmation, the app re-enables a disabled touchscreen if recorded, removes its scheduled task, autostart entry, local settings/cache, stored touchscreen controller record, and current-user ACPI-WMI / camera key permissions, then exits.
3. Delete `HonorMagicBookHelper.exe`.

Cleanup does not alter BIOS/EC hardware settings such as the charge limit. For scripted removal, run `HonorMagicBookHelper.exe --uninstall-privileged-tasks` from an elevated prompt.

## Known limitations

- **Limited tested models**: Tested in full only on HONOR MagicBook Pro 14 2026 (`ZQC-P`, BIOS 1.12); feature support on other models depends on BIOS.
- **HUNTER mode**: On MagicBook Pro 16 HUNTER, HUNTER mode can only be switched in HONOR PC Manager; while HUNTER is active, this app's performance mode switch is unavailable.
- **TurboX software layer**: Disabling PC Manager keeps BIOS/EC and Intel IPF/DTT active, but stops PC Manager's software-layer power policies—see [FAQ](#faq).
- **Eye comfort with HDR**: Eye comfort has no effect while HDR or Windows automatic colour management is on; the page shows the active state.
- **E-book, comfort display & colour modes**: Require Intel graphics; e-book mode and comfort display are mutually exclusive. Colour modes use HONOR factory calibration files when present, falling back to approximate calculation from the screen's ICC profile, and are hidden if neither exists (you can try restoring the factory profile from BIOS on the Eye comfort page). Switching colour profiles in Windows Settings does not change the picture—use the Display & colour page.
- **Screen care & AI defocus eye protection not included**: The first is not shown by PC Manager on the tested model; the second requires a permanent full-screen background process, which goes against this app's no-background-service design.
- **Audio limits**: Speaker profiles support Nahimic, HONOR Histen (paired with Awinic), and standalone Awinic (showing Dynamic as Standard on Histen / Awinic models), and may require restarting playback in some players to take effect; microphone modes support Realtek, Senary (Elevoc local RPC / native `IPropertyStore`), and ForteMedia (`FMAPOService` local RPC), and are hidden on unsupported models.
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
| Colour pipeline recovery markers & backup | `%LocalAppData%\HonorMagicBookHelper\` (`pixel-transformation.bin`, `onedlut-active.flag`, `icc-profile.txt`) |
| Driver transfer result & staging files | `%ProgramData%\HonorMagicBookHelper\driver-transfer.json`, `%Temp%\HonorMagicBookHelper\` |
| Temporary downloads (auto-cleaned) | `%LocalAppData%\HonorMagicBookHelper\DriverUpdates`, `…\AppUpdates` |
| Scheduled task | Task Scheduler → `Honor MagicBook Helper Privileged Hardware` |

The charge limit, backlight timeout, and F1–F12 hotkey mode live in hardware; the app also stores your preferences in `HKCU\Software\HonorMagicBookHelper` to restore them after wake-up if firmware resets them.

</details>

<details>
<summary><b>Command-line arguments (scripting and internal calls)</b></summary>
<br>

Not needed for everyday use.

| Argument | Purpose |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | Sets the charge limit |
| `--set-battery-thresholds <start,end>` | Sets any charge range, e.g. `40,80` |
| `--set-keyboard-backlight <Off\|Low\|High>` | Sets the backlight level |
| `--set-keyboard-backlight-timeout <seconds>` | Sets the backlight timeout (0 = always on) |
| `--set-fn-lock <Multimedia\|FunctionKeys>` | Switches F1–F12 hotkey mode |
| `--set-power-unlock <true\|false>` | Turns performance mode on or off |
| `--set-lid-open-power-on <true\|false>` | Turns power on when lid opens on or off |
| `--set-camera-off <true\|false>` | Turns the camera off or on |
| `--set-touchscreen-off <true\|false>` | Turns the touchscreen off or on |
| `--install-privileged-tasks` | Creates the scheduled task only |
| `--uninstall-privileged-tasks` | Removes the scheduled task (requires admin) |
| `--export-drivers <archive.zip>` | Exports third-party drivers (requires admin) |
| `--import-drivers <archive.zip\|folder\|file.inf>` | Imports and installs drivers |

`--set-*` arguments require administrator rights and create the scheduled task if needed. Other arguments (`--set-honor-services`, `--set-honor-security-sdk`, `--set-audio-profile`, `--set-microphone-scene`, `--set-bios-color-profile`, `--apply-*`, `--grant-*`, `--read-sensors`, `--write-battery-report`, `--enable-diagnostic-policy`, `--remove-privileged-task`, `--run-pending-hardware-command`, `--restart-after`) are for internal use. Exit codes: `0` success, `1` failure, `2` invalid arguments.

</details>

## Developers and feedback

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the repository root, run:

```powershell
.\build.ps1
```

The output binary is `dist\HonorMagicBookHelper.exe`. Run `.\verify.ps1` to execute automated checks.

- **Model compatibility & issues**: [Issues](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) and Pull Requests are welcome. When reporting compatibility on another MagicBook model, please run the **hardware compatibility self-test** in Settings and attach the sanitized report.
- Code conventions, architecture rules, and commit workflow: [`AGENTS.md`](AGENTS.md) (in Chinese).
- Control panel implementation log across releases: [`docs/control-panel-design.md`](docs/control-panel-design.md) (in Chinese).
- Version history: [`RELEASE_NOTES.md`](RELEASE_NOTES.md).

## License and acknowledgements

This repository is licensed under the [MIT License](LICENSE). It is based on [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper), which is also under the [MIT License](https://github.com/Wintego/Honor-PC-Helper?tab=MIT-1-ov-file); the upstream copyright and permission notice are preserved in [LICENSE](LICENSE).

Thanks to Wintego for open-sourcing [Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper). This project's hardware interface and tray foundation come from upstream, and it continues to iterate from there with a control panel as well as additional display, audio, and hotkey features.

This repository does not accept donations. If this tool let you uninstall HONOR PC Manager, please consider donating to support the original author:

[![Support the original author on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

This project is not affiliated with, endorsed, or supported by HONOR. HONOR and MagicBook are trademarks of their respective owners.
