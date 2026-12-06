## Honor PC Helper 1.13.10

Fixes:

- Charge hold: an outcome check could turn the hold off while another check was still reading the controller. That in-flight check then wrote the hold thresholds again and re-armed the hold, so the switch stayed off while the battery kept charging above the limit. The app now clears the hold state before waiting for the busy check, re-reads the switch after the controller read, and reconciles the thresholds if a write races with the switch being turned off.
- Charge hold: a silent write that the privileged task does not apply now leaves an error in the log instead of failing without a trace.
- Charge hold: when battery telemetry is unavailable during the outcome check, the app logs that the result cannot be verified instead of treating it as "not charging".
- Startup: the privileged task is checked once at startup and an error is logged when background hardware changes will be skipped. Recreating the task still requires the next interactive change, because registering it needs elevation.
- Startup: the controller thresholds are reconciled on every start, so thresholds left by a crashed or aborted hold are restored even when the switch is off.

Known limitation: on the MagicBook Pro 14 (BIOS 1.12) used for testing, the firmware still charges above a held level. The app then turns the hold off and restores the mode limit; it no longer re-arms the hold in a loop.

## Honor PC Helper 1.13.9

Fixes:

- The Fn+P toggle event (WMI `0x2A6`) now reads the current performance mode from the registry instead of a copy cached at startup, so a mode changed from the menu or by the firmware is no longer toggled from stale state.
- Charge limit: a power-source change now re-reads the controller when the hold state did not change, catching thresholds that the firmware silently restored. When the hold state does change (plugging or unplugging the adapter), the app still writes immediately without reading first, preserving the original fast response.
- Driver downloads: removed an unreachable publisher check that only applied to files outside official HONOR hosts. The download URL and every redirect target must already belong to an official HONOR domain; every `.exe` is now checked only for a valid signature. The Chinese, English and Russian READMEs were updated to match.

## Honor PC Helper 1.13.8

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
