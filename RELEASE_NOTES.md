## Honor PC Helper 1.13.8

Charge limit:

- Added a "Keep the current level above the limit" switch under **Charge
  limit**. On models whose firmware drains the battery down to the limit
  whenever the level is above it, the switch raises the upper threshold to the
  current level while the adapter is connected, so the battery neither charges
  nor drains. The tray tooltip marks this state with "(hold)".
- The normal thresholds return once the level reaches the limit, the adapter is
  unplugged or the app closes, so charging still stops at the chosen limit.
  Off by default.

Localization:

- Rewrote the Simplified Chinese interface strings and README so they read like
  native Chinese instead of a literal translation. Terminology is now consistent
  across the tray menu, driver window and documentation.
- Behaviour is unchanged.
