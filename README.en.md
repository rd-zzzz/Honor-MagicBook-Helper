# Honor MagicBook Helper — a lightweight open-source alternative to HONOR PC Manager

[![Latest release](https://img.shields.io/github/v/release/rd-zzzz/Honor-MagicBook-Helper?label=Download)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/rd-zzzz/Honor-MagicBook-Helper/total)](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20x64-blue)](#system-requirements)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)

[简体中文](README.md) | **English** | [Русский](README.ru.md)

**Honor MagicBook Helper** manages the hardware of HONOR MagicBook laptops: the charge limit, keyboard backlight, performance mode, display refresh rate, touchpad and driver updates. It talks to the laptop's BIOS directly, so **HONOR PC Manager is not needed**. It is based on [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper), building on its hardware interface and tray foundation.

- **Portable**: a single `HonorMagicBookHelper.exe` of about 48 MB. No installer, no .NET runtime to install.
- **Lightweight**: a tray icon and a panel that opens when you need it. No background service.
- **No data collection**: no telemetry. It goes online only to check for updates and look up drivers, see [Network and privacy](#network-and-privacy).

![Honor MagicBook Helper control panel](Assets/Screenshot.en.png)

## Contents

- [Features](#features)
- [Getting started](#getting-started)
- [Control panel](#control-panel)
- [Tray menu](#tray-menu)
- [Function keys](#function-keys)
- [Drivers and BIOS](#drivers-and-bios)
- [Network and privacy](#network-and-privacy)
- [FAQ](#faq)
- [Uninstall](#uninstall)
- [Known limitations](#known-limitations)
- [Advanced](#advanced)
- [Developers](#developers)
- [License](#license)
- [Acknowledgements](#acknowledgements)

## Features

| Feature | What it does | Where |
| --- | --- | --- |
| Battery | Four charge limits (Off / Home 40–70% / Office 70–90% / Travel 95–100%), one-time 100% charge (restores on unplug or next boot), battery condition and Windows battery report export; low-battery and low-power charger alerts | Panel, tray menu |
| Keyboard | Three backlight levels, auto-off timeout, backlight on a schedule; F1–F12 hotkey mode; Windows key lock (block standalone Start presses or all combinations); the actions of the function keys (F7, F8, F10, F12, Fn+R, YOYO) can be changed | Panel, tray menu, Fn+Space, Ctrl+Win |
| Performance | Performance mode switch, Windows power mode (Best efficiency / Balanced / Best performance) with AC/battery auto-switching, on the same page as the charge limit | Battery & performance page, tray menu, Fn+P |
| Display | Discovers all panel-supported refresh rates with AC/battery auto-switching or manual selection; DDC/CI external monitor brightness slider and optional sync; 13 calibrated colour modes that also switch the Windows colour profile | Panel (Display & colour), tray menu, Fn+R |
| Eye comfort | Eye comfort mode with adjustable colour temperature (less blue light), e-book mode, comfort display, natural light; can turn on and off on a schedule | Panel, tray menu |
| Touchpad | Press sensitivity, vibration strength, edge swipes for brightness and volume, corner presses to minimise or close a window | Panel, tray menu, F3 |
| Touchscreen | Turn the touchscreen off or on | Panel, tray menu |
| Microphone / camera | Mute the microphone and turn off the camera with one key | F7, F8 |
| System status | CPU temperature and load, fan speed, battery power, CPU power, memory, free space on drive C, network speed | Overview page, tray icon hover |
| Utilities | Keep awake (prevent sleep with timer options), hardware compatibility self-test (sanitized report), Windows dark mode and per-theme wallpaper | Settings page, tray menu |
| Audio | Five speaker profiles (Dynamic / Movie / Music / Game / Call); three microphone modes (Single person / Group / Surroundings) | Panel, tray menu |
| HONOR services | Stop or restore the HONOR PC Manager background services and QiAnXin protection | Panel, tray menu |
| Drivers | Looks up BIOS and driver updates for your model in HONOR's official catalogue, downloads and verifies them | Drivers and BIOS window |

A feature only appears when your model supports it. For example, a model without a pressure-sensitive touchpad shows no vibration setting.

## Getting started

### System requirements

- Windows 10 or 11 (x64)
- A HONOR MagicBook laptop
- HONOR PC Manager is **not** needed. If it is installed, uninstalling it is recommended (the HONOR drivers can stay), otherwise both programs react to the function keys.

### Install and run

1. Download `HonorMagicBookHelper.exe` from the [latest release](https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest).
2. Double-click it. An icon appears in the system tray.
3. Left-click the icon to open the control panel, right-click it for the menu. To run it at sign-in, tick **Start with Windows** in the menu.

### Administrator rights

The first time you change a hardware setting, Windows shows a UAC prompt once. The app uses it to create a scheduled task named **Honor MagicBook Helper Privileged Hardware**. Every later change goes through that task, without another prompt.

The left-edge brightness swipe on the touchpad also needs a one-time grant, done by the same task. Before the grant, brightness still changes, but always in 3% steps and without the Windows brightness indicator.

## Control panel

Left-click the tray icon, press **F10**, or choose the first item of the tray menu to open the control panel. Do the same again or press **Esc** to close it.

By default the panel slides up centred above the taskbar. On the Settings page you can switch to a floating window, which can be dragged and resized and remembers where it was. The result of a change (applied, cancelled, or why it failed) is shown on the card itself, not in a dialog.

| Page | Contents |
| --- | --- |
| Overview | CPU temperature and load, fan speed, battery temperature, battery power (positive while charging, negative while discharging, and the whole machine's draw on battery), CPU power, memory, free space on drive C, network speed; four status tiles (battery, backlight, refresh rate, performance) that open the matching page |
| Battery & performance | Four charge limits and one-time 100% charge; battery condition and Windows battery report export; performance mode switch; Windows power mode with AC/battery auto-switching and one-click return to Balanced; low-battery and low-power charger alerts |
| Keyboard | Backlight level, auto-off timeout, backlight schedule; F1–F12 hotkey mode (switches between pressing F1–F12 directly and Fn + F1–F12); Windows key lock (Enabled / Keep combos / Block all with remembered state and Ctrl + Win toggle switch); function key actions: one of 23 actions for each of F7 / F8 / F10 / F12 / Fn+R / YOYO (the app's own features, Windows key lock, keep awake, brightness, volume and media keys, lock, screen off and more) |
| Touchpad & touchscreen | Press sensitivity, vibration strength, gesture switches; the touchscreen has its own card to turn it off or on |
| Display & colour | Dynamic refresh rate enumeration (AC/battery auto-switching, skip full-screen apps, manual internal rate control in multi-display setups); DDC/CI hardware brightness sliders and sync when external displays are connected; native plus 13 calibrated colour modes (Web & office, Photography, Cinema, Graphic design, HDTV, SDTV, Game, MagicP3, Vivid and more), each also switching the Windows colour profile |
| Eye comfort | Eye comfort switch, three colour temperatures (Cool / Standard / Warm), e-book mode or comfort display (one at a time), natural light, an hourly schedule; a notice when HDR or automatic colour management is on |
| Audio | Five speaker profiles (Dynamic / Movie / Music / Game / Call); three microphone modes (Single person / Group / Surroundings) |
| HONOR services | Stop or restore the HONOR PC Manager background services and QiAnXin protection; risky actions ask for confirmation |
| Settings | Interface language, light / dark / system theme for the app, Windows dark / light mode, a wallpaper per mode, window placement, always on top, reset the window position, start with Windows, notification cards, keep awake (with timer and stop-on-unplug), the Drivers and BIOS window, hardware compatibility self-test (sanitized report), check for updates, open the log, clean up and exit |

The interface is available in Simplified Chinese, English and Russian. It follows the Windows display language by default (other languages fall back to English), and you can fix it to one of the three on the Settings page.

## Tray menu

The tray menu is for switching a single setting quickly.

| Item | Description |
| --- | --- |
| **Open control panel** | See [Control panel](#control-panel). Always on top is switched with the pin button at the bottom right of the panel or on the Settings page |
| **Charge limit** | Sets the charge limit, or lifts it to 100% once until unplugged or restarted. Stored in the power controller, so it survives a restart and works while the app is not running |
| **Keyboard** | Backlight (off / low / high), auto-off timeout (never to 5 minutes, 1 minute by default), backlight on the hour by schedule, F1–F12 hotkey mode (press F1–F12 / press Fn + F1–F12), Windows key lock (Enabled / Keep combos / Block all) |
| **Touchpad** | Press sensitivity (low / high), vibration strength (low / medium / high), gestures: swipe along the left edge for brightness, the right edge for volume, two fingers left from the right edge to open the panel, press the top-left corner to minimise and the top-right corner to close the current window |
| **Touchscreen** | Turns the touchscreen off or on; the state survives a restart |
| **Performance mode** | Same as Fn+P. Needs AC power and at least 20% charge; turns off on sleep or when the charger is unplugged. The tray icon is filled while it is on |
| **Refresh rate** | Switches the refresh rate when the charger is plugged in or out and lets you switch the current rate directly. Automatic switching stays scoped to single-screen use; manual switching and Fn+R keep working with external monitors attached |
| **Display & eye comfort** | Eye comfort switch and colour temperature; e-book mode, comfort display, natural light. E-book mode and comfort display need Intel graphics; eye comfort has no effect with HDR on, see [Known limitations](#known-limitations) |
| **Audio** | Five speaker profiles, three microphone modes |
| **Keep awake** | Keeps the screen on and prevents sleep (indefinitely / 30 min / 1 h / 2 h), with optional stop when unplugged |
| **HONOR services** | Stops the HONOR PC Manager background services and ends its leftover processes; re-enabling restores how they started before. QiAnXin protection, bundled with PC Manager, is disabled or restored separately in the same submenu |
| **Drivers** | Opens the Drivers and BIOS window |
| **Start with Windows** | Runs the app after you sign in |

Hover over the tray icon to see the current mode, backlight, charge limit, charge or discharge power, CPU and battery temperature and fan speed.

## Function keys

| Key | Action |
| --- | --- |
| **F3** | Turns the touchpad off or on |
| **F7** | Mutes or unmutes the microphone; the key light follows |
| **F8** | Turns the camera off or on. Works during a call too, the other side sees a black picture; the state survives a restart |
| **F10** | Opens or closes the control panel (the app takes this key over only after HONOR PC Manager is uninstalled) |
| **F12** | Region screenshot, same as Win+Shift+S |
| **Fn+Space** | Cycles the keyboard backlight through off, low and high |
| **Fn+R** | Switches the display refresh rate |
| **Fn+P** | Turns performance mode on or off |
| **Ctrl+Win** | Toggles Windows key lock on release (disarms when a third key is pressed, such as virtual desktop shortcuts; can be turned off on the Keyboard page) |

After a key press, a small card at the bottom of the screen shows the new state. You can turn the cards off on the Settings page, but the microphone and camera keys have no light of their own, so without the cards a press gives no feedback at all.

The app itself performs the actions of F7, F8, F10, F12, Fn+R and the YOYO key, so you can change them on the Keyboard page: microphone, camera, screenshot, control panel, refresh rate, eye comfort, performance mode, brightness, keyboard backlight, touchscreen, volume and playback, lock, screen off, calculator, Windows dark mode, keep awake, Windows key lock, or nothing to silence the key. The brightness, volume, backlight and touchpad keys are handled by the firmware and cannot be changed, but their actions can be given to the keys above.

After the laptop wakes from sleep, the app restores the backlight, touchpad, charge limit and refresh rate settings.

## Drivers and BIOS

Choose **Drivers** in the tray menu, or open it from the Drivers and BIOS card under **Settings**, to see the BIOS version and the driver list of your laptop.

- The app looks up the BIOS, drivers and software for your model in HONOR's official driver catalogue. Green means up to date, red means an update is available, grey means the installed version could not be read.
- Click a version number to download it. Only download addresses on HONOR's official domains are accepted; the SHA-256 is checked when the server provides a hash, and the digital signature of every downloaded `.exe` is verified.
- **Nothing is installed automatically.** You decide whether to run a file once it is downloaded.
- You can export the third-party drivers in the system to a zip backup and later reinstall them from the zip or from a single `.inf` file. Export and import each need one UAC confirmation.
- Updates of the app itself are not in this window: **Settings → About** downloads and installs them. Opening the driver window only checks once whether a new version exists.

## Network and privacy

The app has no telemetry and never sends serial numbers or unique device IDs. This is every time it goes online (requests to both GitHub and HONOR servers bypass the system proxy):

| When | Connects to | Why |
| --- | --- | --- |
| 2 minutes after start, then every 6 hours; when you click **Check for updates** or open the driver window | GitHub Releases | Checks for a new version of the app |
| When the driver window opens | The HONOR update platform `update.platform.hihonorcloud.com`, its package host `update.hihonorcdn.com`, and HONOR's official support site `selfservice-{ap,eu,cn}.honor.com` | Sends model name, region code, installed driver/BIOS version list, language and OS version to look up updates |
| When you click download or update | The addresses above | Downloads the file |

**Updates of the app itself**: when a new version is out, a red dot appears on the tray icon and the menu gains **Update to …**. Clicking it downloads the update on the Settings page with a progress bar. The app then verifies the file (size, SHA-256, version information), replaces itself and restarts; if any step fails, the old version is put back.

## FAQ

<details>
<summary><b>Do I need to keep HONOR PC Manager?</b></summary>
<br>

No. Uninstalling its main program and background services is recommended; keep only the HONOR drivers. Running both makes them fight over the same hardware controls, so function keys may stop working or key lights may show the wrong state. After uninstalling, only switching HUNTER mode still needs PC Manager.

If you do not want to uninstall it yet, try **HONOR services → Disable HONOR services** in the tray menu first.

Before disabling or uninstalling it, switch PC Manager back to normal mode; the next question explains why.
</details>

<details>
<summary><b>The battery drains faster after PC Manager is disabled</b></summary>
<br>

PC Manager ties its performance modes to Windows power plans: normal mode uses Balanced, performance mode uses a plan it creates called Honor Performance, and it switches back to Balanced when you unplug. Once PC Manager is disabled or uninstalled, the power plan stays on whichever one it set last, even after a restart. If that was performance mode, the laptop keeps running on the performance plan on battery as well.

This app's performance mode switch only changes the mode in the BIOS, not the Windows power plan. To go back to Balanced, run:

```powershell
powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e
```

or choose Balanced in Control Panel → Power Options.
</details>

<details>
<summary><b>Some menu items are missing</b></summary>
<br>

Your model does not support those features, so the app hides them. The charge limit, keyboard backlight and high performance mode are the exception: they are shown on every model, and on a model that does not support them the setting fails with the reason in the log.
</details>

<details>
<summary><b>A setting does not take effect</b></summary>
<br>

Look at the log `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log` (you can also open it from the Settings page). Operations the hardware refused are written there with their error codes. If you moved the exe, the next change shows a UAC prompt once more; that is expected.
</details>

<details>
<summary><b>Exporting the battery report says the Diagnostic Policy Service is disabled</b></summary>
<br>

The Windows battery report needs the **Diagnostic Policy Service** to be running. Some system tuning tools disable it, and then the export fails.

Click **Enable DPS and retry** under the export button on the battery page. After you confirm, the app turns on only this one service and exports again. You can also do it by hand: open `services.msc` as administrator, find **Diagnostic Policy Service**, set its startup type to Automatic and start it.
</details>

<details>
<summary><b>A function key does nothing</b></summary>
<br>

First make sure HONOR PC Manager is uninstalled or its services are disabled. If the key still does nothing, the log has a line `Unhandled HONOR WMI event 0x…`. Please [open an issue](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues) with that line and your laptop model.
</details>

<details>
<summary><b>F8 says the camera is off, but the camera still works</b></summary>
<br>

The camera on your model may not support this way of turning it off. Please open an issue with your laptop model and the camera's device ID from Device Manager.
</details>

<details>
<summary><b>Corner presses or the two-finger swipe do not open the panel</b></summary>
<br>

These gestures need the HONOR PC Manager services to be stopped, otherwise PC Manager reacts to them as well. Uninstall PC Manager, or disable the HONOR services from the tray menu.
</details>

<details>
<summary><b>The driver list is empty</b></summary>
<br>

Check whether a firewall blocks `hihonorcloud.com`, `hihonorcdn.com`, `hihonor.com` and `honor.com`. Note that the app does not use the system proxy.
</details>

## Uninstall

1. If you want the battery to charge to 100% again, set **Charge limit** to **Off** first. The limit is stored in the hardware and is not undone by deleting the app.
2. Open **Settings → Uninstall** in the control panel and click **Clean up and exit**. The app removes the scheduled task, the autostart entry and the saved settings, then closes.
3. Delete the exe file.

The cleanup removes only what the app registered itself (the scheduled task, autostart entry, settings, local data, stored touchscreen controller record, and the current user's ACPI-WMI / camera switch permissions) and changes no hardware setting. For scripted setups, an administrator command prompt can remove the scheduled task and permission grants with `HonorMagicBookHelper.exe --uninstall-privileged-tasks`.

## Known limitations

- **Very few models have been tested.** Only the HONOR MagicBook Pro 14 2026 (`ZQC-P`, BIOS 1.12) has been tested in full. Which features work on other models depends on their BIOS. Most unsupported features are hidden, but the charge limit, keyboard backlight and high performance mode are always shown, and the BIOS rejects them on a model that does not support them.
- **HUNTER mode can only be switched in HONOR PC Manager.** On the MagicBook Pro 16 HUNTER, the app's performance mode switch is unavailable while HUNTER is on.
- **Disabling or uninstalling PC Manager stops the software side of TurboX.** HONOR's TurboX spans two layers: the lower BIOS/EC thermal-power baseline and Intel IPF/DTT dynamic tuning stack keep running after PC Manager is disabled, while PC Manager's upper-layer background plugins—per-scenario PL1/PL2 and DTT policy tuning, background process throttling/suspension/EcoQoS, video-conference camera frame-rate reduction, and browser power policies—all stop (the accompanying kernel drivers remain loaded but idle passively). Actual battery-life impact depends on background workload and usage and has not been benchmarked across scenarios.
- **Corner presses and the two-finger swipe to open the panel** need the HONOR PC Manager services to be stopped.
- **Eye comfort has no effect with HDR or Windows automatic colour management on.** The page shows the actual state.
- **E-book mode, comfort display and the colour modes need Intel graphics.** Only one of e-book mode and comfort display can be on. The colour modes use the factory calibration files installed by HONOR PC Manager. A mode without its file is computed from the screen's ICC profile, so its colours are only approximate; a mode with neither is not shown, and with none at all the colour modes are hidden.
- **Switching the colour profile in Windows Settings does not change the picture.** Switch colour modes on the Display & colour page.
- **PC Manager's screen care and AI defocus eye protection are not provided.** The first is not shown by PC Manager itself on the tested model; the second needs a full-screen process running all the time, which does not fit an app that keeps nothing running in the background.
- **Speaker profiles may require restarting playback in some players to take effect.** Microphone pickup modes require Realtek's audio service support and are hidden on unsupported models.
- **Windows key lock does not intercept elevated foreground windows.** The low-level keyboard hook runs in the unprivileged tray process (with no kernel driver or resident elevated service), so Windows bypasses it while Task Manager or an elevated window has focus; additionally, `Fn + Win` emits no separate firmware event, so the built-in toggle uses `Ctrl + Win`.
- **Notification cards switch to a lightweight translucent style in exclusive-fullscreen games.** On the normal desktop and in borderless fullscreen they use the Windows 11 Acrylic flyout; when an exclusive-fullscreen game or a temporary display resolution switch is detected, they switch to a plain click-through, non-activating `UpdateLayeredWindow` popup without Acrylic blur or window frames (matching HONOR's own OSD window profile). Exact in-game compositing still depends on the game's display mode.

## Advanced

### Where data is stored

| What | Where |
| --- | --- |
| Settings | `HKCU\Software\HonorMagicBookHelper` |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorMagicBookHelper` |
| Camera switch state & permission grant | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings` (including `CameraStatus`) |
| Direct hotkey WMI permission grant | `HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security\abbc0f5b-8ea1-11d1-a000-c90629100000` |
| Stored touchscreen controller ID | `HKLM\SOFTWARE\HonorMagicBookHelper` (`TouchscreenControllerId`) |
| Log (up to 1 MB, three old logs kept) | `%LocalAppData%\HonorMagicBookHelper\HonorMagicBookHelper.log` |
| Battery report (the Windows report from **Export report** on the battery page, overwritten each time) | `%LocalAppData%\HonorMagicBookHelper\battery-report.html` |
| Hardware self-test report (sanitized hardware capability summary from Settings) | `%LocalAppData%\HonorMagicBookHelper\hardware-self-test.txt` |
| Colour pipeline recovery markers & backup | `%LocalAppData%\HonorMagicBookHelper\` (`pixel-transformation.bin`, `onedlut-active.flag`, `icc-profile.txt`) |
| Driver transfer result & staging files | `%ProgramData%\HonorMagicBookHelper\driver-transfer.json`, `%Temp%\HonorMagicBookHelper\` |
| Temporary downloads (cleaned up automatically) | `%LocalAppData%\HonorMagicBookHelper\DriverUpdates`, `…\AppUpdates` |
| Scheduled task | Task Scheduler → `Honor MagicBook Helper Privileged Hardware` |

The charge limit, backlight timeout and F1–F12 hotkey mode live in the laptop's hardware; the app also keeps your chosen preferences in `HKCU\Software\HonorMagicBookHelper` so it can restore them after wake-up if firmware resets them.

### Command-line arguments

You do not need these for everyday use. They are mainly for scripted deployment and for the app's own internal calls.

<details>
<summary>Show</summary>

| Argument | Purpose |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | Sets the charge limit |
| `--set-battery-thresholds <start,end>` | Sets any charge range, such as `40,80` |
| `--set-keyboard-backlight <Off\|Low\|High>` | Sets the backlight level |
| `--set-keyboard-backlight-timeout <seconds>` | Sets the backlight timeout (0 means always on) |
| `--set-fn-lock <Multimedia\|FunctionKeys>` | Switches F1–F12 hotkey mode (press F1–F12 / press Fn + F1–F12) |
| `--set-power-unlock <true\|false>` | Turns performance mode on or off |
| `--set-camera-off <true\|false>` | Turns the camera off or on |
| `--set-touchscreen-off <true\|false>` | Turns the touchscreen off or on |
| `--install-privileged-tasks` | Only creates the scheduled task, changes no settings |
| `--uninstall-privileged-tasks` | Removes the scheduled task (needs administrator rights) |
| `--export-drivers <archive.zip>` | Exports third-party drivers (needs administrator rights) |
| `--import-drivers <archive.zip\|folder\|file.inf>` | Imports and installs drivers |

The `--set-*` arguments need administrator rights and create the scheduled task on the way. The rest (`--set-honor-services`, `--set-honor-security-sdk`, `--set-audio-profile`, `--apply-*`, `--grant-*`, `--read-sensors`, `--write-battery-report`, `--enable-diagnostic-policy`, `--remove-privileged-task`, `--run-pending-hardware-command`, `--restart-after`) are for the app's internal use.

Exit codes: `0` success, `1` failure, `2` the argument could not be parsed.

</details>

## Developers

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). In the repository root, run:

```powershell
.\build.ps1
```

The output is `dist\HonorMagicBookHelper.exe`.

- Code conventions, architecture rules and the commit workflow: [`AGENTS.md`](AGENTS.md) (in Chinese).
- Control panel implementation log, appended by the AI coding agent after each change as its own working memory rather than a pre-written spec: [`docs/control-panel-design.md`](docs/control-panel-design.md) (in Chinese).
- Version history: [`RELEASE_NOTES.md`](RELEASE_NOTES.md).

## License

This repository is licensed under the [MIT License](LICENSE). It is based on [Wintego/Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper), which is also under the [MIT License](https://github.com/Wintego/Honor-PC-Helper?tab=MIT-1-ov-file); the upstream copyright and permission notice are preserved in [LICENSE](LICENSE).

## Acknowledgements

This project is based on Wintego's [Honor-PC-Helper](https://github.com/Wintego/Honor-PC-Helper). The initial hardware interface, privileged scheduled task, tray app, function keys, driver updates and self-updater come from upstream; the control panel, eye care and color modes, audio profiles, customizable function-key actions and other additions were built here. The two projects have since evolved independently.

This repository does not accept donations. If this tool let you uninstall HONOR PC Manager, please support the original author:

[![Support the original author on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

This project is not affiliated with, endorsed or supported by HONOR. HONOR and MagicBook are trademarks of their respective owners.
