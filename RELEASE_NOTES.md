## Honor MagicBook Helper 3.4.0

Added:

- Refresh hardware evidence through the tray for self-test and report cache age, control visibility and the Windows ICC directory source.
- Identify additional touchpad candidates in self-test using HID descriptors without enabling writes to unknown devices.
- Added optional one-time serial lookup beside Back up. The verification dialog opens immediately and can be cancelled while loading. Each lookup keeps its own HONOR session and distinguishes expired codes from missing or ambiguous product results. Configuration checks stay local and BIOS safeguards still apply.

Changed:

- Check charge limits, keyboard lighting and its timeout independently. Keep recovery controls and saved shortcuts when firmware reads fail.
- Show the matched HONOR catalog model and distinguish standard checks from successful serial matches. Report invalid links separately from server failures and rejected requests.
- Open validated HONOR driver and BIOS links in the default browser after a version click, with confirmation for BIOS. Skip bulk link probes. The browser handles redirects and downloads, so the app no longer checks the saved package hash or signature. App updates retain SHA-256 verification.

Fixed:

- Resolve the system ICC directory for profile detection and calibration recovery on non-default Windows installations.
- Withhold BIOS downloads when the board cannot be verified or the package names a conflicting board. Keep ordinary driver results available.

- Prevented a second hardware write through UAC when Task Scheduler loses the launch response.
- Corrected stale performance readings after mode changes and kept charge thresholds from the same sensor reading.
- Prevented tray exit, updates and uninstall cleanup from interrupting driver backups and restores.
- Reconciled late performance writes after suspend, preserved the previous Windows power mode across duplicate events and surfaced overlay failures.
- Prevented delayed unplug checks from suppressing a new charger alert.
- Used the current charge limit for temporary full charging and rejected malformed combined settings.
- Kept scheduled backlight writes separate from manual preferences, restored failed schedule edits and serialized manual changes with timer and wake recovery.
- Preserved ICC, LUT and AMD white point backups across recovery failures, reported partial multi-display writes and retried pending gamma restoration.
- Kept eye comfort scheduling active after temperature edits and protected manual brightness changes when natural light pauses or stops.
- Restored manual refresh rate changes with automatic switching off, reconciled power and display changes and reapplied colour after mode switches.
- Kept external brightness in sync with confirmed internal steps, protected pending DDC writes and exposed gesture tiles on supported non-pressure touchpads.
- Reconciled late microphone, DTS and call noise results, retried transient backend failures and reported incomplete Elevoc endpoint queries.
- Rolled back partial Senary and ForteMedia microphone writes when later operations failed.
- Protected sensor snapshots from competing firmware updates and retried failed event reads.
- Bounded audio diagnostics, kept cached evidence when BIOS access failed and displayed reports that finished after 30 seconds.
- Kept update metadata current across concurrent checks, fixed IPv6 proxy detection and pruned old protected backups on the next elevated update.
- Retried incomplete driver catalogues and avoided reporting missing packages as current or background transfers as failed.
- Serialized touchpad changes with bounded wake retries, rebuilt missing controls after detection and separated preference errors from firmware failures.
- Preserved keyboard preferences on hook failures, ordered camera feedback and kept timed wake requests intact when Windows rejected a change.
- Rechecked service status after waiting and preserved per-account ACPI grant records during cleanup.
- Fixed notification fallback, panel position and animation changes, hidden layout, link alignment, lid-control visibility and wallpaper slideshow notices.
- Refreshed audio tiles and microphone callbacks, retried unavailable panel colour data, ignored external HDR for internal-panel checks and serialized log rotation.
- Recovered truncated legacy LUT backups, made ICC backups atomic, restored previous 1D LUTs on rejected writes and kept Gamma/ADL restore failures retryable.
- Hardened follow-up state reconciliation: guarded performance rollbacks and snapshots, backlight schedule retries and manual overrides, keep-awake unplug handling, audio completion timeouts, bounded self-test probes, update-check text, protected backup cleanup and log rotation across integrity levels.

## Honor MagicBook Helper 3.3.0

Added:

- Added **Local driver backup** (`Back up` / `Restore`) directly inside **Settings → Drivers and BIOS** with live backup progress (count, current INF package, and determinate percentage bar). Back up now offers both a `.zip` archive (`Fastest` compression with live file progress) and a new backup subfolder; Restore supports `.zip` archives, single `.inf` files, and driver folders.
- Added a unified read/write hardware capability snapshot (separate from the legacy 16-field sensor snapshot) that tracks model/BIOS fingerprint invalidation, requires matching fresh sensor and capability timestamps for automatic high performance activation, allows exit on unplug, low battery or suspend using the last valid capability record, keeps transient failures retryable, and separates BIOS `0x0E04` reads from `0x0F04` writes.
- Added event-driven magnetic camera notifications (connected, lens orientation, privacy-off reminder, and confirmed storage) by correlating recent WMI events with the same camera interface without opening the camera or altering privacy settings.
- Added internal-panel EDID chromaticity with checksum and coordinate validation as a fallback (marked approximate) when factory calibration tables and `HonorNative.icc` are absent, keeping BIOS ICC restore available.
- Added 2026 33-byte touchpad support (`VID_347D:7853`, e.g. `ACPI\BLTP785`) using `HidD_SetOutputReport` for edge/corner gestures while keeping `WriteFile`, press sensitivity, and vibration strength limited to 9-byte force pads.

Changed:

- Unified driver backup and restore state in `DriverTransferService` across the Settings page and the Drivers and BIOS window, renamed Export/Import to Back up/Restore in both places, aligned the Drivers, Self-test, and About cards into matching full-width 3-column action rows, and kept active transfers running when the panel is hidden, rebuilt, or the driver window is closed.
- Zip backups now enforce the same entry count and size limits as restore (guiding oversized sets to folder backup) and require a `.zip` extension in the save picker; backups use phased timeouts (1 m enumerate / 10 m `pnputil` / 15 m write / 28 m soft wait) and continue tracking in the background until completion.
- After a restore, the driver window refreshes installed versions and keeps any restart reminder even if a download or another backup finishes later. Older scans cannot overwrite the refreshed list. Automatic update checks leave the latest transfer result visible until the next manual refresh, download, or transfer.
- Restore results report how many driver packages were processed. Packing and folder copying now start at 90% progress.
- Expanded the hardware compatibility self-test report to six statuses (`Supported`, `Unsupported`, `NotPresent`, `Unavailable`, `Unverified`, `Attention`), adding capability snapshots, offline driver catalog match basis, ambient light sensor presence, observed diagnostic WMI events, read-only `27C6:01E0` touchpad candidate reporting, redacted EDID chromaticity checks, and audio component hints. Missing optional hardware such as external monitors no longer counts as a failure.
- BIOS high performance writes (`0x0F04`) are enabled by default across all HONOR models instead of a model whitelist, with on-demand refresh of stale or mismatched snapshots before automatic activation, retries across manual Windows power mode switches and UAC fallback when scheduled tasks are unavailable after a transient read failure, strict `HUNTER`/20% battery checks before probing or applying `BestPerformance`, hiding the entry if the current firmware explicitly rejects `0x0E04`/`0x0F04`, keeping `HUNTER` read-only, and applying the requested Windows power mode independently when conditions still permit it, even on the first explicit BIOS refusal through the scheduled task or UAC. The panel reports when only the Windows mode was applied.
- Post-wake recovery now skips redundant backlight writes when mode and clamped timeout already match, rearms the schedule timer and restores the automatic Windows power mode without further hardware writes when a silent task may have taken a command but its result is unknown, cancels cleanly on Suspend/consecutive Resume/Dispose, retries delayed touchpad HID detection, and reapplies EyeCare LUT/gamma after resume refresh-rate switches.
- Offline audio diagnostics inside the self-test report now classify Awinic, Histen, Nahimic, DTS, ForteMedia, Senary, and Elevoc across hardware, component, service, registry, and live interface evidence. Registry controls require a valid value and a matching component.

Fixed:

- Driver catalog matching excludes numeric GPU, display and PCI specifications from board matches and no longer misreads `MRA-XXX` placeholders as verified series templates, rejects sibling board-code mismatches behind shared marketing names (such as `MRA-W5651` vs `MRA-W56510`), rejects conflicting CPU models and marketing-only placeholder matches, and isolates Intel, AMD, and Snapdragon platforms as well as conflicting model years without relaxing `MRA` prefix matching. `BRN-H56` / `BRN-H76` matching remains unchanged.
- Natural light now validates brightness readability, the 53–92% range, battery saver, and AC/60%+ power conditions when enabled interactively, rolling back to off with the real reason instead of reporting applied. Startup and resume keep retrying without erasing saved preferences.
- Keyboard backlight schedule level now preserves and honors **Off** alongside Weak/Strong in both the Keyboard page and the tray submenu instead of normalizing it to Weak.

## Honor MagicBook Helper 3.2.5

Added:

- Hardware self-test reports now include a sanitized CPU summary and a driver catalog hint to help diagnose model matching issues.

Fixed:

- Driver checks on the MagicBook X 16 2024 (BRN-H56, Ryzen 5) now use the processor family and tier to match the correct catalog when the firmware reports BRN-HXXB. This keeps Ryzen 5 and Ryzen 7 packages separate. See [#3](https://github.com/rd-zzzz/Honor-MagicBook-Helper/issues/3).
- Driver checks now distinguish an unmatched model or a rejected request from a server timeout.
- AMD chipset components and HONOR camera drivers are checked separately. Camera updates now account for the installed driver branch and release date.
- High performance mode no longer reports a failure when the active Windows power plan, such as HONOR Performance, does not support Windows power mode adjustments.
- Switching control panel pages no longer causes the scrollbar to flash.

## Honor MagicBook Helper 3.2.0

Added:

- **Customisable Quick access tiles** on the Overview page. Choose up to eight shortcuts (including Windows light/dark mode, microphone mute, camera switch, Windows power mode and one-time 100% charge; six low-frequency settings were removed from the add menu while keeping existing configs readable), drag to reorder them or use the tile menu to move, replace or remove them. Edit mode also lets you remove unavailable shortcuts that still count towards the limit. Press Esc to finish editing.
- **Call noise reduction** for supported speakers and headphones. Reduce background noise from the other caller using the Audio page, tray menu or a shortcut tile. The app remembers your choice and retries if you switch outputs during detection or setup. Senary Elevoc support still needs testing on compatible hardware.

Changed:

- Click a tile to change its setting or use the arrow to open the full settings page. The high performance tile checks power conditions before switching modes. Cycling refresh rates leaves your saved AC and battery rules intact.
- Overview now uses W for power and RPM for fan speed in all languages.
- The sidebar indicator glides between pages with a short stretch as the icons and backgrounds fade. Pages open immediately, and the sidebar follows the Windows animation setting.
- Control-panel cards now use 8 pt rounded corners, and compact/standard vertical density adapts automatically to floating vs docked heights. Each page title now sits in the fixed top-right bar aligned with the centre of the first sidebar icon while pin, close, and update controls stay anchored at the top-right corner clear of the scrollbar.
- Overview quick-access tiles now adapt across 1–4 columns based on window width and tile count (defaulting to six default slots—Battery, Performance mode, Refresh rate, Eye comfort, Keyboard backlight, and Windows theme—3×2 on the default floating window and 2×3 when docked), render as `6 pt` rounded sub-tiles inside the outer card with uniform padding, a slimmer Edit/Done header button, active accent icons (including live microphone/camera state glyphs), and subtle hover chips on jump buttons, show semantic indicators (a rounded range bar with haloed marker for battery, cumulative short level bars, capsule mode dots, and read-only mini switches for toggles), surface inline busy/applied/outcome feedback in each tile's subtitle without shifting the layout, and gain drag handles, left/right insertion lines, and brief drop highlights in edit mode.
- Disabled schedule parameters on the Keyboard and Eye comfort pages and the full-screen skip rule on Display auto-switching now collapse immediately instead of holding dimmed space, while manual refresh-rate rows stay visible.

Fixed:

- **Overview shortcut tiles**: clicking a tile whose current state is unknown (battery mode, backlight level or Fn lock) now reports the unreadable state instead of writing a default mode; call-noise and microphone-scene tiles no longer write from a stale cache or lose a confirmed write to an older background read; microphone/camera state changes re-read the live state instead of trusting out-of-order event payloads; and tile feedback timers no longer spin at 16 ms while hidden or when Windows animations are disabled.
- **Backlight schedule**: failed or cancelled switches discard queued changes, restore the previous setting and bring the timer back in sync. Parameter controls revert while another schedule change is in flight. A confirmed backlight change stays applied if saving the cached level fails.
- **Control panel**: fixed the page title line height on monitors with a different DPI from the primary display, restored navigation after a page fails to build, kept failure text visible while editing tiles, and prevented post-apply preference or notification errors from being reported as hardware failures.
- **Call noise reduction**: the shortcut and tray menu wait up to five seconds for a live state before toggling. A failed or timed-out read prevents a write. Output changes share one follow-up read while the driver is still busy.
- **Microphone mute**: rapid state changes share one follow-up read, keeping the shortcut up to date without piling up audio reads.
- **Touchscreen shortcut**: removing and adding the shortcut again requires a fresh state read before it can toggle the device.
- **High performance mode**: an unconfirmed rollback keeps the previous Windows power mode available for recovery. Automatic switches preserve the manual preference when Windows prompts for elevation.

## Honor MagicBook Helper 3.1.55

Fixed:

- Fixed **Nahimic speaker sound presets** not taking effect on active audio streams when the Nahimic app UI was closed. `NahimicAudio.Write` now calls `NahimicAPO4API.dll`'s `NSControl` dual COM interface (`Initialize` → `GetProfile` → `OpenDefaultApplication` → `SetProfile`) inside the existing privileged write path so all active `Streams\*` entries receive the profile's `kSet_*` DSP parameters immediately, keeping the direct registry + `ApplicationChanged` write as a fallback if COM is unavailable or readback mismatches. Verified live on `ZQC-P` with `Nahimic3` closed (active streams updated from 3–4 metadata entries to 142–143 populated DSP parameters).
- **Privileged execution, ACLs, WMI, and service control**: hardened privileged task metadata inspection (fail-closed on COM errors, SID-based principal matching), slot locking, unconfirmed/timeout handling, and `HonorAcpiDirect` grant cooldown/SID tracking; aligned `STOP_PENDING` settling and fallback PID identity checks in `HonorServicesController`; added WMI connection timeouts, initial event-subscription backoff retries, monotonic keep-awake timing, and safer disposal across watchers and RPC clients.
- **Audio & microphone backends**: bounded RPC timeouts and tracked in-flight DTS:X Ultra writes across UI timeouts/busy/elevation paths; guarded microphone probe generations and prevented self-test re-probes from downgrading higher-priority cached backends; rolled back HONOR Histen writes when paired Awinic writes fail; and refreshed panel navigation cleanly when background audio probing completes.
- **Eye care, colour pipeline, and display**: verified restore readback and rolled back partial gamma / Intel 1D & 3D LUT / ICC writes while keeping pending backups on failure; prevented duplicate AMD ADL backup aliasing and separated uncached self-test probes; kept dirty eye-care temperature changes across in-flight enablement; raised schedule boundary events outside locks with real schedule status outcomes; serialized refresh-rate switches, applied auto refresh rate only on power-line transitions, routed `Fn+R` through the service, preserved optimistic external DDC/CI brightness across concurrent probes, and used the interactive argument for BIOS colour profile UAC fallback.
- **Battery, power, keyboard, and touchpad state machines**: separated CLI preference persistence from `--apply-*` paths; guarded battery and power-mode preferences with generation checks and rollbacks; preserved manual backlight overrides and suspend settle windows; aligned one-time full-charge tray tooltip with restore timing; kept Win-key Down/Up paired across lock-mode changes; hardened mic mute, touchscreen, and cold-plugged I2C touchpad discovery; and guarded camera switch writes against missing `ASvidDMFT` keys.
- **Self-update, driver transfer, and uninstall cleanup**: validated driver catalog coverage (skipping catalog-only placeholders and propagating partial support-site failures), saved downloads atomically, evaluated proxy bypass per redirect hop (including `*` wildcard overrides), restored orphaned `.old` backups before deleting, hardened elevated archive extraction/ACLs/reparse checks and cross-process locking, and guarded uninstall cleanup against active work (deferring unelevated task-query errors to UAC).
- **Control panel UI & diagnostics**: expired stale overview readings and re-read on return; preserved panel screen, page, and slide drain callbacks across rebuilds; fixed popup DPI font scaling, `NoPrefix` measurement, overlay recovery, contrast/focus/accessibility issues, and log rotation rollback; hardened battery report output paths, resolved `powercfg.exe`/`sc.exe` from `SystemDirectory`, raised the DPS repair timeout to 120 s, and cleaned up `.tmp` files on atomic self-test report failures.

Changed:

- Expanded `verify.ps1` regression coverage to 40 verification suites (including Batches 1–8, `PostAuditReviewFixes`, and `NahimicAudio.WriteCore`).
- Excluded `media_work/**` from builds and verification, tightened the release version regex in CI, and aligned `AGENTS.md`, READMEs, and `docs/control-panel-design.md` with the audit fixes.

## Honor MagicBook Helper 3.1.0

Added:

- Added a **Left** (`靠左滑出` / `Слева`) panel placement option alongside **Centered** and **Floating** in **Settings → Window**. It reuses the docked slide-in/slide-out behavior and size, anchored to the bottom-left corner of the working area with matching 12 pt bottom and left gaps like the Windows 11 Start menu.

Fixed:

- Fixed **Re-enable** getting permanently stuck on **HONOR services** and **QiAnXin protection** after upgrading from older builds that saved `HonorServiceStartState` without writing the newer `HonorCoreServicesDisabled` / `HonorSecurityServicesDisabled` markers. Legacy saved records are now migrated whenever every installed runnable service (excluding orphaned entries whose binary is missing) is currently disabled, and explicitly clicking **Re-enable** on a group where every runnable service is disabled with no helper ownership record now restores them (preferring any saved non-disabled start type, otherwise `Automatic`) instead of leaving them disabled and wiping their saved records.
- Skipped the 10-second `WaitForComponentProcesses()` delay when re-enabling restored zero services.

## Honor MagicBook Helper 3.0.0

Added:

- Added read-only probe `0x00001902` (`Charger contract port 1 mV alt`) to the hardware compatibility self-test report, and confirmed live on `ZQC-P` that touchpad gesture capability queries use `0E F0 00` (returning `0E F0 78 80 15 08 00 00 00`), not `0E 0E 00`.
- Extended the hardware compatibility self-test report with 10 additional read-only WMI diagnostic probes (`0x1B06`, `0x3406`, `0x3F06`, `0x1007`, `0x0B03`, `0x0C02`, `0x0D02`, `0x1704`, `0x1204`, `0x2606`), 2 read-only SmartCharge probes (`0x1403`, `0x1603`), and 13 raw `0x0202` thermal zone probes (`0x01`/`0x02`/`0x05`/`0x06`/`0x07`/`0x08`/`0x0B`/`0x0E`/`0x0F`/`0x15`/`0x16`/`0x1A`/`0x2B`), while deliberately excluding conflicting `0x1303` and unverified `0x0E06`.
- Added one-time, log-only semantic labels in `PowerModeEventService` for 16 additional `OemWMIEvent` codes (`0x297`–`0x29F` battery/power abnormalities, `0x2A9`/`0x2AA` heat protection transitions, `0x2E9` policy notice, and `0x279`–`0x27C` HDMI/MUX notifications), keeping them out of the self-test's unknown-code list without raising alerts or binding actions.
- Added HONOR Histen dual-mode speaker classification (`8` = Stereo, `11` = Spatial) and 3.5 mm headphone `HonorHpAPO\HonorAlgoMode` probing/remapping (`10`–`13` → `1`–`4`, `5` = Spatial) to `SpeakerEffectController` and the hardware compatibility self-test report (preserving the existing 5-preset mapping). The self-test now probes speaker and microphone backends synchronously once and reuses that result for both availability classification and diagnostics, with the microphone probe bypassing its failure cooldown.
- Added DTS:X Ultra (`DtsApo4Service`, `DtsApoControllerRpcEndpoint`, UUID `ebfbd919-9b6f-4f03-a7a7-b6357f2f2d7c` v1.10, `Proc 0/1/3/4`) as the 4th speaker backend in `SpeakerEffectController`, running in user mode via `LocalRpcClient` (escalating only on access denied and never restarting `DtsApo4Service`). Availability is warmed up in the background (with 60-second transient-failure retry and bounded stalled-probe guard): service absent is cached permanently, a stopped/non-running service clears availability and the cached profile, mode 0–8 is supported (`9+` treated as not ready), RPC access denied becomes a needs-elevation available state so the speaker card/menu still appear and writes escalate, transient failures preserve the last confirmed availability/profile, and probe generations drop stale background results. `AudioMenu` uses cached mode reads refreshed asynchronously, elevated writes record the confirmed profile before refreshing the cache, and a profile generation guards concurrent Read/Write so a stale read cannot overwrite a new write. DTS reads and foreground writes are single-flight, and writes are awaited with a 5-second UI timeout mapped to failure (the native ncalrpc call itself cannot be cancelled; overlapping clicks return busy/skip until the in-flight call exits), with `AudioPage` busy state released in `finally`. Pending live verification on a DTS device.
- Added standalone AMD ADL white-point eye-care backend (`AmdAdlWhitePoint`, `atiadlxx.dll`/`atiadlxy.dll`, `ADL_Display_Gamut_Caps/Get/Set`, 44-byte `ADLGamutData`) wired into `EyeCareService` between Intel 1D LUT B and the GDI GammaRamp fallback, with verified `ADLDisplayInfo` (`+0x08`) and `ADLGamutReference` (`0` = destination, `1` = source) offsets, driver readback verification (white-point tolerance and restoration of the saved original on mismatch), crash-safe original white-point backup under `%LocalAppData%\HonorMagicBookHelper` (atomic file persisted before `GamutSet`, loaded and restored at startup even when eye care is off, reused when updating temperature on a matched display while restoring/pruning only leftover or non-target backups before `Apply`, matched by display identity across renumbering, with conflicting same-index backups skipped instead of reused, duplicate-identity displays keeping separate per-display backups, and stale entries pruned only after complete display enumeration with reliable identities), restore return-value checks on backend-switch (including pending backups left by a failed startup restore)/HDR/disable/exit paths (including HDR restore failures) with state flags requiring a confirmed apply before reuse, structured probe failures (missing DLL/exports permanent, init failures transient), non-mutating self-test diagnostics, and distinct HDR/unsupported/no-display/driver-failure/restore-failure messages. Pending live verification on AMD Ryzen hardware.
- Handled touchpad `0E 04 01/02` (host-side right-edge volume swipe via standard Windows volume keys, guarded by the volume gesture switch) and quieted periodic `0E 0E xx` firmware telemetry reports to a single log line per run instead of hourly unhandled-report entries. Repeat suppression is tracked per report type, so an interleaved volume or Control Center report cannot let a duplicate brightness report through.
- Integrated runtime touchpad gesture capability detection (`0E F0 00` sent after queuing the `COL07` overlapped read): decoded 13-item capability bitmaps are logged, included in the self-test `caps=` summary, and used to hide unsupported edge/corner gesture toggles in both the control panel and tray menu while defaulting to showing all toggles if firmware does not reply. Implausible replies (a 3-byte query echo or an all-zero bitmap) are treated as unknown instead of hiding every toggle, replies from replaced readers or from before a device cache invalidation are rejected, clearing the bitmap on a HID device change refreshes an open Touchpad page, and control panel gesture toggles are rebuilt when a late capability reply arrives. Unsupported gestures are also skipped when reapplying or persisting settings and by the runtime report handlers; all four gestures require both the stored switch and the capability bitmap at runtime. The capability query is retried up to two times when firmware does not answer (for example while the screen is locked) and once more after resume while the bitmap is still unknown.

Fixed:

- Fixed the **CPU energy meter (RAPL/PDH)** wattage format string in the hardware compatibility self-test report (`0.1` printed a literal `1` instead of a decimal digit, turning values such as `3 W` and `27 W` into `31 W` and `271 W`), and switched both wattage lines in the report to invariant `0.0 W` formatting.
- Fixed several small protocol discrepancies found by clean-room reverse-engineering verification: `ReadChargerWatts` now checks the `0x3C06` 200 W gaming-adapter flag first and falls back to `0x00001902` (`HardwareSdk.dll::HotInterface::GetVoltageUSB1`) for port 1 voltage when `0x00010902` is unavailable; `ReadTemperature` honors the BIOS sign byte (`out[1] == 1`) for negative temperatures; `BiosColorCalibration.MaxDataBlocks` matches firmware/official bounds (`127` / `0x7F`, fixing the `BuildReadBlockRequest` off-by-one); removed the unused `chargerW=` line from the cached self-test snapshot summary (the field is kept only for 15-field legacy snapshot parsing); and `HonorMagicBookHelper.csproj` / `verify.ps1` exclude `reverse_work/**` so local reverse-engineering artifacts never break builds or regression checks.
- Moved initial microphone backend probing off the UI thread (`MicrophoneSceneController.IsAvailableCached` + startup single-flight warmup) so a stalled `ncalrpc` service (`ElevocRpcEndpoint` / `FMAPOService`) cannot freeze tray menu or control panel construction; added `BackendResolved` refresh so an already-open control panel adds the **Audio** entry or microphone card when probing finishes (preserving the current page and deferring during slides), moved probing outside the cache lock with bounded stalled-probe retries, and logged partial multi-endpoint write failures in `SenaryElevocRpc` and `SenaryPropertyStore` (including mid-write access-denied returns).
- Fixed `BiosColorCalibration.WriteAtomicallyWithVerify` backup and new-file cleanup: readback exceptions and checksum mismatches now roll back from `.bak` (keeping `.bak` on disk if rollback fails) and remove a newly created target file if verification fails when no prior profile existed; rollback is armed before `File.Replace` so a partial replace failure that already moved the original to `.bak` restores it and cleans up the temporary file.
- `OemWMIEvent` `0x2A8` no longer blindly latches `HunterModeActive = true` or downgrades the Windows power mode (PC Manager's `HSPPPlugin` shares `0x2A8` with `0x2A1` as a general power-status callback): it now triggers a silent BIOS `0x0E04` readback so real HUNTER models still sync while non-HUNTER models cannot be falsely locked out of performance mode. The readback now goes through the shared five-second sensor throttle as a pending, coalesced refresh instead of forcing a privileged read for every event window, and is skipped while privileged tasks are unavailable.
- Keyboard backlight auto-off timeout is now read back from BIOS (`0x1206`, little-endian `uint16` seconds in `out[1..2]`) into the sensor snapshot and `DeviceState`, keeping the overview tile, keyboard page, tray menu, and startup restore in sync with external changes while remaining backwards-compatible with older snapshots and BIOSes without `0x1206`. Values above the page's 300-second offer are read and displayed as reported (only writes clamp to 300 s), any missing field in a legacy or transiently read cached snapshot (timeout, performance mode, Fn Lock, lid-open power-on, backlight mode, thresholds) no longer erases the fresh read during a keep write, keyboard page rollback uses the displayed state instead of the stored value, and the self-test cached snapshot summary includes the timeout (or `n/a`). Also added `0x1206` to the hardware self-test read-only probes.
- Touchpad corner press now follows HONOR PC Manager's close handling: with Edge, Chrome or GooBrowser in the foreground the top-right corner sends Ctrl+W (closes only the current tab) instead of `WM_CLOSE` (which closed the whole browser window); QQLive and QyClient get `SC_CLOSE`, other main windows stay on `WM_CLOSE`. Any physically held Shift or Alt key is released before injecting Ctrl+W (without pressing it back down afterward) so holding Shift cannot turn the corner press into Ctrl+Shift+W and close the whole browser window; a held Ctrl key keeps its logical state by injecting only W down/up, and while the Windows key is held Ctrl+W is skipped with a log line instead of becoming Win+Ctrl+W.
- `HardwareSensorController.ReadWord` (`0x0902`/`0x1902`/`0x100902`/`0x110902`) now checks the status byte (`out[0] == 0`) and honors the sign byte (`out[1] == 1`) via `ParseSignedWord`, and `ReadChargerWatts` ignores non-positive voltage or current readings so two negative values can never multiply into a positive wattage.
- Fan target speed (`02 08` bytes 3-4) now goes through the same torn-read plausibility filter as the actual speed, so an implausible target can no longer appear in the tray tooltip.
- Charge thresholds of `(0, 0)` (the transient pair written while turning the charge limit off) are no longer shown as whatever mode the registry remembers: `DeviceState` treats the pair as unknown, so the overview charge meter and tray tooltip no longer show a `0–0` range; the battery page says the mode could not be read instead of displaying a stored mode, the battery page rollback and tray charge-limit submenu checkmarks/one-time eligibility use the same normalized mode, and the low-power charger alert ceiling uses the normalized mode too (falling back to 100% when unknown).
- Microphone mute LED updates from the audio engine and the F7 key now re-read the actual mute state with an epoch snapshot, serialize hardware writes on a separate lock from the COM state lock, and serialize toggles with their notifications, so a stale notification cannot write the opposite LED state after a quick F7 toggle and a superseded toggle cannot show a stale card; slow BIOS writes cannot block exit or the audio-engine callback (refreshes run on a background task), while a second F7 toggle waits behind an in-flight LED write to keep toggles and notifications ordered.
- Re-enabling HONOR services now keeps a service that was already disabled before the helper ever disabled it disabled (it used to be switched to Automatic and started), including when the helper itself never disabled that group (core services and QiAnXin protection are tracked separately and marked only after disabling succeeds); kept services are reported as kept disabled instead of "not installed", and a service changed to a non-disabled state outside the helper after capture is left as it is and reported separately. Helper ownership is tracked per service for services whose non-disabled state the helper actually changed; a pre-disabled service outside that ownership is captured as disabled even when an older build left a stale saved non-disabled record, and restore trusts saved start states only for owned services. Legacy group-only markers migrate saved records only when every installed service in the group is currently disabled (a plausibly unfinished disable); otherwise the old saved values are treated as stale/user-disabled. Successful re-enables clear the group marker and remove saved start states for restored/skipped services (keeping failed entries for retry) so a later manual disable is respected, mixed restored/kept/external outcomes are appended to restoration and button status lines, and disabling QiAnXin protection that only ends leftover processes reports the ended processes instead of a failure.
- Uninstall cleanup only re-enables the touchscreen controller this app recorded, instead of any disabled touchscreen controller found in the device tree (which could re-enable a device the person disabled in Device Manager themselves).
- If the initial Windows-key hook cannot be installed, the Ctrl+Win toggle shortcut is switched off as well instead of being shown enabled but doing nothing.

## Honor MagicBook Helper 2.23.12

Added:

- **Touchpad dynamic VID/PID discovery**: reads `GoodixForcePad*` entries under `HKLM\SOFTWARE\HONOR\HWID` before falling back to the built-in `(0x27C6, 0x0F9A)` / `(0x35CC, 0x0104)` whitelist, keeping non-ForcePad touchpads untouched while supporting other ForcePad batches automatically.
- **ForteMedia microphone pickup backend**: added `ForteMediaRpc` (`FMAPOService`, dynamic `ncalrpc` endpoint resolved via `RpcEpResolveBinding`, `PKEY_AudioEndpoint_GUID`) as the 4th pickup backend after Realtek COM, Senary Elevoc RPC, and Senary `IPropertyStore`. Pending live verification on ForteMedia models.
- **HONOR Histen & Awinic speaker effect backends**: replaced direct `NahimicAudio` calls with `SpeakerEffectController` (`Nahimic` → `HONOR Histen` with paired `Awinic` sync → `Awinic` standalone), using the existing privileged `--set-audio-profile` task and readback verification. DTS:X Ultra (`DtsApo4Service`) remains deferred until its RPC layout is decoded or verified on real hardware. Pending live verification on Histen/Awinic models.
- **Hardware self-test & WMI buffer helper**: extended the self-test report with speaker backend diagnostics, ForteMedia probe summary, sanitized touchpad HWID discovery info, Intel 1D/3D LUT status, and read-only WMI probes for `CPU type (0x0C03)`, `CPU PL1 / arg1 (0x10C03)`, `ODVP5 (0x050E03)`, `Charger 200W flag (0x3C06)`, `BIOS switches (0x240105..0x270105)`, and `BIOS color calibration (0x2C06)` when directly accessible; added `HonorWmiSession.CallBuffer` for variable-size WMI requests such as 4128-byte calibration flash reads.
- **BIOS factory colour profile recovery**: when Intel 3D LUT is available but `HonorNative.icc` is missing (for example after a clean Windows reinstall), the **Eye comfort** page now offers an explicit **Restore from BIOS** card that reads the factory archive via `OemWMIMethod::OemWMIfunEx` (`0xBBAA2306`), extracts and validates `HonorNative.icc` from `xml\icc.zip`, writes it atomically with SHA-256 readback via the privileged task (`--apply-bios-color-profile`), and unlocks colour modes immediately without restarting. Byte-for-byte verified against `ZQC-P`'s installed `HonorNative.icc`.

Fixed:

- Extracted shared `LocalRpcClient` for `SenaryElevocRpc` and `ForteMediaRpc`, fixing `RpcBindingSetOption` to pass `RPC_C_OPT_CALL_TIMEOUT = 12` (previously `5`) and logging non-zero return codes instead of discarding them.

## Honor MagicBook Helper 2.23.11

Added:

- Added multi-backend microphone pickup support alongside Realtek COM (`RtkAudUServiceCOMObject`): **Senary Elevoc local RPC** (`ElevocRpcEndpoint`, gated on `APOAlgoType == 1`) and **Senary native Core Audio `IPropertyStore`** (`{0664584f-180d-7e4a-5a33-58e820ef7d3e}` with 3.5 mm headset `Group` → `Single` mapping and privileged task fallback only on `E_ACCESSDENIED`). Pending live verification on `BCC-N` and other Senary/Elevoc models.
- The **Hardware compatibility self-test** report now prints the active microphone pickup backend (or probe diagnostics for Realtek, Elevoc, and Senary `IPropertyStore` when unavailable), plus **Fan 1** (`0x010802`), **Charger contract** voltage and current on both ports (`0x0902` / `0x100902` / `0x010902` / `0x110902`), matching OEM ICC/ICM basenames (excluding personal calibration profiles) when `HonorNative.icc` is missing, and a sanitized fallback `SystemSKU` when `DeviceTypeEx` or `CVersion` is absent.

Fixed:

- Clicking **Reset the position** in **Settings → Window** now immediately moves the floating control panel back to its default bottom-right position and size, and keeps `ControlPanelBounds` cleared on close or rebuild (after a theme, language, or placement change). Previously it neither moved the live window nor prevented `OnFormClosing` from unconditionally writing the old bounds back over the cleared setting. Moving or resizing the window after clicking reset still saves the new bounds.

## Honor MagicBook Helper 2.23.10

Fixed:

- `OemWMIEvent` `0x2A6` no longer blindly inverts `PerformanceModeActive` or overwrites `PreferredPerformanceMode` (some models such as `DRB-P` and `HBB-WX9` emit `0x2A6` on mode-switch failures or non-standard charger warnings). When not suppressed as a trailing event after `0x2A0`/`0x2A1`, it now requests a real sensor/BIOS readback instead.
- Pressing `F8` on machines without HONOR's `ASvidDMFT` camera privacy filter registry key (`HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings`) no longer prompts for elevation, creates an unused key, or falsely reports the camera as disabled; startup access preparation is skipped and pressing `F8` notifies that the camera switch is unavailable.
- Corrected cross-model `OemWMIEvent` diagnostics: `0x2E0`/`0x2E1` are now logged as `removed from slot` / `stored in slot` (matching MagicBook Art 14), added one-time `SyncOnly` logging for `0x2A5` (performance failure/status notice), `0x2B4` (keyboard backlight Auto mode), and `0x2E2`/`0x2E3` (magnetic camera orientation events), and updated the stale `0x288` comment (`KEY_CAMERA_ACCESS_TOGGLE` in mainline `huawei-wmi`).

## Honor MagicBook Helper 2.23.9

Added:

- Battery condition now reads design capacity, full-charge capacity, and cycle count directly via Windows battery class IOCTLs (no elevation required), falling back to WMI `BatteryStaticData`/`BatteryFullChargedCapacity` if needed. Cycle count is displayed on the **Battery condition** card (when greater than zero) and included in the hardware self-test report. Live battery wattage (`PowerSensors.BatteryWatts`) now also uses `IOCTL_BATTERY_QUERY_STATUS` first with WMI `BatteryStatus` as fallback.
- Upgraded the **Hardware compatibility self-test** report to include `BaseBoard.Product`, HONOR `DeviceTypeEx`/`CVersion`, candidate touchpad/touchscreen/camera/audio hardware IDs (strictly stripped to `VID`/`PID`/`VEN`/`DEV`/`SUBSYS` tokens with no serial numbers), `ASvidDMFT` presence, read-only WMI command snapshots when directly accessible (or cached sensor summaries when unelevated), and observed unknown `OemWMIEvent` codes from the current session. Added `.github/ISSUE_TEMPLATE/model-compatibility.yml` to streamline multi-model feedback.
- Added firmware `OemWMIEvent` handling for legacy `Fn+R` (`0x2C0`), weak charger (`0x296`), and Thunderbolt power error (`0x2C2`) alerts, plus one-time diagnostic logging for `0x293` (kept log-only because mainline `huawei-wmi` maps it to `KEY_KBDILLUMTOGGLE` / ALS ignore), camera slot events (`0x2E0`/`0x2E1`), and candidate EC status notices (`0x2E5`–`0x2E8`). These additional firmware event codes are pending live verification on models other than `ZQC-P`.
- Expanded `verify.ps1` regression coverage with pure-helper assertions for battery IOCTL capacity/status parsing, fan RPM plausibility filtering, keyboard backlight fallback mapping, charger/port alert deduplication, sanitized self-test ID extraction, and the new WMI event codes.

## Honor MagicBook Helper 2.23.8

Changed:

- Docked control panels now float `12 pt` (`Metrics.DockBottomMargin`) above the taskbar to match the Windows 11 Start menu spacing, while still sliding out from behind and back beneath the taskbar edge.
- Removed the empty full-width top strip from the control panel so the sidebar icons and page titles start directly at the top edge; the update link, always-on-top pin, and close button now float as a compact top-right cluster above the header row.

Fixed:

- Fixed docked control panels occasionally failing to appear on screen after F10 or the two-finger touchpad Control Center swipe (showing only the taskbar icon) until the next toggle caused them to pop in and slide away: explicitly raise non-topmost docked panels to `HWND_NOTOPMOST` on first show and slide start (instead of skipping when `TopMost` starts `false`), flush DWM frame metrics with `SWP_FRAMECHANGED` in `OnLoad` after `WM_NCCALCSIZE` and rounded-corner setup, start the slide clock after `Show()` and the initial `Update()` paint while keeping `IsSliding` active to defer hardware refreshes, and call `SetForegroundWindow` consistently in `ShowControlPanel` and `ToggleControlPanel`.

## Honor MagicBook Helper 2.23.7

Changed:

- **Start with Windows** now turns on automatically once on a fresh launch when no `Run` entry exists yet (later opt-outs in the app or Task Manager are preserved), and the **YOYO** key now defaults to **Control panel** alongside **F10**.
- Adopted from upstream `Wintego/Honor-PC-Helper` `v1.16.0`: **Power on when lid opens** now reads back `0x1E06` after writing `0x1D06` to confirm BIOS kept the setting, CPU temperature `0 °C` is treated as unknown, outdated privileged task definitions self-upgrade inside the already-elevated task without prompting for UAC, and **Alert when charger power is insufficient** performs a one-shot `GCVA` (`0x0902`) wattage check when booting on AC or plugging in a charger (no continuous polling or tooltip line), alerting immediately below 60 W.
- Added a **Hotkeys and pop-ups** switch (**Handle hardware shortcuts**) on **HONOR services** so the app can coexist with HONOR PC Manager (for example, when keeping Multi-Screen Collaboration active) without duplicate actions or OSD cards. Turning it off ignores `F3`, `F7`, `F8`, `F10`, `F12`, `YOYO`, and `Fn+R` while keeping `Fn+P` and `Fn+Space` state synced silently without pop-ups or overriding PC Manager's power mode; **Keyboard** shows a note while shortcut handling is turned off.
- Tightened and unified UI copy across all three languages: removed redundant card/page subtitles and the raw log path line, dropped internal names (`DDC/CI` on the card header, `DPS` in EN/RU), aligned terminology (`HONOR PC Manager` / `电脑管家`, `QiAnXin protection`, `HONOR services`, `disabled`, `Refresh list`, and not-installed messages), removed extra divergent clauses across languages, and replaced colon/semicolon chains with short direct sentences.

Fixed:

- Disabling the touchscreen now passes `CM_DISABLE_PERSIST` (`0x00000008`) to `CM_Disable_DevNode` so Windows writes `CONFIGFLAG_DISABLED` to `ConfigFlags` and keeps the touchscreen disabled across reboots (previously `flags = 0` only disabled it for the current session).
- **Clean up and exit** now also removes abandoned `%TEMP%\HonorMagicBookHelper` driver staging directories and any `.old`/`.new` update leftovers beside the executable, prevents late background threads from recreating `HKCU\Software\HonorMagicBookHelper` after deletion, returns a real failure (keeping the log) if any elevated revoke or cleanup step fails instead of always reporting success, and notes that BIOS **Power on when lid opens** also stays in hardware.
- Fixed WMI `Access denied` handling across `HonorAcpiDirect`, `HonorWmiSession`, and hardware self-test (`HardwareSelfTestService`): `System.Management` throws `ManagementException` with `ErrorCode = AccessDenied` (`0x80041003`) rather than `UnauthorizedAccessException`, which previously prevented `--grant-brightness-access` from ever running (leaving left-edge touchpad brightness swipes on silent `WmiSetBrightness` with no Windows OSD and failing mic-LED `04 0B` sync) and caused unprivileged self-test probes to report a generic query error; also dropped the unreliable `GetLastWin32Error()` call after `SetWinEventHook` fails.
- Fixed multiple bugs uncovered by a repository-wide code/comment audit: PAC proxy detection in `SystemProxyRoute` now returns direct immediately instead of falling through to stale static proxies; `KeepAwakeService` guards queued `SetThreadExecutionState` calls with a generation counter; `PixelTransformation.Read()` distinguishes driver-default from read failures so `ColorPipelineBackup` never records a failed read as factory default; `HonorServicesController` distinguishes missing service keys from malformed/failed reads; `RefreshRateController` no longer treats an external-only monitor as the built-in panel; `DriverTransferService` fails export on non-zero `pnputil` exit codes; `HonorAcpiDirect` no longer retries after `InvokeMethod` and revokes only its own `0x2001f` ACE; `PrivilegedHardware` serializes command-slot reservation and release with a named mutex and lets sensor reads yield immediately; `MicMuteService` logs Core Audio failures; `ExternalBrightnessService.StepAllIfSynced` clears stale write results; `PowerSensors` retries transient `PdhOpenQuery` errors; `Calculator` launches off the WMI event thread; dead code (`VerifyStartupThresholdsAsync`, unused `rollback` parameter) was removed and inaccurate comments calibrated (including keeping the offline `WinTrust` fallback documented accurately).
- Fixed confirmed defects from the full code-defect audit (skipping false positives in `DirectWriteText` and the inverted touchscreen switch claim): prevented duplicate BIOS/hardware writes after `task.Run` or `HonorWmiSession.InvokeMethod` timeouts; added per-run GUID result files and active-process tracking to `DriverTransferService`; fixed docked `ControlPanelForm` closing when Windows animations are turned off; checked task running state in `IsCommandPending()` and tightened slot locking without creating high-integrity mutexes from the task; guarded `KeepAwakeService` timer expiry, `BacklightScheduleService` concurrent edits, `HelperApplicationContext` shutdown/restore lifetimes, and `HardwareSettings` preference generations; switched reboot detection to Windows `BootId`; moved `BrightnessRhythm` WMI calls outside locks and driver post-download verification/extraction off the UI thread; detected real PE/ZIP/MSI types for Authenticode checks and blocked saving into `DriverUpdateRoot`; added a timeout to elevated self-updates; fixed driver refresh re-inventory, CTS disposal, status restoration, and import-refresh error handling; accepted `PDH_CSTATUS_NEW_DATA` with backoff on transient PDH open errors; added ICC offset overflow checks, `Enum.IsDefined` validation, `TouchscreenController` cleanup discovery fallback, strict spacer-based choice-group sizing, layered notification failure fallback (`nuint SizeOfData`), async `AudioMenu` COM access, coalesced external monitor probes, `EyeCareService` rhythm retry on resume, safe `WallpaperThumbnails` bitmap handling with filename-only logging, and `TouchpadPage` post-apply state refresh.

## Honor MagicBook Helper 2.23.6

Changed:

- The **System state** strip gives its fan column more room, so a pair of four-digit fan speeds fits in Russian: `2294 / 1946 об/мин` used to be shortened to `об/м…` at the end of the row. The battery and network columns keep their width by dropping only the last column's trailing gap.
- Reordered control panel cards so related controls sit together: **Eye comfort**'s schedule now lives inside the **Eye comfort** card instead of below **Screen modes** (matching the keyboard backlight schedule); **Keep awake** moved from **Settings** to **Display & colour** directly under **Automatic switching**; **Battery & performance** swaps **Battery & power alerts** and **Battery condition** (leaving performance cards in place); and **Keyboard** puts **Function keys** directly under **F1–F12 hotkey mode** with **Windows key** at the bottom.
- Replaced the **Eye comfort** sidebar and card-header sun icon with a dedicated eye icon carrying a comfort arc above it (`PanelIcon.Eye`), keeping the sun icon for schedule start time, brightness, and light theme; shortened the touchpad/touchscreen page title across all three languages (**触控** / **Touch** / **Сенсорный ввод**), and removed the redundant persistence note beneath **Charge to 100% once** on the battery card.
- Added **Power on when lid opens** to **Battery & performance** (placed above **Battery condition**, which stays at the bottom with **Export report** aligned to the right of its health readout), using HONOR BIOS WMI `0x1E06` (read) and `0x1D06` (write) through the existing privileged task (`--set-lid-open-power-on` / `--apply-lid-open-power-on`). The card is probed read-only during sensor refreshes and stays hidden on BIOSes that reject `0x1E06`.
- Compacted single-action card headers by placing their buttons on the right instead of on a separate row: **Reset to defaults** now sits at the top right of **Function keys** on the **Keyboard** page, and on **Settings** **Bind current path**, **Open drivers and BIOS**, and **Clean up and exit** sit to the right of their respective headings.

Fixed:

- The battery percentage no longer shows a dash on a machine that reports a normal charge state. `BatteryChargeStatus.Unknown` is `0xFF` (every bit set), so the old bitwise test rejected any real flag combination and treated the reading as unknown: the overview's battery tile, the battery page title and its range marker, the low-battery reminders and the performance-mode charge check all inherited it.
- Keyboard backlight level and auto-off timeout (including **Always on**), F1–F12 hotkey mode (`FnLock`), and performance mode now survive cold boots and wake-ups instead of being overwritten by the first startup sensor poll. User choices are stored in dedicated preferred keys (`PreferredKeyboardBacklightLevel`, `PreferredFnLockMode`, `PreferredPerformanceModeActive`) that sensor polling does not overwrite; startup now reads the real EC state first and then restores drifted keyboard backlight/timeout, Fn Lock, automatic AC **Best performance**, and manual performance mode (when on AC with at least 20% charge and not in HUNTER mode).
- Theme-synced desktop wallpaper now reconciles in the background at startup when **Switch wallpaper with theme** is enabled and the desktop is still showing the opposite configured picture (for example, after a Windows light/dark theme change while the helper was not running), leaving manual wallpapers, slideshows, and Windows Spotlight untouched.
- Eye comfort's **Cool** preset no longer dims the whole screen like a grey filter, and all three presets now match HONOR PC Manager 20.0.0.60's live 1D LUT B outputs on ZQC-P: `(1.00, 1.00, 0.96850)` for Cool, `(1.00, 1.00, 0.91024)` for Neutral, and `(1.00, 1.00, 0.81900)` for Warm (previously Cool dropped red and green to `0.920`, cutting linear brightness by about 16.6%).
- **Comfort display** restores HONOR PC Manager's 0.88 Rec.709 desaturation matrix alongside its `x^(2.02/2.2)` 1D LUT B curve (composing it into the 3D LUT so it still layers cleanly over any calibrated colour mode). Previously `ef43233` dropped desaturation because it was applied through PC Manager's separate `HwSetCSC` path rather than `1D LUT B`.
- Re-enabling HONOR services no longer reports a partial failure when an uninstalled component leaves an orphaned service record behind (such as `HunterCampService` after removing HunterCamp): services whose executable file no longer exists are skipped without restoring auto-start or tripping a start error.
- Running **Clean up and exit** while the touchscreen is disabled no longer strands the touchscreen in Device Manager or hides the touchscreen switch on next launch: cleanup now re-enables the recorded disabled controller before removing its `HKLM` entry (keeping the entry and logging if re-enable fails), and `TouchscreenController` also falls back to phantom HID touchscreen collections whose present parent controller is disabled (`CM_PROB_DISABLED`), allowing existing stranded setups to self-heal.

## Honor MagicBook Helper 2.23.5

Changed:

- The driver window now asks the HONOR support site in the interface language: the catalog whose category names head the rows follows the panel language (Chinese → `selfservice-cn`, English → `selfservice-eu`, Russian → `selfservice-ap`) instead of always answering in Russian, and the other regions stay behind it as fallbacks in an order that language can read (Russian still falls back to the English site first). The Chinese site is queried with the hyphenated `zh-cn` language code it actually maps, because the underscore form answers "mapping langCode is null" and the catalog silently fell back to another region instead of returning the translated names.
- Package classification no longer consults the catalog's localized category name, so a package lands in the same row group whatever language the interface is in.
- The app's own update check and update download now use the proxy configured in Windows, which is what a tunnel set to "system proxy" mode needs: before this, the update client connected directly and such a tunnel made no difference. When the proxy is not listening, or refuses the request, the same request is retried directly once; GitHub's own answers (including a rate-limit 403) never trigger that retry.
- The About card has one update button instead of two: it reads **Check for updates** while there is nothing to install, turns into **Update now** in the accent style as soon as a version - or an answer the background check already had - is available, keeps that state after a failed download so it can be retried, and greys out while the transfer runs. Its width is measured for every state, so the buttons beside it never shift. The middle button now opens the release list on GitHub, which is where to look when the automatic check cannot answer at all.
- The driver self-test card lost its report-path line: the **Open report** button already goes there, and the sentence only took height.
- The **System state** card no longer blames the sensors for missing rights: when the sensors cannot be read because the UAC-free background task is not bound, its title row offers a link - **Not authorized, click to bind** - instead of the plain "sensors not refreshed" that read as a broken sensor. The link opens the card that holds **Bind current path**, puts that card at the top of the view and marks the button with the red border until the page is left, so the action is on screen and pointed at rather than somewhere past the fold; binding from there triggers a sensor read immediately, so the overview fills in without reopening the panel. A bound task that fails to read still says "sensors not refreshed", now without the link.
- The panel and the driver window now use the Windows 11 accent instead of the old mint green: `#60CDFF` on dark, `#0067C0` on light, on selected borders, switches, meters, the sidebar marker and primary buttons alike. Selected options no longer carry the faint tint at the top - the last gradient in the flat controls is gone - and read as a full-strength accent border on the plain surface instead; a switch that is on now takes a dark knob in dark mode, the way the system toggle does, because the light accent leaves a white knob barely visible. Red stays red, and the "info" tone moved to a muted steel blue so it cannot be mistaken for the accent on a light background.
- Rounded buttons and pickers no longer show square corners where they sit on a darker card, and their borders are drawn on whole device pixels: the outline used to split across two adjacent pixels and read as a soft, slightly wider line, and the selection border was a fixed two pixels whatever the display scale. A selected option is now one physical pixel wider than its neighbours at every scale.
- The last orange in the choice buttons is gone: the strongest level of a setting - press sensitivity and vibration on the touchpad page, the travel charge limit and Windows best performance on the battery page - now uses the same blue as every other selected option instead of the caution colour that read like a warning.

Fixed:

- A GitHub rate limit now says so instead of "GitHub did not answer": 403 with no requests left for the address, or 429, is reported as the hourly limit for this IP being used up, with a suggestion to retry later or switch the network node, in Chinese, English, and Russian.

## Honor MagicBook Helper 2.23.4

Changed:

- Redrew the control panel icon set: the sidebar now gives **Touchpad & touchscreen** a tapping finger under a touch arc, **HONOR services** a shield carrying a geometric **H**, and **System state** a pulse waveform, while the gear goes back to **Settings**; `Touchpad`, `Backlight`, `Pressure`, `Touchscreen`, and the always-on-top pin were redrawn on the same 16-unit grid and 1.25 stroke as the rest.
- Inset the overview's 2×2 state tiles by 12 dp on the side facing the centre hairline, so the segmented meters of the two columns no longer touch across it.
- Renamed the touchpad card to **Touchpad** so it reads level with **Touchscreen** below, dropped the little haptics icons from the vibration choices so that row matches the text-only sensitivity row above it, gave the touchscreen switch the power icon instead of a second touchscreen icon, and reworded the touchscreen description in Chinese, English, and Russian.
- Removed the bottom status bar and its hairline, and moved what lived there into the frameless top strip: the available-update link and the always-on-top pin now sit left of the close button as update link → pin → close, so pages get 27 points of height back and window-level controls stay in the title strip. The update link is sized to its own text instead of a fixed 200-point column so Chinese, English, and Russian all fit, and the blank part of the strip still drags and resizes the floating window.
- Refined the icon set for 16-pixel legibility and cut the duplicates that made one card say the same thing twice: redrew the colour palette as a single outline with a thumb notch, gave vibration its own broadcast waves instead of the old boxed glyph, tightened the copy, microphone, trash, briefcase and plug glyphs, made the three backlight levels read apart at notification size, dropped the per-rate speed arrows from the refresh-rate choices, moved five switches off the card title's own icon onto the power, plug or Windows glyph, and deleted nine unused icons from the enum.

## Honor MagicBook Helper 2.23.3

Changed:

- Notification cards now move like the Windows 11 volume and brightness flyout instead of fading in and out: a card rises from behind the taskbar over about 345 ms, settles into place, and drops back over about 150 ms, with timings and curves measured frame by frame from the system flyout. When another card arrives while one is on screen, the first one now leaves completely before the next one rises in its place instead of nudging aside in 85 ms, and a card that is still rising or already leaving turns around smoothly. Windows 10 keeps the previous short slide and fade.
- Shortened notification card hold time from 2.5 s to 2.0 s after settling so cards clear more promptly (closer to the Windows 11 flyout while keeping text-only alerts readable).
- Consolidated system animation checks into `Motion.AnimationsEnabled`, which checks both `SystemInformation.UIEffectsEnabled` (`SPI_GETUIEFFECTS`) and `SPI_GETCLIENTAREAANIMATION`, and applied it to `StatusLine`, `FadingLabel`, and `FlatProgressBar` so turning off Windows animation effects disables control micro-animations too (busy status lines and marquee progress bars fall back to static indicators instead of ticking timers).

Fixed:

- Switched notification cards in exclusive-fullscreen games (when `SHQueryUserNotificationState` reports `QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_PRESENTATION_MODE`, or `QUNS_BUSY` with a temporary display resolution switch) from the DWM Acrylic frame window (`WS_CAPTION | WS_THICKFRAME` + `ACCENT_ENABLE_ACRYLICBLURBEHIND` + per-frame `SetWindowPos` resizing) to a minimal click-through, non-activating `UpdateLayeredWindow` `WS_POPUP` with no DWM frame attributes or Acrylic blur (matching HONOR's `OSD_Daemon` window profile). Normal desktop and borderless fullscreen keep the native Windows 11 Acrylic flyout.
- Hardened application self-updates (`ApplicationUpdateService`, adapted from upstream `Wintego/Honor-PC-Helper` `v1.16.0`): ignores draft/prerelease answers, requires the exact `releases/download/<tag>/HonorMagicBookHelper.exe` URL with positive `size` and a valid 64-hex `sha256` digest, validates `html_url` stays on `github.com`, stops downloads that exceed the declared size, always checks SHA-256 before applying, and re-verifies the staged copy's SHA-256 inside the elevated PowerShell script before moving the existing executable aside.
- Added `WM_DEVICECHANGE` matching for I2C touchpads whose interface paths omit `vid_`/`pid_` (`TouchpadBrightnessService.RememberDeviceIds`), added a 20 s timeout and full unselected-instance disposal in `HonorWmiSession`, and moved `TouchscreenController`'s stored parent controller ID from `HKCU` to `HKLM\SOFTWARE\HonorMagicBookHelper` (with uninstall cleanup) so a standard-user process cannot redirect the privileged disable call to another device.

## Honor MagicBook Helper 2.23.2

Changed:

- Redesigned on-screen notification cards (`NotificationOverlay`) to match Windows 11's native hardware indicator flyout: uses borderless frosted Acrylic (`ACCENT_ENABLE_ACRYLICBLURBEHIND` with `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE` in dark shell mode, avoiding `WS_EX_LAYERED` and recreating the HWND after full dismissal so DWM never drops Acrylic to solid black), renders fine-stroke vector icons (including slashed off-state variants for microphone, camera, performance mode, touchpad, touchscreen, keep-awake, and Windows key lock, plus `BacklightOff`/`Low`/`High`), pill progress bars, and Direct2D/DirectWrite (`DirectWriteText`, grayscale antialiasing with automatic Segoe UI Variable Text → Microsoft YaHei font-linking, avoiding legacy GDI hinting artifacts) through a 32-bit premultiplied DIB with multi-DPI scaling and Windows Accessibility `TextScaleFactor` support, follows the Windows shell theme (`SystemUsesLightTheme`), transparency preference (`EnableTransparency`), and system accent palette (`AccentPalette`), adds smooth in-place progress transitions for keyboard backlight (0/1/2) and `Fn+R` refresh-rate cycling, drives slide-in, slide-out, and slide-out/slide-in replacement via `DwmFlush` (`PanelSlideAnimator`), and stacks cleanly above a simultaneously visible Windows volume/brightness flyout instead of being covered by it (Windows 10 falls back to the classic rounded translucent card).
- Added confirmation dialogs to the tray menu's **Disable HONOR services** and **Disable QiAnXin protection** items, displayed a saved-file confirmation dialog after driver downloads complete, kept driver rows neutral until online verification finishes (and reset them to neutral if all servers fail), showed the Windows slideshow notice before turning wallpaper sync on, displayed the first-run unconfigured background-access state in neutral colour, and aligned UI wording and documentation across Chinese, English, and Russian READMEs.

Fixed:

- Eliminated unprompted UAC elevation and background task registration on fresh launch, tray hover, and background microphone LED sync: startup/hover/overview sensor reads and background `MicMuteService` syncs now run silently (`Elevation.Never`), reserving UAC prompts strictly for explicit user actions.
- Stopped `HonorServicesController` from killing entire process trees (`entireProcessTree: true`), preventing unrelated apps launched from PC Manager from being closed.
- Fixed driver catalog safety and Authenticode reliability: `ApplyUpdates` and `RenderRows` share `RowStateColour`, tied support-catalog offerings that disagree on BIOS or core drivers are rejected as incomplete instead of merged, and `WinVerifyTrust` uses `WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT` with HRESULT logging and offline chain re-verification when revocation servers are unreachable (while still rejecting tampered, untrusted, or locally known revoked certificates).
- Improved wake/display-on responsiveness, CLI battery persistence, and UI-thread latency: shortened post-resume backlight event suppression to 2 s (suppressing only spurious Off events), stopped overwriting user `Fn+Space` presses (reapplying the user's chosen level if pressed while a resume write was already in flight) or forcing an unset backlight to Off on display-on, updated `PreferredBatteryProtection` on CLI `--set-battery-mode` / `--set-battery-thresholds` (while preserving one-time 100% restore targets), reported sensor refreshes distinctly when blocking the command slot or still exiting in Task Scheduler, moved `PowerSensors` WMI queries, `EyeCareService.SetNaturalLightAsync`, and `ExternalBrightnessService.UpdateSyncSetting` off the UI thread (with WMI timeouts and `NewEvent` disposal), serialized interactive refresh-rate clicks instead of rolling back on `Busy`, revoked user ACEs on HKLM ACPI-WMI / camera keys and cleaned `%ProgramData%\HonorMagicBookHelper` during uninstall cleanup, and hardened `0x2A6` performance-mode toggle debouncing.
- Fixed mixed-DPI multi-monitor sizing for `HourStepper`, `FlatSlider`, `RangeBar`, and `NativePopupMenu`, reset `FlatSlider` drag state on capture loss or disable, avoided disposing `ApplicationUpdateWatcher`'s `CancellationTokenSource` during drain (and muted repeated offline error logs), respected Task Manager's `StartupApproved\Run` state in `StartupManager`, preserved VPN tunnel adapters as default-route network speed sources, fixed short-username redaction collisions in hardware self-test reports, paused `OverviewPage` sampling when minimized, renamed `DisplayColorProfile`'s `CurrentUserScope` constant, guarded Intel 3D-LUT sample counts, and silenced repeated BIOS-unsupported sensor, missing-touchpad, and `ProgramData` cleanup log noise.

## Honor MagicBook Helper 2.23.1

Changed:

- Linked BIOS High performance mode with Windows **Best performance** power mode across the control panel, tray menu, `Fn+P` / hotkeys, power-source auto-switching, sleep/wake recovery, and sensor reconciliation: enabling either High performance or Windows **Best performance** enables both (subject to AC power, ≥ 20% charge, and not being in HUNTER mode), and disabling High performance or picking Windows **Balanced** / **Best efficiency** disables BIOS High performance as well so **Balanced** and **Best efficiency** only coexist with BIOS **Standard** mode (restoring the non-performance auto-switch rule or pre-performance mode when exiting High performance).
- Removed **Best performance** from the **On battery** auto-switch choices while keeping it available for **On AC power**, so plugging in the charger when configured and eligible silently engages both modes without prompting for UAC, and battery percentage ticks never override a manual turn-off.
- Added `HunterCampService` to the **HONOR services** group (preserving its original Manual start type when re-enabling), defaulted first-run touchpad edge gestures to write all four firmware flags once, and removed the unused legacy `PowerUnlockEnabled` setting.

Fixed:

- QiAnXin protection service disabling and re-enabling now covers the companion `QaxEngManager` service alongside `QAXDefender.SDK`, stops services via SCM process-ID fallback when module paths are protected, disables core autostart types before stopping services (with `MBAProcessWatcher` / `HnServiceMonitor` stopped right away and kept-path subtrees preserved), awaits `StopPending`/`StartPending` transitions, treats missing SCM services as uninstalled instead of always installed (`ServiceController.Status` 1060 ordering), no longer counts QiAnXin start timeouts as enabled, preserves Manual/unrecorded start types on restore (with restored-service phrasing in the result card), and displays dates on non-today result entries.
- Driver update checks and downloads now enforce a 15 s connect timeout in addition to the 60 s read-stall limit, preserve results whenever either the platform endpoint or support catalog responds (only failing the whole page when both fail, while clearing cache and warning on partial source failures instead of reporting green "No new updates"), verify `update.Size` and SHA-256 on `.part` before renaming, avoid cancelling/disposing races in `DriverManagerForm` (`RunUpdateCheckAsync`, `LoadInitialListAsync`), pass the window owner to dialogs, bound elevated transfer waits, and stage driver export archives via `.tmp` so failed exports never delete prior backups.
- Eye comfort and colour pipeline reliability: added on-disk crash recovery for the 1D LUT flag and previous ICC association alongside mutual 1D-LUT/GDI-gamma restoration and per-display `GammaRamp.Captured` removal on verified restore, moved IGCL/mscms operations and Realtek microphone scene writes off the UI thread with probe caching/cooldowns and latest-ticket ordering so rapid clicks never apply out of order, scoped HDR/ACM detection to the built-in display, rolled back Natural light on unsupported displays (while cutting idle/active WMI brightness polls), added DDC/CI range checking and retried readback verification in `ExternalMonitorBrightness`, prevented missing startup sensor snapshots from triggering unintended battery limit writes, added logging/notifications for failed one-time full-charge restores, cleared unused pre-performance mode snapshots on failed applies, preserved application-update progress across theme/language/DPI rebuilds, added generation/busy guards for refresh-rate, battery, touchpad, and keyboard refreshes, stopped empty daily wakeups on equal-hour backlight schedules, and logged secure-desktop hook / `SendInput` failures in `WinKeyLockService`.

## Honor MagicBook Helper 2.23.0

Added:

- Windows key lock on the Keyboard page (`Windows key` card) and in the `Keyboard` tray submenu with three persisted modes: **Enabled**, **Keep combos** (suppresses standalone Start menu activation while keeping `Win+L`, `Win+D`, `Win+Shift+S`, and other combinations working via an injected mask key `0xE8` before release), and **Block all** (blocks `VK_LWIN` / `VK_RWIN` and all Windows key combinations via a `WH_KEYBOARD_LL` hook installed only when active).
- Global `Ctrl + Win` toggle shortcut switch (enabled by default, disarmed when a third key such as `Ctrl+Win+Left/Right/D` is pressed or when Shift/Alt are held) plus a new **Windows key lock** action for remappable function keys (`HotkeyAction.WinKeyLock`), switching between the normal state and the last used disabled mode with on-screen notification cards (`NotificationOverlay`).

Changed:

- Second-instance launch activation, control-panel keyboard navigation, and Settings task diagnostics: launching the executable a second time without arguments now signals the running tray instance via a named `EventWaitHandle` (`AllowSetForegroundWindow` + `SetForegroundWindow`) to open or bring forward the control panel instead of exiting silently; `ControlPanelForm` adds `Ctrl+Tab` / `Ctrl+Shift+Tab` and `Ctrl`/`Alt + 1..9` page shortcuts, preserves page scroll offset across theme, language, and per-monitor DPI rebuilds, fixes `FlatSlider` focus cues (`ShowFocusCues`), and adds `AccessibleRole` / `AccessibleName` metadata across `FlatSlider`, `HourStepper`, and icon controls; the Settings Startup card now reports whether the privileged hardware task is bound to the current executable path with a one-click rebind button when mismatched or missing; `DriverUpdateService` now runs HONOR update-platform and support-catalog queries in parallel (cancelling the catalog fallback when the platform covers every requested component), while `DriverManagerForm` avoids eager `CreateGraphics()` handle creation, compares component IDs rather than count alone when refreshing rows, and supports closing with `Esc` when idle; and `PowerModeEventService` / `ExternalBrightnessService` listen to `ManagementEventWatcher.Stopped` and reconnect automatically with backoff.
- Reduced background resource footprint: removed the unconditional 1-minute post-startup `Win32_PnPSignedDriver` WMI pre-warm so driver inventory runs only when opening the Drivers window (and releases its cached update-check result 60 seconds after closing), replaced WMI driver enumeration with native SetupAPI / CfgMgr32 (`~41 ms` vs `~2.4 s`) plus Registry BIOS lookup, consolidated startup and resume hardware restoration into coordinated `--apply-resume-state` passes (with off-UI touchpad reapply), added a zero-P/Invoke fast path in `WinKeyLockService` so ordinary typing skips modifier polling unless a Windows key or `Ctrl + Win` sequence is active, switched `BrightnessRhythm` from a fixed 1-second poll to a dynamic one-shot timer targeting the next brightness step or 5-second slider check (and 15 seconds while paused), added 400 ms `DisplaySettingsChanged` debouncing and lazy write-worker startup to `ExternalBrightnessService`, reused the `BatteryStatus` WMI searcher in `PowerSensors`, moved `SystemStateReader` disk/network sampling to zero-allocation `GetDiskFreeSpaceEx` / `GetIfEntry2` P/Invokes, and scheduled coalesced idle Gen2 GC compaction and working-set trimming (`ProcessMemory`) after startup settles and after closing panels.
- Smoother control micro-animations and faster page switching: added a 100 ms ease-out thumb/colour transition to toggle switches (`FlatSwitch`) and a 90 ms fade-in plus cached rounded window region updates to notification cards (`NotificationOverlay`), removed duplicate synchronous constructor refreshes on first page load, painted sidebar selection before constructing pages, and moved blocking Battery capacity / DPS service checks, Touchscreen PnP reads, Audio COM reads, and HONOR service queries off the UI thread.

## Honor MagicBook Helper 2.22.0

Added:

- F1–F12 hotkey mode on the Keyboard page, in the Keyboard tray submenu, and as an on-screen notification card: switches the F1–F12 top-row shortcut trigger globally between pressing F1–F12 directly and pressing Fn + F1–F12 via HONOR BIOS WMI (`04 06` / `04 07`), with `--set-fn-lock <Multimedia|FunctionKeys>` on the command line (the hardware Fn key white LED remains controlled by keyboard firmware and acts as holding Fn). The setting is probed during privileged sensor reads so unsupported models keep the section and tray items hidden.
- Dynamic multi-rate refresh support: `DisplayPage`, `RefreshRateMenu`, `OverviewPage`, and `HardwareSettings` now handle all panel-reported progressive rates (e.g. 48/60/90/120/144/165/240 Hz), filter interlaced and NTSC-truncated fractional duplicates (`59/60`, `119/120`, `143/144`, `164/165`, `239/240`), wrap 4+ choices cleanly into aligned rows, resolve unset AC defaults to the panel's maximum rate, and identify the built-in display via `QueryDisplayConfig` so manual switching (`DisplayPage`, tray `Current rate`, and `Fn+R`) keeps working when an external monitor is connected while automatic power-source switching stays scoped to single-screen use.
- External monitor DDC/CI hardware brightness control on the Display & colour page: appears automatically when external monitors are connected, exposes per-monitor `FlatSlider` brightness sliders backed by a coalesced off-thread I2C writer (`dxva2.dll`), and offers an optional sync toggle following software brightness hotkeys, touchpad left-edge gestures, and internal panel brightness changes (`WmiMonitorBrightnessEvent`).
- Offline hardware compatibility self-test on the Settings page: runs strictly read-only capability probes across BIOS WMI, ACPI access, power/battery telemetry, touchpad/touchscreen HID, display topology / refresh rates / DDC/CI / Intel 3D LUT / ICC / gamma ramp, and audio subsystems, saving a sanitized report to `%LocalAppData%\HonorMagicBookHelper\hardware-self-test.txt` with one-click Copy and Open actions.

Changed:

- Control panel window chrome: removed the system title bar, top-left icon, and window title text so the panel opens as a seamless Windows 11 rounded floating surface (`DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND` + `WM_NCCALCSIZE`) with only a top-right vector close button (`PanelIcon.Close`); floating mode retains top-strip dragging and native edge resizing.

Fixed:

- Colour mode 3D-LUT programming (`PixelTransformation`) and ICC profile association (`DisplayColorProfile`) now target only the built-in display encoder/output (falling back only when an older IGCL driver lacks `ctlGetAdaperDisplayEncoderProperties`), preventing laptop factory calibration tables or ICC profiles from being written to external monitors; `DisplayPage` also shows an HDR / automatic colour management warning on the Colour mode card whenever advanced colour is active.
- Eye comfort and comfort display now program Intel's 3-channel 1D LUT B block (`PixelTransformation.ApplyOneDLut`) using curves calibrated directly against HONOR PC Manager's measured outputs (`x^(2.02/2.2)` with `(1.0, 0.97990, 0.96993)` for comfort display, and `(1.0, 1.0, 0.92598)` / `(1.0, 1.0, 0.8645)` / `(0.92019, 0.92026, 0.92598)` for neutral / warm / cool eye comfort), decoupling them from the 3D LUT so calibrated colour spaces and comfort display compose cleanly (non-Intel GPUs keep the calibrated GDI gamma ramp fallback).
- Speaker profile switching (`NahimicAudio.Write`) now appends a best-effort `ApplicationChanged` notification for active Nahimic clients alongside updating `Applications\Default\ProfileId`, and the Audio card notes that some players may need playback restarted.
- Microphone pickup mode switching (`MicrophoneSceneController`) now calls Realtek's built-in `RtkAudioUniversalService` COM server (`RtkAudUServiceCOMObject`, `ServiceCommandIntWithIndex` `0x10000223` / `0x10000222` + follow-up `0x10000229`/`0x1000022B`) directly in user mode instead of writing only the `FxProperties` scene key, allowing Realtek to synchronize all companion APO state blocks atomically (fixing Ambient mode recording digital silence) without needing HONOR PC Manager or UAC. Availability is gated strictly on CLSID registration, `AllowAccess`, capability probe (`0x10000220`), and valid readback, hiding the UI on unsupported models with no fallback to direct property-store writes.

## Honor MagicBook Helper 2.21.2

Changed:

- Redesigned the application icon (`Assets/HonorMagicBookHelper.ico`) to match the panel's dark charcoal and teal visual language, with tuned strokes for small sizes (16-32 px), and attached the executable's large icon (`ICON_BIG`) to taskbar windows so updates show immediately without waiting for the Explorer icon cache.
- Smoothed the system tray icon with an antialiased rounded-square frame and rounded `H` strokes while keeping the filled silhouette for performance mode and the top-right update dot.
- Unified driver window and on-screen notification icons onto vector `PanelIcons` (removing the dependency on `Segoe MDL2 Assets`) and added vertical breathing room below overview quick-tile meters.

## Honor MagicBook Helper 2.21.1

Added:

- One-time 100% charge on the Battery & performance page and in the Charge limit tray submenu:
  temporarily lifts the active charge limit to 100% and automatically restores the previous
  limit when the charger is unplugged or on the next boot after shutdown (staying at 100%
  while still plugged in).
- Keep awake mode on the Settings page, in the tray menu, and as a remappable function-key
  action: keeps the display on and prevents sleep using `SetThreadExecutionState` without
  modifying Windows power timeouts, with optional 30-minute / 1-hour / 2-hour timers and
  automatic stop when unplugged.
- Windows power mode card on the Battery & performance page: switches Windows' Best
  efficiency / Balanced / Best performance overlay in user mode, supports automatic AC/battery
  switching, and offers a one-click return to the Balanced power plan when the machine is left
  on a custom plan such as Honor Performance.
- Event-driven battery and power alerts on the Battery & performance page: optional low
  battery notification (15% / 20% / 25% with hysteresis) and an alert when the battery keeps
  discharging while plugged in to an underpowered charger.

Changed:

- The short feedback animations now run from elapsed time instead of a fixed number of
  timer steps: the status line spinner and fade-out, the notification card fade, the value
  cross-fade and the driver progress marquee. A late UI timer message used to stretch a
  fixed-step animation, and on a 120 Hz panel the 15 ms timer only advanced every second
  frame. The busy arc also turned about five and a half turns a second in 30-degree jumps,
  which read as flicker; it now turns once a second at a continuous angle. The panel slide
  already followed the compositor clock, and these smaller animations use the same idea.

Fixed:

- The badge in front of a fading status line - both the circle and the tick or warning mark
  inside it - now fades together with the text, the busy spinner stops ticking when the page
  is hidden, and busy messages reserve space for the spinner when wrapping.
- HDR and Windows automatic colour management detection now passes a mode buffer to
  `QueryDisplayConfig` and checks the return code, so the eye-comfort page shows its HDR/ACM
  notice instead of always reporting them off.
- Applying a battery charge limit or keyboard backlight level when the cached sensor snapshot
  is older than 30 seconds no longer snaps the panel and tooltip back to the previous setting
  for 30 seconds.
- Background privileged commands that hit the 5-second running-task wait now actually skip the
  cycle instead of continuing into `task.Run`.
- The colour modes in the tray menu are now placed inside the "Colour mode" submenu instead of
  directly under "Display & eye comfort".
- Disabling QiAnXin protection no longer matches unrelated HONOR PC Manager core processes
  when a process module path is inaccessible, and uninstalled services are no longer counted
  as handled.
- Backlight schedule changes from the control panel now report real hardware outcomes
  (applied, declined, busy, failed) instead of always showing "Applied", coalesce concurrent
  changes, avoid an exit-time timer disposal crash, and handle DST transitions in UTC.
- Closing or rebuilding the control panel while a battery, performance, keyboard, or touchpad
  write is in flight no longer drops the registry persistence of the applied setting.
- Driver downloads now enforce a 1-minute stall timeout and serialize active transfers, the
  driver window retries incomplete catalog checks and renders newly discovered catalog
  components, driver archive extraction enforces size limits on actual decompressed bytes, and
  driver transfer results reject stale files left in `ProgramData`.
- Additional stability and UI fixes: guarded native HID path buffer sizing, preferred the
  internal panel for ICC association, protected `PixelTransformation` against missing Intel
  libraries, kept touchpad HID reads off the UI thread after reconnect, filtered ACPI unknown
  battery power sentinels and NIC-switch speed spikes, separated eye-care gamma and 3D-LUT
  error states, stopped overwriting `RefreshRateService` debounce on skipped events, kept
  in-place update progress updating while on another page, prevented failed log rotation from
  wiping backup logs, and eliminated stale frames on panel slide reversal.

## Honor MagicBook Helper 2.21.0

Added:

- The settings page can switch the desktop picture together with the Windows light and dark
  mode. One picture is chosen for each mode from a row of thumbnails - the same five Windows
  shows as recent images, from the same list, plus a tile that opens the file dialog - and the
  one that matches is set when the mode changes, whether it was changed with the two buttons
  above or in the Windows settings page, since both raise the same event. The chosen picture
  is shown as a thumbnail in its row, so the name of a file like img20.jpg is not the only
  thing on screen. The cell is not something Windows offers: its themes change the picture
  only when a whole theme is applied, so a per-mode picture has to be swapped by an
  application.
- Setting a picture ends a slideshow or Windows Spotlight on that desktop. The card says so,
  and only while a slideshow is actually running.

Fixed:

- A setting that the background task took but did not answer within the wait used to be
  treated as one that never ran, and the same command was repeated through an elevation
  prompt - writing the same firmware registers a second time while the first write was
  still in flight. It is now reported as still applying, and the state is read back so the
  panel shows what the hardware actually took. A machine where the firmware never answers
  therefore sees no further prompt: the setting stays unconfirmed until the next read.
- A setting restored after wake-up is no longer skipped while the privileged task is still
  busy with the previous command. The task is registered so that a new start waits for the
  running one instead of being dropped, and the caller waits for the instance to finish
  before asking for it.
- Pressing a second setting while one is still being applied now says so straight away
  instead of looking like nothing happened. One command can hold the pipeline for minutes,
  and a window that does not react reads as a frozen application.
- The application update is now taken only from this repository's release assets over
  https, and the address it is redirected to is checked as well. The version and the
  checksum arrive in the same answer as the address, so they could not vouch for it.
- The update replaces the application file in one step. Before, the old file was renamed
  aside and the new one moved in, and a failure between the two could leave the folder
  without an exe.
- The uninstall also removes the scheduled tasks that earlier versions of this application
  registered under their old names. The cleanup only knew the current one, so those were
  left behind, without a trigger and pointing at an executable that may be gone.

## Honor MagicBook Helper 2.20.0

This release collects everything since 2.18.2. Versions 2.18.3 to 2.19.0 were numbered in
this file but never published on their own.

Added:

- Settings has an Uninstall card. "Clean up and exit" removes the scheduled task, the
  autostart entry and the saved settings in one go, with a single elevation prompt for the
  scheduled task - the only leftover that needs administrator rights. The confirmation says
  that the charge limit lives in the hardware and stays as it is, so it has to be set before
  the cleanup, and that the exe file is deleted by hand afterwards.
- The overview page shows two power readings. The battery cell has the charge or discharge
  rate with a sign: positive while charging, negative while discharging, and no current when
  the charge limit holds the battery. On battery this is also the whole machine's draw;
  there is no reading of the adapter's input power on AC, so the cell keeps the battery's
  own number instead of guessing a machine total. The processor cell has the package draw
  from the Windows energy meter counters, the one reading that still reflects the load while
  the laptop is charging. Machines without the Intel RAPL domains show temperature and load
  only.
- The HONOR services page shows the live state of both groups next to the title of their
  card: how many background services are running, and whether QiAnXin protection is running,
  disabled or stopped. It is read from the system without administrator rights when the page
  opens and after each action.
- A picker for a row whose value comes from a long list. Each function key on the keyboard
  page shows its action in one: the action sits next to the key name, and a chevron at the
  far right opens the list. The action used to be centred in a button as wide as the card,
  about 140 points away from the key it belongs to.

Changed:

- One colour per role. The card border and the selected border were separate entries with
  the same values as the separator and a muted accent, so "selected" and "applied" were
  drawn with two greens; both use the accent now. The warning colour is called `Danger`: it
  marks a failure, an action that asks for confirmation first, and an available driver
  update.
- The selected option is a single accent stroke instead of a muted border with a second
  hairline inside it. It is one device pixel wider than the hairline of its neighbours and
  the tint above it is slightly stronger, so the selected option is easier to tell apart at
  225 %.
- Action buttons have five fixed looks and choice groups pick a semantic tone instead of a
  colour, so no page can draw a button of its own. The fifth look is the link, described
  below. "Update now" in the About card is the primary action of that card; the danger look
  marks the three actions that ask for confirmation first.
- Buttons, the stepper and the navigation rail share one corner radius (buttons had 3, the
  rail 4). A disabled action button sinks into its card now, as a disabled option already
  did, instead of keeping the lighter surface.
- Links are one control in both windows. The update prompt in the status bar underlines
  itself under the pointer instead of being a flat system button, and the version column of
  the driver window is drawn by the same link button: a version that can be downloaded is
  still underlined, one that cannot is not.
- Borders are a single flat stroke. The lighter top edge every button used to have is gone,
  and hovering or pressing an option changes only its background, not its border; the tint
  above the selected option stays.
- The overview page no longer keeps an empty line under the sensor readings. "Sensors not
  refreshed" and "Reading sensors…" moved to the right of the card title, and the card is
  about 20 points shorter.
- The overview page lines up on one left edge. Section titles, sensor captions and the
  titles, values and sub-lines of the tiles start at the same place, the icons sit at the
  card's own edge, and the tile meters and hairlines run from edge to edge like the hairline
  in the sensor card.
- The readings on the overview page are grouped by subject in three columns, one cell per
  subject: processor (temperature, load and power), fans, battery (temperature and power),
  memory, system drive and network. Two readings that were cut off at the centered panel
  width now fit (two network rates, a pair of four-digit fan speeds), and a network rate in
  the same unit is written once for both directions.
- The function key rows are separated by a small gap instead of running together.
- The heading of a group inside a card looks the same everywhere: small, muted and without
  an icon, like the colour groups of the display page. The timeout and schedule groups of
  the keyboard page and the gesture group of the touchpad page were drawn like card
  titles, which made them look like a second card.
- The caption of an option row that has an icon starts where the text of every other row
  in the card starts. On the display and touchpad pages those captions sat two points left
  of the card title and of the switch rows on the same card.
- An option that is left alone in the last row of a two-column grid spans the whole row.
  The "Calls" preset on the audio page and the "Native" and "Vivid" colour modes sat in
  half an empty row, which read as a missing option.
- The two hour steppers of a schedule line up with the controls below them: the first one
  starts where the level options start, and the second one ends at the right edge of the
  card. On the keyboard page the level row is part of the same grid; on the eye comfort
  page the captions of a schedule that is off are dimmed together with the steppers
  instead of staying bright next to them.
- Several texts follow the panel's writing rules again, without colons or bracketed
  asides: the battery conclusion line, the four touchpad gesture rows, the result and
  recheck lines of the HONOR services page and the update result of the settings page.
  The high performance switch reads "Enable high performance" like every other switch.
- The gap under the "Reset the position" button on the settings page is the same eight
  points as under every other button that has a line of explanation below it. The
  explanation under the HONOR services buttons is drawn by the shared description label,
  so it wraps like the others.
- The "Office" battery range is highlighted in the same accent as "Home" when it is
  selected. It was the only preset in the panel whose selected colour differed from the
  options next to it.
- The two press sensitivity options no longer repeat the icon of their row caption.
- The "Open the log" button of the About card shares the row with the two update buttons
  where all three fit.

Fixed:

- The colour mode card no longer appears on a machine without an Intel GPU. The tray menu
  already checked for the Intel 3D LUT; the panel page only checked for the calibration
  files, so on another GPU with PC Manager installed every button answered with an error.
- A colour mode that has neither its factory table nor the panel measurement from the ICC
  profile gets no button in the panel or the tray menu. It used to write the identity
  table, so the picture did not change and nothing said why.
- A label that fades in takes the colour set while the fade is under way. Opening the panel
  wrote "sensors not refreshed" and "reading sensors…" a few milliseconds apart, and the
  second one kept the warning colour of the first, which reads as a failure.
- The display page no longer keeps an empty line between the "On AC" row and the "Skip in
  full screen" switch. The notice that says a saved refresh rate is currently unavailable
  takes space only while it has something to say.
- The About card of the settings page no longer keeps an empty line under the update
  buttons. The result of an update check appears there only once there is one.
- Labels that can be switched off are drawn in the muted colour while they are disabled.
  Windows draws a disabled label as a blend of black and the surface, which on the dark
  card is black on dark: the level caption and the hour values of a schedule that is off,
  and the colour temperature caption while eye comfort is off, were nearly invisible.

## Honor MagicBook Helper 2.18.2

Changed:

- The panel and the tray menu say less. Page subtitles are gone, a card description is one
  short sentence or nothing, and the explanations of how a setting works inside (gamma curves,
  the capture APO, ICC files, the names of the four services, QAXDefender.SDK) are no longer
  on screen. "Has no effect with HDR" now appears only when HDR or automatic colour
  management is actually on, instead of in three places at all times.
- One name per thing: "QiAnXin protection" instead of "the HONOR antivirus SDK" / "security
  component", "Colour mode" in the tray menu as on the panel page, "touchscreen" throughout.
- The function-key card no longer explains firmware keys. When no key opens the panel any
  more, a line under the keys says it still opens from the tray menu.

Fixed:

- The two confirmation dialogs on the HONOR services page showed a literal `\n\n` instead
  of a blank line between the question and the note.

## Honor MagicBook Helper 2.18.1

Fixed:

- The driver window sees HONOR's own updates again. The platform answers with packages on
  `update.hihonorcdn.com`, and that host was not on the list of accepted ones, so every
  package the platform offered was thrown away: the check reported "0 updates" and fell back
  to the slower support catalog. The packages were also addressed as a folder instead of
  `<folder>/full/update.zip`, which answers 403, so a download would have failed too.
- The support catalog is no longer skipped just because the platform answered. On the tested
  model the platform lists 9 packages where the catalog has 58, and the BIOS version exists
  only in the catalog; skipping it dropped the BIOS row and a dozen driver versions.
- The driver window colours the version column by state: green when the row is up to date, grey
  when the installed version could not be read, red when HONOR offers a newer package - and the
  legend uses the same three colours. The column used to be neutral apart from the rows with an
  update, and at this size "updated" and "can't check local version" were one shade apart.

## Honor MagicBook Helper 2.18.0

Changed:

- The windows follow the monitor they open on. The application declared itself system-aware,
  so a screen whose scale differs from the main one got a stretched bitmap of the window
  built for the main screen, and the text was soft. It is per-monitor (v2) now. The panel and
  the driver window take the scale of the screen they are about to appear on, not of the
  monitor Windows happened to create the window on - a floating panel that remembers its
  place may belong to another screen than the one under the pointer - and a window dragged to
  a screen of another scale is rebuilt there instead of staying at the size of the previous
  monitor. A driver transfer or a download is not interrupted for that rebuild: it waits
  until the operation ends. On a single screen nothing changes.

Fixed:

- An unhandled error is no longer a silent disappearance. What used to happen is that the
  interface thread showed an English dialog with Continue and Quit and wrote nothing down,
  while an error on a background thread ended the process - the tray icon vanished and the
  log was empty. Both are written to HonorMagicBookHelper.log now; the interface keeps
  running and says so, and an error that does end the process shows a notification first.

## Honor MagicBook Helper 2.17.4

Changed:

- A setting now comes back from the privileged instance up to fifty milliseconds sooner.
  The tray used to poll the settings key every five to fifty milliseconds for the answer;
  it now waits on a registry notification, so the write wakes it instead of it waking itself.
- The sensor snapshot is refreshed by the same privileged instance that applies a setting,
  instead of by another launch a moment later. The values it shows stay right: the fields
  the command just wrote are kept, because the EC may still report the previous ones.
- Measured the packaging against the two alternatives. ReadyToRun inside the compressed
  bundle doubles the start-up of every privileged command, and dropping the compression
  costs 2.2 times the file size for no measured gain, so both were left alone and
  build.ps1 now records the four measurements for the next attempt.

## Honor MagicBook Helper 2.17.3

Changed:

- The tray no longer reads the sensors the moment the pointer crosses its icon. The read
  waits until the pointer has rested there for 400 ms, and then repeats every 30 seconds
  instead of every 10. Each read starts a privileged instance, and crossing the icon on the
  way to something else was starting one for a tooltip nobody looked at.
- Eye comfort waits for the next whole hour, or for the next six-hour e-book block, instead
  of waking every 30 seconds: 2,880 wake-ups a day became a handful, and with no schedule
  it does not wake at all.
- The natural-light rhythm reads the brightness slider over WMI every five seconds instead
  of every second. It still writes only when the computed level changes.
- The driver inventory - the heaviest WMI query in the application - is prefetched on mains
  power only. On battery it waits until the driver window is opened.

## Honor MagicBook Helper 2.17.2

Changed:

- The panel now moves in step with the screen. The slide was driven by a 15-millisecond
  timer while this display refreshes every 8.3, so it could only move on every second or
  third refresh, and a cap of a tenth of the distance per frame turned the decelerating
  curve into a constant 155-pixel stride. It is now driven by the compositor's own frames:
  on this machine the interval went from 18.8 to 8.4 ms, and every frame of the exit
  arrives on time. The entrance has two late intervals out of twenty-eight, both from the
  window's first compositions as it appears.
- Coming up takes 250 ms on an ease-out cubic curve and leaving takes 200 ms on an
  accelerating one. Windows' own flyout curve was tried first for the entrance and dropped:
  it starts vertically, so the first frame alone carried the panel a quarter of the way up.
  The panel is laid out and painted before the clock starts, and the page's own work -
  reading the hardware, the one-second overview sampling - waits until it has settled, so
  the first frames are no longer spent on chores.
- Leaving no longer ends with a snap: the Fluent accelerate curve ends almost vertical and
  carried what was left of the panel off the screen in a single step.

## Honor MagicBook Helper 2.17.1

Fixed:

- The overview no longer stops at "sensors not refreshed" when the panel is opened from a
  function key or from the touchpad gesture. Those paths never touch the tray icon, and
  hovering that icon was the only thing that polled the firmware, so the snapshot was
  usually older than the thirty seconds it is trusted for. The page now asks the tray for a
  read as soon as it appears with a stale snapshot.
- While that read is under way the line under the sensor strip says "reading sensors…" in
  the muted colour. "Sensors not refreshed" in the warning colour is now reserved for a
  read that was refused, timed out, or found no privileged task.

## Honor MagicBook Helper 2.17.0

Added:

- The settings page now owns Windows' dark and light mode, as two buttons under the
  appearance card. They change the taskbar, the Start menu and the other applications,
  which is not what the eye comfort page is about; the panel's own theme stays in the
  same card, one row above.
- A drivers card on the settings page opens the BIOS and driver window, and the last
  operation of the HONOR services page has a card of its own instead of a result box
  inside the services card that also reported the security component.
- HDR and automatic colour management are now detected while the eye comfort page is
  open: the page says the gamma curve will be ignored instead of leaving a switch that
  appears to do nothing.

Changed:

- The rail has nine entries at most: the performance mode became the second card of the
  battery page, colour management became the second card of the display page, and the
  drivers page is gone because it only held an entry button. Both pages were split by
  the order features arrived, not by what a person is trying to do.
- Every card reports its result in the status line at the bottom: "applied" fades after
  two and a half seconds and failures stay with a warning badge. The title value is
  reserved for live state, such as the battery percentage or the refresh rate.
- The settings page is ordered appearance, window, startup and notifications, drivers,
  about. The version appears only in the about card, and resetting the window position
  sits next to the placement choice it belongs to.
- The tray menu no longer carries an always-on-top item: the choice was already on the
  settings page and on the pin in the panel's footer, and it only matters while the panel
  is open.
- Option rows share one grid: five or more choices use equal two-column rows with the
  same gap everywhere. Icons are no longer borrowed from unrelated pages to tell
  options apart (colour modes and audio profiles lost theirs), and the check-for-updates
  button uses a check icon instead of the refresh-rate monitor.
- Every page keeps one content width. The space a vertical scroll bar needs is held free
  while the bar is hidden and given back when it appears, so switching between a short and
  a long page no longer moves the right edge of every card by seventeen points.
- The type scale has a step between the page title and the body text: card titles are 10
  point bold, body text and switches 9.5, descriptions and status lines 9, the page title
  and the value in a tile are unchanged. Previously a card title was the same size as the
  text inside the card.
- The four overview tiles can be reached with Tab and activated with Enter or Space. They
  draw a focus frame, and the arrow that marks a tile as a button appears on focus as well
  as on hover.
- The floating window cannot be made shorter than the rail: its minimum height was 400
  points and the last entries were cut off without a scroll bar.

Fixed:

- The performance tile on the overview opened eye comfort, because the tile held the
  rail position as a number and a page had been inserted before it. Tiles now ask for a
  page by name.
- The display page computed whether refresh-rate switching was possible only when it was
  built, so plugging in an external display left the switch enabled and the title saying
  the internal screen was missing.
- Disabling the HONOR services or the security component now asks for confirmation: a
  single click really terminates processes, and the button sat next to "re-enable" at
  the same size.
- The colour, audio and eye comfort pages no longer leave "applied" in the card title
  forever, and the keyboard page no longer shows the timeout next to the backlight
  level that the next group below already reports.
- The touchscreen has its own card instead of being the third group under the touchpad's
  gestures, and the empty firmware-default hints no longer occupy a row.
- Changing the charge limit or the backlight level left the previous button selected:
  after a successful write the page re-read the cached firmware snapshot, which was still
  the pre-write one and was preferred while fresh, and moved the highlight back. A
  successful write now updates the cached charge thresholds or backlight level, so the
  page, the overview tiles and the tray tooltip agree immediately. A backlight change made
  by the firmware (Fn+Space) is recorded the same way.
- Colour modes could show several buttons selected at once: the captions were separate
  tables and a radio button is only unchecked by the group inside its own container, so
  each group kept its own selection. All modes share one table again; the captions are
  rows that span both columns.

## Honor MagicBook Helper 2.16.0

Added:

- Windows' own dark and light mode as two buttons on the display & eye comfort page: they
  write the two values behind Settings → Personalization → Colors (applications and the
  shell) and broadcast the change, so the taskbar, the Start menu and the open windows
  follow at once instead of at the next sign-in. Writing only the applications value is what
  Windows itself calls "Custom". No administrator rights, no reboot. The same switch is in
  the function-key catalogue as "Windows dark mode".
- The function keys whose action this application performs itself can be given another
  action: F7, F8, F10, F12, Fn+R and the YOYO key, each from a list of twenty - the features
  of this application, the brightness steps, the media keys, lock, screen off, calculator and
  "nothing". The choice applies to the next press without a restart. A key that was not
  changed keeps exactly the action it had before, so an upgrade changes nothing until
  someone chooses.
- Half of that list is not implemented here at all: the volume, media, lock and screen-off
  actions only synthesize the standard Windows key or command and let the system do the
  work, which is why the action list is longer than the feature
  list. The brightness steps go through the same Honor ACPI command the firmware uses, so
  Windows draws its usual on-screen indicator.
- The YOYO key used to do nothing once PC Manager was removed - the firmware reports
  `OemWMIEvent 0x28B` and no software handled it. It is in the same list with "nothing" as its
  default, so the key can be given a purpose without losing that.
- Picking a key's own default again clears the stored value instead of writing it, so a key
  goes back to following the application rather than freezing today's default.

Changed:

- The keys whose values the firmware changes on its own are still absent from the key list:
  brightness (F1/F2), volume, the backlight and the touchpad (F3). The embedded controller
  applies those before any software is told about the press, so only a keyboard filter
  driver could intercept them, and this application installs no drivers. Their actions moved
  into the catalogue instead - that direction only needs the same call the firmware makes.
- The action catalogue is a fixed list rather than "run any program": a launcher would need
  path handling, quoting and failure reporting, which is a feature of its own.

Fixed:

- The function-key buttons could not be clicked: the popup is the tray's own owner-drawn
  menu, and the system asks the window that owns a menu for its item sizes and for the
  painting. The tray answers through its hidden message window; the panel did not, so the
  popup opened as a strip a few pixels wide with nothing that could be chosen. Both windows
  now go through the same handler.
- Every action button was scale² wide: the width helper measured the caption in device
  pixels and the constructor scaled that number once more. On a 225% display a 180-point
  button came out 911 pixels wide, with its label stranded in the middle of the card. The
  helper now answers in design points, which also fixes the same oversize on the battery,
  driver and settings pages.

## Honor MagicBook Helper 2.15.0

Added:

- An audio page with the five speaker presets PC Manager offers: dynamic, movie, music, game
  and call. They are Nahimic audio profiles - the page writes the profile id of the "Default"
  application entry, which is the same value PC Manager writes, and reads that key back
  instead of assuming the click worked.
- The five ids were read off the machine while PC Manager switched modes one by one, and they
  are the complete profile list under the same key, so the mapping is not a guess. The write
  lives under HKLM, so it goes through the privileged task like the other hardware settings and
  costs no UAC prompt; the tray menu carries the same five entries.
- The microphone pickup modes - single person, group and surroundings - are in the same
  page and menu. The value lives in the effects property store of the capture endpoint, which
  is the store the capture APO itself opens; it is reached by activating
  IAudioSystemEffectsPropertyStore with that store's context GUID. Writing it needs no
  administrator rights, and the three modes read back through the same store.
- Each half is gated on its own store, so a machine that has only one of them still gets a
  usable page instead of an empty one.

Changed:

- What the presets sound like is Nahimics business, not this applications: the difference
  between them on this model is small, and the page says which value is stored rather than
  claiming an effect it cannot measure.

Fixed:

- Nothing that existed before.
## Honor MagicBook Helper 2.14.0

Added:

- A display & eye comfort page that covers the useful half of PC Manager's 智慧显示 module:
  a warm eye-care mode, three colour temperature presets, an e-book mode, a comfort display
  mode, the natural-light backlight rhythm, native/sRGB/P3 colour spaces and a whole-hour
  schedule. The same choices are in the tray menu.
- The warm mode writes the display gamma ramp, which every GPU exposes, so it needs neither
  administrator rights nor the privileged task, and the status line shows the driver's real
  answer instead of polling for one. The presets follow PC Manager's own dial: the default
  takes the same 0.91 of blue, the warm end matches its 1, 0.95, 0.86.
- E-book and comfort display go one level deeper: they program the Intel pixel-transformation
  pipeline through the driver's ControlLib.dll, because turning the desktop to paper gray
  needs a 3D LUT and the gamma ramp cannot mix channels. Both use PC Manager's own numbers -
  the four time-of-day matrices and the saturation/gamma pair are plain text in its
  configuration. The two are mutually exclusive: they program the same block. Where no Intel
  3D LUT exists, the card is not built at all.
- A colour management page with all thirteen calibrated modes PC Manager offers plus the
  panel's own gamut, each paired with its ICC profile. Switching rewrites the hardware LUT
  and moves the Windows colour profile together; going back to native restores both the
  factory table and the previous association. The page is not built at all without the OEM
  panel measurement or the Intel 3D LUT.
- Colour space switching writes the panel's own factory table, not a computed one: Windows
  keeps a calibration file per mode in the colour directory (<c>*_display_factory_calibration_N.xml</c>,
  17x17x17 12-bit values plus the measured white point and primaries of this exact unit), and
  that is what PC Manager loads. The table is written verbatim and read back against the file.
  A colorimetric mapping from the ICC primaries stays as a fallback, but it cannot know the
  panel's black level or white balance - the previous version proved that visibly.
- The natural-light rhythm drifts the backlight a few percent up and back over a minute, only
  on AC power or above 60 % battery, and adopts a manual brightness change as the new baseline
  instead of fighting it.
- The curve and the LUT are written again after wake and after any display change, because the
  driver drops both when the mode changes. They are dropped on exit, and the LUT that was in
  the driver before is saved next to the log so that a crash cannot leave the panel in paper
  mode either. With HDR or Windows automatic colour management on, Windows ignores the ramp:
  the page says so and the readback failure is reported instead of a false "applied".

Fixed:

- Switching from one colour mode to another now applies on the click. The driver block keeps
  whatever table was written last, and the service decided whether to write by comparing an
  "is the pipeline on" flag: from one gamut to another the flag was already true, so the
  second click did nothing until native was chosen in between, while the status line still
  said the mode had been switched. The block's contents are now compared as a pair, the gamut
  plus the reading mode, and are rewritten whenever either one differs.
- The curve and the table are written again after wake and after a display change. Both paths
  asked the same "is it on" question, so the reapply was a no-op exactly when the driver had
  thrown both away; they now rewrite unconditionally.

Changed:

- Nothing that existed before: the page is new, and no hardware write path was touched.

## Honor MagicBook Helper 2.13.8

Added:

- The battery card repairs the one Windows service the report needs. A disabled
  Diagnostic Policy Service makes powercfg fail with 0x422, and the card used to name the
  service and leave the person in the Services console - where a disabled service greys
  out "Start" and the startup type cannot be changed without administrator rights. A
  second button under the export button now asks once, sets the service to Automatic and
  starts it through the privileged task, then retries the export in the same click. The
  confirmation says what will change, and nothing is modified without it.

## Honor MagicBook Helper 2.13.7

Changed:

- The settings page moved from the gear at the end of the status bar into the navigation
  rail. The icon-only rail holds nine entries without scrolling in the 620×690 panel, and
  the end of the bar now belongs to the always-on-top pin and the update link.
- The buttons of one row share one width. The pairs were sized by hand - "check" next to
  "install", "disable HONOR services" next to "re-enable" - so every pair stood at two
  different widths, and the row of two options on the touchpad page ended short of the row
  of three above it. The longest caption now decides the width of a row, and a group of
  options fills the column it sits in, so the rows under one caption end on the same edge.
- The sensor strip no longer blinks on every refresh. Its values were drawn with the fade
  the tiles use, and that fade starts by painting the text in the background colour: at one
  refresh per second it is a flicker, so the strip now writes the numbers straight in. The
  tiles keep the fade, they only change when a setting changes.
- The free-space cell names its drive - "C盘可用空间" instead of "可用空间" - because the
  number only helps when it says which volume it belongs to.

Added:

- The battery card exports the native Windows battery report: powercfg /batteryreport
  writes it next to the log with two weeks of history, and the Explorer opens with the file
  selected. The command needs administrator rights, so it goes through the privileged task
  instead of a UAC prompt; it also needs the Diagnostic Policy Service, and when that
  service is disabled the card names it instead of passing on powercfg's 0x422.

## Honor MagicBook Helper 2.13.6

Added:

- The overview shows what the machine is doing, not only what the firmware reports.
  Under the processor and battery temperatures and the fan speeds there is a second row
  read from the operating system: CPU load (in the same cell as the temperature, because
  one number without the other says little), memory in use, free space on the system
  drive and the network rate. All of it is user-mode - no privileged task, no
  administrator rights - so it keeps updating while the firmware snapshot is stale, and
  it is sampled once a second only while the overview is on screen.
- The battery page has a condition card: the share of the design capacity that a full
  charge still holds, with both capacities in Wh. The two classes behind it are readable
  without elevation, unlike the ACPI thermal zones and the storage reliability counters,
  and the result is cached for a minute because it changes over months.

## Honor MagicBook Helper 2.13.5

Changed:

- Installing an update no longer switches to the drivers window. The check already
  answered in place on the settings card, and then the one click that followed it opened
  a window about BIOS and drivers; the download bar now appears under the same line, with
  the percentage, the amount received and the phases that follow it - verifying,
  replacing the file, restarting. The tray menu, the status bar link and the drivers page
  all lead to that card.
- A download that stalls says so. The connection has a two-minute limit for the server to
  answer and the transfer is stopped after a minute without new data, instead of the bar
  sitting at the same percentage until the HTTP client's own ten-minute budget runs out;
  the HTTP timeout itself is reported as a timeout rather than as a cancellation. Only
  one update can run at a time, so a window rebuilt by a language or theme change cannot
  start a second download over the first one's file.

## Honor MagicBook Helper 2.13.4

Fixed:

- Disabling or re-enabling the HONOR services no longer reports a failure it did not
  have. Four services are stopped with a ten-second wait each and their processes are
  swept afterwards, so the command can take about a minute, while the caller waited only
  thirty seconds: it then treated the task as one that never ran, asked for rights again
  and started a second copy of the same command beside the first. Commands that need
  longer than a battery or backlight write now have their own result budget, and the
  scheduled task's own time limit was raised to fit above it.
- A command left in the single hardware slot by an interrupted run no longer blocks
  every later setting. Nothing could clear that value, and an occupied slot is reported
  as "another setting is being applied" rather than falling back to UAC. The slot now
  carries a timestamp, a value older than two minutes is discarded, it is withdrawn if
  a failure happens between writing it and starting the task, and the tray clears it
  once at startup while no other instance can own it.
- The ACPI direct path retries its one-time permission grant instead of staying closed
  for the rest of the session after a single failure. A declined or busy grant used to
  disable the brightness gesture's native OSD and the microphone indicator until the
  application restarted, although the code promised a retry after a few minutes.
- Turning the keyboard schedule on, or changing its hours, while another setting was
  still being applied no longer loses the change. The request is merged and runs as soon
  as the command in flight finishes; before, the timer stayed off until the next wake-up
  or another change.
- The drivers window asks the server again after a cancelled or failed update check. It
  used to replay the cancelled or faulted task on every opening, which showed "checking…"
  or "check failed" with an empty list until the refresh button was pressed.
- The display page builds its two rate rows only when the display reports available
  rates. With an external monitor or projection active it showed the "On battery" and
  "On AC power" captions with an empty strip beside them.
- Choosing a refresh rate in the panel now says what actually happened. A switch that
  the service skipped (feature off, full-screen application, no single internal display)
  or that is already in progress is no longer reported as applied, and a click is no
  longer dropped by the debounce window that exists for power events.
- The driver download staging directory is removed after the package is saved, and what
  an interrupted download leaves behind is swept at startup. The README promised that;
  in practice one package and its extracted tree stayed for every downloaded version.
- Touchpad settings no longer disappear for the rest of the session when HID enumeration
  fails once: a failed enumeration is retried rather than cached as "no touchpad", and a
  device that vanishes in the middle of the enumeration no longer aborts the whole scan.
- The availability probe for a driver package follows the same host rule as the
  download itself, so a link that the download would refuse is no longer shown as an
  available update, and no request goes to a host outside the HONOR domains.
- A page that fails to build no longer leaves the settings page and a navigation item
  lit at the same time, and the item can be clicked again to retry.
- The gear in the panel's status bar is back to the right of the always-on-top icon, as
  the design describes; the docking comment had the order backwards.
- Smaller fixes: closing the drivers window while the list is rebuilt after an import no
  longer touches disposed controls; the backlight schedule no longer writes its own
  level over a manual choice made while the command was in flight; the sensor snapshot
  parser accepts only timestamps a `DateTime` can hold; a model without the performance
  mode command no longer writes an ERROR on every sensor poll; the privileged task is
  registered even when the first elevated command is refused by the hardware; and the
  session language is now honoured by the one message that was still hard-coded in
  Russian.

## Honor MagicBook Helper 2.13.3

Changed:

- The centered panel is a narrow, tall column (620x690) instead of a wide strip (760x470).
  It is summoned against the bottom edge like the Start menu, whose own shape is a column,
  and its pages are read top to bottom: the column shows more of a long page before the
  scroll bar appears. The floating window keeps the wide 760x470 layout.

Fixed:

- A floating window remembers the size it was resized to. The restored size used to be
  capped by the design size (470 points high), so a window the person had made taller came
  back at 470 on the next open. The working area is the only bound now.

## Honor MagicBook Helper 2.13.2

Fixed:

- The docked panel no longer covers the taskbar on its way in or out. The window is
  topmost at rest, so every frame of the slide that crossed the taskbar strip was painted
  over it - most of the taskbar was hidden for about two tenths of a second in both
  directions, and the first frame flashed over it before the movement even started. The
  panel now stays out of the topmost band while it slides and re-enters it once it has
  settled above the edge. This is the layering the Start menu has: the taskbar stays above
  the window being revealed, so the panel looks as if it is pulled out from behind it.

## Honor MagicBook Helper 2.13.1

Fixed:

- A second press of F10, or a second click on the tray icon, closes the panel again. The
  switch recognised an open panel only while WinForms reported it as the active form, and
  Windows hands a tray application the foreground only sometimes: the window could be
  visible and on top - a topmost window cannot be behind anything - while that property
  stayed null. Every press then took the "bring it forward" branch, which changed nothing,
  and the panel could not be dismissed at all. A visible topmost panel now counts as being
  in front.

## Honor MagicBook Helper 2.13.0

Added:

- The panel is docked: centred against the bottom edge of the screen, sliding up when it is
  summoned with F10, a click on the tray icon or the control-center gesture, and sliding back
  down when the same action dismisses it. A docked panel is a fixed size and cannot be moved -
  the title bar drag, Alt+Space and Aero Snap are all refused - so it always comes back to the
  same place. The animation is skipped when Windows animations are turned off.
- The settings page chooses between that placement and the floating window, which can be
  dragged, resized and remembers where it was. The switch applies immediately: the border
  style, the size and the position are decided while the window is built, so it is rebuilt
  the same way a language or theme change rebuilds it.

Changed:

- A panel that has never been positioned opens docked instead of in the bottom-right corner.
  The stored floating position is kept while the panel is docked, so switching back returns
  it to the place it used to have.

## Honor MagicBook Helper 2.12.1

Fixed:

- The icon on a notification card sits in the middle of the card's left edge instead of
  being crammed into the top-left corner, where the rounded corner cut it in half. With a
  message long enough to wrap the icon disappeared behind the text altogether. The card
  measured the icon through `Control.Visible`, which reports the *effective* visibility -
  and a card is laid out while it is still hidden, so the icon always measured as absent:
  no gutter was reserved for it and it was never positioned, so it stayed where it had
  been left, at the window origin.
- A notification card that gets wider for a longer message shows one right edge instead of
  two. Only the strip that the resize exposed was repainted, so the border drawn at the
  previous width stayed inside the new card and the card looked as if a piece had been
  tacked onto its right side. The same could leave an extra horizontal edge under a message
  that wrapped and made the card taller.

## Honor MagicBook Helper 2.12.0

Added:

- A settings page for the application itself, opened by the gear in the status bar. It
  holds the interface language, the theme, always-on-top, autostart, the notification
  cards, the version with a manual update check, the log entry and a way to forget a
  window position that no longer works. Every value on it belongs to this program, so each
  switch applies at once without an administrator prompt.
- The interface language can be switched between English, Russian and Chinese while the
  application runs. A fresh profile still follows Windows, and a Windows language that is
  none of the three still falls back to English - the two rules from before are unchanged,
  the switch only adds a way to override them.
- The theme can be pinned to dark or light. "Match system" is the default, so a person who
  never opens the page keeps the behaviour of the previous builds.
- "Check for updates" asks GitHub and answers on the page: the new version with an install
  button, "the latest version is installed", or "GitHub did not answer". Installing still
  goes through the drivers window, which owns the download bar and the checksum check.
- "Open the log" selects the log file in Explorer, and "Reset the position" forgets the
  stored window bounds for the case where a monitor was unplugged and the panel opens
  where nothing can be clicked.
- The notification cards can be turned off. This is a deliberate trade: the camera and the
  microphone keys have no light of their own, so with the cards off those two switches
  report nothing at all.

Changed:

- Settings is not a ninth entry in the navigation rail. Nine entries did not fit the design
  height of the rail, and the scroll bar that appeared narrowed it from 60 to 43 points,
  which clipped five points off every icon. The gear in the status bar opens the same page,
  and the rail keeps its eight hardware pages.
- The about card stands above the startup switches: the version and the update check are
  looked at from time to time, while the three switches below are set once. At the design
  height the page scrolls, and this is the part that stays visible.
- A manual update check now lights or clears the dot on the tray icon. Before, the drivers
  window was the only place that published its result, so a check from the settings page
  could find a new version while the icon showed none.

Fixed:

- The icon of a status-bar button repaints when its state changes. The always-on-top pin
  kept the colour it had when the window was built until the pointer happened to pass over
  it, because setting the state did not invalidate the control.

## Honor MagicBook Helper 2.11.0

Added:

- The overview page shows live sensor values: CPU temperature, fan speed and battery
  temperature. They were already read for the tray tooltip and only appeared as a line
  of small text on the performance page header, where nobody who was not already on
  that page saw them. The strip shows "sensors not refreshed" when the snapshot is
  stale rather than a value of unknown age.
- Every overview tile now carries a small read-only meter that says where the value
  sits on its scale: the allowed charge range with the current charge marked, the three
  backlight levels, the two refresh rates of the automatic switching and the two
  performance modes.
- The driver window lists its columns under a header row, and the BIOS card says so
  when the device list contains no BIOS entry instead of showing an empty table.

Changed:

- The overview is a 2×2 grid of tiles instead of four status strips in a row. A quarter
  of the window was too narrow for a caption, a value and a line of context: the
  sub-line wrapped and the page stayed three quarters empty.
- A selected choice is drawn with a second hairline just inside its border. At 150 %
  and above a single one-pixel accent border is almost indistinguishable from the
  unselected one, and the faint gradient was the only remaining difference. The fill
  stays neutral, so a group of options still reads as outlines rather than as coloured
  blocks.
- Switch rows of the same group are separated by a hairline, so a column of four
  gestures can be scanned without losing the row.
- Rows that belong to a scale share one caption column across all pages: the touchpad
  captions were 132 points wide and the display ones 96, so the same kind of row
  started at two different positions depending on the page.
- The charge range bar marks both ends of its axis. Without them a band at 95–100 %
  looked the same as one at 40–45 %.
- The battery page states its conclusion in a line with a coloured bar in the colour of
  the selected mode, and the note about where the thresholds live has a card of its
  own. Three lines of identical grey text could not be told apart.
- The navigation rail draws its icons at 24 points instead of 20, with taller entries
  and a wider rail. At 20 points in a 52-point rail the icon read as a decoration
  rather than as the navigation itself.
- Every page has a one-line subtitle again. The old subtitles were dropped for
  restating what the cards below already said; these say what the page is for.
- The always-on-top toggle in the status bar is an icon button. It used to draw the pin
  twice, once as the icon and once as the tick box, and its caption took the width the
  update link needs in a narrowed window.
- In the driver window only the rows that actually have an update are coloured. Every
  up-to-date row used to be painted in the accent as well, so the whole version column
  was green and the row that needed attention had to be found by scanning it.

## Honor MagicBook Helper 2.10.2

Fixed:

- The touchpad corner gesture now minimizes the top-left press and closes the
  top-right press of the foreground window. 2.10.0 only enabled the firmware flag
  (`0E 0A 01`) and its release note said the firmware performs the action, which is
  wrong for two reasons. First, the firmware only reports the press: HONOR PC Manager
  performs the window operation itself in `MagicTouchPadPlugin.dll` (`ULOpermpl.cpp`:
  `GetForegroundWindow`, `IsMainWindow`, `IsMinimizeChildWindows`, `ShowWindow`,
  `PostMessageW`), so with the PC Manager services disabled - the state this helper
  recommends and which the reporter was running - nothing acted on the event. Second,
  the press does not arrive as a `0x0A` event at all: it is reported as `0E 08 00` for
  the top-left corner and `0E 09 00` for the top-right one, captured on a live device
  and identical in every press. The old handler only looked at `0E 0A` and dropped
  these reports as unrecognized.
  The helper now posts `WM_SYSCOMMAND / SC_MINIMIZE` or `WM_CLOSE` itself. Only a
  visible, unowned top-level window with a minimize box is touched, the same filter the
  PC Manager plugin applies, so dialogs, gadgets, the desktop and the helper's own panel
  are left alone.
- Unclassified vendor reports (`0E …`), vendor reports under another report ID and
  collections whose read handle cannot be opened are now written to the log, throttled.
  Without these lines "the firmware reports nothing" and "we listen on the wrong channel"
  could not be told apart, which is exactly how the corner gesture stayed broken.

## Honor MagicBook Helper 2.10.1

Fixed:

- The right-edge two-finger swipe now opens this program's control panel instead of
  HONOR Control Center. While the firmware event source (`0E 09 01`) stays enabled,
  the swipe is received as `0E 0A 03` and passed to the same panel switch as the tray
  icon and F10. The HONOR PC Manager host must not be running: `MBAMessageCenter.exe`
  responds to the same firmware event and would open its own Control Center.

## Honor MagicBook Helper 2.10.0

Added:

- Press sensitivity for the force touchpad: Low / High, written as vendor report
  `0E 01 <0|1>`. HONOR PC Manager exposes the same two levels; the three-level
  "High / Medium / Low" selector belongs to vibration strength, not to press force.
- Control Center gesture: a two-finger swipe left from the right edge, vendor report
  `0E 09 <0|1>`.
- Window close / minimize gesture: press the top-left corner to minimize and the
  top-right corner to close, vendor report `0E 0A <0|1>`. One switch enables both
  corners; the firmware performs the action.
- All three settings are stored next to the existing touchpad values and are
  reapplied after startup, when the touchpad reconnects and after waking from sleep.
  The touchpad page now groups press sensitivity with vibration and shows four
  gesture switches; the tray menu has the same entries.
- Three new self-drawn panel icons: press sensitivity, Control Center and the
  window corner.

The `0x09` and `0x0A` reports were captured from PC Manager. The `0x01` press
sensitivity report is inferred from the same property-ID mapping (sensitivity
`0x2400002` -> `0x01`, vibration `0x2400003` -> the already captured `0x02`);
the touchpad accepts the write, but its force threshold was not independently
measured.

## Honor MagicBook Helper 2.9.0

Fixed:

- Re-enabling HONOR services no longer fails with error 1058 ("the service cannot be
  started because it is disabled"). The start type is now changed through
  `ChangeServiceConfig` in the running Service Control Manager instead of writing
  `HKLM\SYSTEM\CurrentControlSet\Services\…\Start` directly: the SCM keeps its own
  copy of the service record, so the registry write left it believing the service was
  still disabled and the following start was refused. The original `Start` and
  `DelayedAutostart` values are captured before disabling and restored on re-enable.
- A failed enable or disable is reported as a failure instead of a success. The
  privileged command returns a non-zero exit code with the error message when the
  service controller reports failure, and the panel shows "could not be disabled" /
  "could not be re-enabled" instead of "re-enabled (0)". This also stops the UAC
  fallback from re-running a command that had already failed inside the scheduled task.
- Disabling HONOR services removes the remaining PC Manager processes more reliably:
  the process tree is terminated, known components whose module path is inaccessible
  are still attempted, and a final pass catches processes raised by a watcher during
  the sweep. Re-enabling starts GuardService last, so its immediate exit no longer
  adds ten seconds to every re-enable.
- Disabling the separate QiAnXin protection component no longer stops the rest of PC
  Manager. It only touches the `qspublic` directory and terminates the QiAnXin process:
  the SDK service is not stoppable through the SCM, and the previous generic sweep ran
  the core process cleanup as a side effect, taking the tray and its helpers with it.

## Honor MagicBook Helper 2.8.0

Changed:

- Every icon of the control panel is drawn by the application as a vector instead of being
  taken from the Segoe MDL2 Assets font. The panel therefore looks the same on a machine
  where that font is missing, and an icon can now say what a setting is: the keyboard
  backlight has its own keyboard with rays, the haptic strength a contact point with
  waves, the touchscreen a finger on a display, the edge gestures two arrows along the
  edges of a touchpad. The overview is four status tiles instead of a house, the drivers
  page a chip instead of a parcel.
- Switch rows read left to right as icon, name, switch: the row spans the card and the
  track sits at its right edge, so a column of switches lines up instead of starting
  wherever each label ends. The icon takes the accent colour while the switch is on.
- Every option of a choice group carries an icon in front of its label, and the icon
  follows the group: muted while the option is available, the group's own colour while it
  is the selected one. The icon and the text are centred as one block.
- Check boxes, action buttons, labelled rows, the time captions of the backlight schedule
  and the always-on-top switch of the status bar have icons too. The five backlight
  timeouts deliberately have none: they are one scale, and five identical clocks would
  say nothing.
- The icons of the navigation rail are 20 points, everything inline is 16. Both are drawn
  from the same 16-unit grid with a stroke that scales with the icon.

Unchanged: the tray menu, the driver window and the notification card still use the icon
font.

## Honor MagicBook Helper 2.7.0

Changed:

- The control panel is a compact popup now: 760×470 instead of 900×560, opened in the
  bottom-right corner of the working area next to the tray icon. The size and position
  are remembered as before; a size saved by an older build is capped at the new one, so
  the big window does not come back.
- The sidebar is an icon rail 52 points wide; the name of a page appears on hover. The
  two group captions that named the sections became hairlines: at this width a caption
  cannot be shown in three languages without clipping a word.
- Page headers are a title only. The subtitles restated what the cards below say; the
  two that explained something (battery lifespan, performance loudness) moved into the
  card description, the overview hint moved to the line above the status strips.
- Settings that belong together share one card, separated by a hairline: backlight,
  timeout and schedule on the keyboard page; haptics, edge gestures and touchscreen on
  the touchpad page.
- Paddings and gaps are tighter throughout: page 16/10, card 12/8, gap 8, title row 4.
  Every page still fits without a scrollbar at 225 % scaling except the touchpad page,
  which keeps 4 points of slack and scrolls only if a note is added.
- The sentence about sensor polling left the status bar (it is in the README); the bar
  is 26 points high and holds the version, the update link and the always-on-top switch.

## Honor MagicBook Helper 2.6.0

Added:

- The control panel can stay above all other windows. It is on by default: the panel
  is opened with F10 or a click on the icon while something else is on screen, and a
  window that hides behind that work is useless. The switch is in the status bar of
  the panel and in the tray menu; both read and write the same value, and the choice
  is remembered.

Changed:

- The panel window has no minimize and maximize buttons any more, only close: it is
  summoned and dismissed with one key, so a minimized or maximized state had no way
  back. The same entries in the window's system menu are disabled.
- The version label in the status bar takes only the width of its text instead of a
  fixed 240 points, leaving room for the always-on-top switch on a narrow window.
- The driver window follows the panel and opens above it when the panel is on top;
  it does not become a child of the panel, so a driver download survives closing it.

## Honor MagicBook Helper 2.5.0

Changed:

- The driver window is laid out like the control panel: a page header, the BIOS and
  driver lists in cards with a hairline border, a separator under every row, the
  same flat buttons and icon font, and a footer with the serial number and a legend
  of dots. Its distances now scale with the display, and a long list scrolls instead
  of pushing the window past the screen.
- The driver window no longer uses the system progress bar, which was the only light
  control left in a dark window: a thin self-drawn bar takes its place and keeps the
  members the window already used.
- The notification card has a hairline outline, and the messages that report the state
  of a device (microphone, camera, keyboard backlight, performance mode, touchpad,
  refresh rate, touchscreen) carry an icon. Its distances scale with the display.
- The tray menu is drawn by the application: dark surface, accent check marks, hairline
  separators, muted group captions and arrows. The items, their callbacks and the hints
  on hover are unchanged. The frame around the menu is still drawn by the system, so a
  dark menu keeps a light edge.

Fixed:

- The chevron that appears when hovering an overview strip pointed left: the code
  point used for it is a left chevron in Segoe MDL2 Assets.
- Opening the driver window no longer focuses the read-only serial number box and
  selects the whole value.

## Honor MagicBook Helper 2.4.0

Changed:

- Choice groups fill the card: every option gets an equal share of the width. The
  battery modes and the backlight timeouts no longer wrap into 3+1 / 4+1 on a narrow
  window or a high display scale, and the right half of a card is no longer empty.
- On/off settings are switches instead of check boxes: performance mode, touchscreen,
  automatic refresh rate, backlight schedule and the touchpad edge gestures. A square
  with a tick read as one more option to tick rather than "this is on". Only "skip in
  full screen" stays a check box.
- Action buttons (HONOR services, drivers, update) speak the same flat language as the
  choice buttons: a hairline border, a small radius and hover shades. The actions that
  terminate processes or disable protection carry a warning border.
- The four overview strips sit in a card, each with its icon, and show a chevron on
  hover. The note about when sensors refresh moved from the page to the status bar.
- Type scale and spacing: page titles 16 pt, overview values 12 pt, captions 8.5 pt;
  card padding, card spacing and the gap under a card title follow one 4/8/12 scale.
- A choice can carry a second line: the battery modes show the range under the name in
  the caption font instead of one string with a line break in it.
- The charge scale is thicker, has rounded ends and marks the current charge, so "87 %"
  can be read on the axis and not only in the text below it.
- Schedule times use a themed stepper ("− 06:00 +") instead of the system spin box, and
  the labels beside it line up with it.
- The status line carries a badge - a tick for "applied", an exclamation mark for a
  failure - and a failure may wrap to a second line instead of cutting the log path off.
- The sidebar has its own shade and the selected entry is a rounded block; in the light
  theme the selected border is dark enough to see on a white card.

## Honor MagicBook Helper 2.3.0

Added:

- Icons in the sidebar and in the section titles, drawn with the Segoe MDL2
  Assets font that ships with Windows 10 and 11. Nothing is embedded, so a
  machine without that font shows no icons instead of empty boxes.
- The title bar and the scroll bars follow the system theme: a dark panel no
  longer sits inside a light frame. The driver window does the same.
- The control panel remembers its position and size, closes with Escape, and
  carries a status bar with the version and an update button when one is
  available.
- Sidebar groups ("Everyday", "System") replace the bare separator line.
- A command that is still running shows a spinner in its status line. "Applied"
  fades out after two and a half seconds; a failure stays until the next attempt.
- Values that a sensor poll replaces on its own - the overview strips and the
  status at the right of a section title - fade in instead of jumping.

Changed:

- A selected choice has a rounded border that is lighter along its top edge, and
  the groups that are a scale (charge limit, backlight level, haptic strength)
  give each option its own border colour. The fill stays neutral in every case.
- Hover and pressed shades are derived from the surface colour instead of a
  second hand-tuned pair per theme.

## Honor MagicBook Helper 2.2.0

Added:

- Fn+Space now reports the new keyboard backlight level (off, weak, strong)
  with the same card the microphone and camera keys use. The firmware still
  performs the cycle; the application only shows the level the event carries.
- A left click on the tray icon opens the control panel, and another click
  closes it when the window is in front. The right button still opens the tray
  menu; a window that is behind another program is brought forward instead of
  being closed unseen.
- F10 opens and closes the control panel. With HONOR PC Manager installed this
  key opened the manager; the firmware reports it as `OemWMIEvent 0x28A`, the
  same code huawei-wmi maps to `KEY_CONFIG`, so the key is taken over once the
  manager is gone.

Changed:

- Firmware key events that have no handler are logged once per code
  (`Unhandled HONOR WMI event 0x…`), so a key that does nothing on a particular
  model leaves a trace to report.

## Honor MagicBook Helper 2.1.0

Renamed from Honor PC Helper. The window title, dialogs, executable
(`HonorMagicBookHelper.exe`), namespace, settings key, log directory, single
instance mutex, autostart entry and privileged task now all carry the new name.
The hardware layer and every setting behave as before.

There are no installations under the previous name, so no migration code is
included: settings, the autostart entry and the privileged task start under the
new name on first launch, and nothing reads the old names any more.

Changed:

- All source comments are in English now, including the hardware layer that
  came from the upstream project with Russian comments. Code and behaviour were
  not touched by the translation.

## Honor MagicBook Helper 2.0.0

Numbering jumps to 2.0.0. The counter was restarted at 1.0.0, but the upstream
history already uses 1.0.0-1.15.0 as tags, so 1.1.0 and everything after it
collided with a release that points at a June build. 2.x is clear of that range.

Added:

- A control panel window with sidebar navigation: overview, battery, keyboard,
  touchpad/touchscreen, display, performance mode, HONOR services and drivers.
  It opens from the first tray item; the tray menus stay as the quick entry.
  Settings show their result inline (applied, UAC cancelled, hardware refusal,
  busy command slot) instead of dialogs, and hardware failures point at the log.
  The look is flat with 1px card borders; the
  per-page rules and accepted degraded states are in
  `docs/control-panel-design.md`.
- Cards show live state on the right of their title (charge and power state,
  backlight level and timeout, current refresh rate, CPU temperature and fan
  speed), read from the same snapshot the tray tooltip uses. Values the sensors
  have not refreshed yet say so instead of repeating the last number.
- The battery page draws the charge range on a 0-100% scale, so "Office 70-90%"
  is a band you can see rather than a label to decode.
- HONOR services now report what they did: how many services were stopped and
  how many processes were ended, stored in a separate registry value so the
  command protocol and older builds keep working. The panel reads that value
  back and also re-checks the four services from the unprivileged side, so a
  stale report cannot pass for a stopped service.

Fixed:

- The touchscreen switch now turns off the controller (`ACPI\FTSC1000\2`, the
  I2C HID parent) instead of one of its HID collections
  (`HID\FTSC1000&COL01`). Disabling a collection did break touch input, but
  enabling it again only marked that node as working: Windows never
  re-enumerated the collection, so Device Manager showed the device as enabled
  while touch stayed dead, and only a reboot or HONOR PC Manager could bring it
  back. The controller goes away with all of its collections and is rebuilt on
  enable, followed by an explicit `CM_Reenumerate_DevNode` for machines where
  Windows does not create the children by itself. The stored device id is now
  the controller's, under `TouchscreenControllerId`; an older saved collection
  id is simply ignored and resolved again.
- The log now says why the privileged task is unavailable, including the path
  it points at and the path it should point at. Previously a single line meant
  "hardware changes will fall back to an elevation prompt", which looked like
  the app doing nothing when that prompt was dismissed.
- The screen state is read once and shared: the tray tooltip and the panel used
  to derive the backlight level, the charge range and the mode with separate
  rules, which meant two places to fix whenever one of them showed `?`.
- The drivers window and the panel now take their colours from one palette, so
  two windows open side by side no longer differ in background or card colour.

## Honor MagicBook Helper 1.0.0

Version numbering starts over: this repository continues the community build of
Wintego/Honor-PC-Helper, whose last release was 1.15.0, and counts from 1.0.0
from here on. Nothing in the existing feature set is removed by the restart;
the release notes below this section stay as the history of that earlier line.

Changed:

- Application updates are now checked against this repository's releases
  instead of the previous one, so a build downloaded from here keeps updating
  from here.
- The README states where the code comes from: the hardware layer is
  Wintego/Honor-PC-Helper's.

Fixed:

- The pending-command slot is no longer overwritten. An outside writer's command
  used to be lost to the next sensor refresh, and a command replaced mid-flight
  looked like "the task did not respond", which sent the caller to an unexplained
  elevation prompt.

## Honor MagicBook Helper 1.15.0

Added:

- A "HONOR services" submenu with four one-shot actions. "Disable HONOR services"
  stops and disables autostart for MBAMainService, GuardService, OSDServer and
  HnUpdateService (the ones that conflict with this app's own tray/OSD features);
  "Re-enable HONOR services" restores them. Verified against a real installation
  (HONOR PC Manager 20.0.0.60 on a MagicBook Pro 14): these are the exact service
  names and their original Start value is Automatic in all cases, so restoring
  writes back the real original state, not a guess. MBAMainService is stopped
  first because its MBAProcessWatcher child relaunches killed sibling processes.
  Separately, "Disable/Re-enable HONOR's bundled antivirus SDK" controls only
  QAXDefender.SDK (the QiAnXin antivirus component PC Manager ships with) - kept
  apart from the main toggle so that turning off real-time protection is never a
  side effect of disabling the tray/OSD services. Each action asks for elevation
  once, like the other hardware commands; the app itself keeps running unprivileged.
  Uninstalling HONOR PC Manager the normal way remains the more reliable option
  if disabling the services does not fully stop it.
- "Disable HONOR services" now also terminates the processes that outlive their
  services. They are found by install directory, not by name: the roots come from
  the service `ImagePath` values (`C:\Program Files\HONOR` and the OSD folder
  under System32), and every process whose executable sits under one of them is
  killed. A test on the same machine showed why a name list is not enough -
  stopping MBAMainService leaves 13 HONOR processes running, and PC Manager keeps
  spawning more (`AwarenessDecision`, `CollabrativeDecision`, `LinkTurbo`) whose
  files rename themselves on update (`AwarenessDecision.exe202612611…`), so no
  fixed list stays complete. `MBAProcessWatcher` is still killed first, since it
  relaunches its siblings; the result is counted from the state after a second
  pass, not from each individual kill. Three paths are deliberately kept:
  `PCManager\qspublic` (the QiAnXin SDK with its own toggle), `HnLcdEnhancement`
  (display enhancement, unrelated to the tray and OSD, with no service behind it)
  and `Driver` (hardware-side components rather than PC Manager's interface - the
  exception list is built from what has been observed failing, so this one closes
  a whole class of cases in advance). Every stopped process is logged with its
  full path, so a feature that turns out to be broken afterwards can be traced
  back to this sweep. `OSD_Daemon` needs no special case: it exits together with
  osdservice, which was verified on the test machine. The "Disable HONOR services"
  tooltip now says that the action closes processes, not just stops services and
  edits their autostart.

Fixed:

- "Re-enable HONOR services" reported failure when GuardService did not reach
  the Running state within ten seconds. That service starts and stops again right
  away on the tested model, so the timeout is expected; autostart is restored
  either way and the action now succeeds. A service that is simply not installed
  no longer counts as a failure for either direction.
- Settings: if `HKCU\Software\HonorMagicBookHelper` was deleted while the app was
  running, the cached registry handle stayed marked for deletion. Every sensor
  refresh then failed and the tray tooltip fell back to "?" for the backlight and
  charge limit until the app was restarted. The key is now reopened and the
  operation retried once.

Removed:

- The startup deletion of the `BatteryHoldAboveLimit` registry value left behind
  by 1.13.8–1.13.10. It existed only to stop a downgrade to those builds from
  reading the value as "hold enabled"; current builds never read it, so the
  cleanup had nothing left to protect. A downgrade from this release to
  1.13.8–1.13.10 is therefore no longer cleaned up beforehand - that value, if it
  is still in the registry, is left where it is.

## Honor MagicBook Helper 1.14.0

Removed:

- The "Keep the current level above the limit" switch. On the tested MagicBook Pro 14 (BIOS 1.12) the firmware ignores an upper threshold placed above the mode limit and keeps charging, so the feature could not hold the battery at the requested level; it could only turn itself off after detecting the mismatch. The hold timers, outcome checks and plug/unplug hold re-read path are removed with it.
- The legacy `BatteryHoldAboveLimit` registry value is deleted on the first start, and the controller thresholds are restored to the selected mode. This prevents a downgrade to 1.13.8–1.13.10 from reading the old value as enabled.

Unchanged: the four charge limit modes (Disabled, Home 40–70%, Office 70–90%, Travel 95–100%), the resume restore, and the `--set-battery-thresholds` CLI.

## Honor MagicBook Helper 1.13.10

Fixes:

- Charge hold: an outcome check could turn the hold off while another check was still reading the controller. That in-flight check then wrote the hold thresholds again and re-armed the hold, so the switch stayed off while the battery kept charging above the limit. The app now clears the hold state before waiting for the busy check, re-reads the switch after the controller read, and reconciles the thresholds if a write races with the switch being turned off.
- Charge hold: a silent write that the privileged task does not apply now leaves an error in the log instead of failing without a trace.
- Charge hold: when battery telemetry is unavailable during the outcome check, the app logs that the result cannot be verified instead of treating it as "not charging".
- Startup: the privileged task is checked once at startup and an error is logged when background hardware changes will be skipped. Recreating the task still requires the next interactive change, because registering it needs elevation.
- Startup: the controller thresholds are reconciled on every start, so thresholds left by a crashed or aborted hold are restored even when the switch is off.

Known limitation: on the MagicBook Pro 14 (BIOS 1.12) used for testing, the firmware still charges above a held level. The app then turns the hold off and restores the mode limit; it no longer re-arms the hold in a loop.

## Honor MagicBook Helper 1.13.9

Fixes:

- The Fn+P toggle event (WMI `0x2A6`) now reads the current performance mode from the registry instead of a copy cached at startup, so a mode changed from the menu or by the firmware is no longer toggled from stale state.
- Charge limit: a power-source change now re-reads the controller when the hold state did not change, catching thresholds that the firmware silently restored. When the hold state does change (plugging or unplugging the adapter), the app still writes immediately without reading first, preserving the original fast response.
- Driver downloads: removed an unreachable publisher check that only applied to files outside official HONOR hosts. The download URL and every redirect target must already belong to an official HONOR domain; every `.exe` is now checked only for a valid signature. The Chinese, English and Russian READMEs were updated to match.

## Honor MagicBook Helper 1.13.8

Charge limit:

- Added a "Keep the current level above the limit" switch under **Charge
  limit**. On models whose firmware drains the battery down to the limit
  whenever the level is above it, the switch lets the battery stop just short
  of where it is: while the adapter is connected, the upper threshold is set to
  the current level minus 2%, so the battery drains only that far and then
  stays there. The tray tooltip marks this state with "(hold)".
- The threshold is never written equal to the current level: on MagicBook
  Pro 14 (BIOS 1.12) the firmware treats that as a charge to 100%. After each write
  the app watches the battery for three minutes and, if the firmware charges
  above the held level, restores the mode thresholds and turns the switch off.
- The normal thresholds return once the level reaches the limit, the adapter is
  unplugged or the app closes, so charging still stops at the chosen limit.
  Off by default.

Localization:

- Rewrote the Simplified Chinese interface strings and README so they read like
  native Chinese instead of a literal translation. Terminology is now consistent
  across the tray menu, driver window and documentation.
- Behaviour is unchanged.
