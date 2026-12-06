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
