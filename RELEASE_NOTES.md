## Honor PC Helper 1.13.7

Stability and reliability release. Most fixes come from a full source review of
the 1.13.6 tree; behaviour on a healthy machine is unchanged.

Fixed:

- Closing the driver window during a package download no longer ends in an
  unhandled "Microsoft .NET" error dialog. The download is cancelled with the
  window and progress is not written to a disposed form.
- A failed self-update in a protected folder now restores the previous exe
  instead of leaving the Run entry pointing at a missing file.
- The background update check keeps its six-hour schedule after a single slow
  GitHub response; only application shutdown stops it.
- Direct Honor ACPI calls no longer disable themselves permanently after an
  unrelated WMI error, and a command rejected by the firmware is reported as a
  failure so brightness falls back to the standard WMI path.
- Unknown command-line arguments are logged and return exit code 2 instead of
  starting a second tray instance or reporting a fake success.
- Wake-up restore runs once per resume instead of twice, and it no longer clears
  a keyboard backlight override made while the restore was running.
- Switching the default microphone now updates the F7 LED immediately.
- Driver scans stop when the window closes, the busy state is no longer cleared
  by a cancelled scan, and stale update links are reset.
- A malformed package URL no longer fails the whole driver check.
- A failed privileged hardware command no longer asks for UAC a second time.
- Driver import/export no longer leaves a hung pnputil process behind, and the
  search button is not left disabled by a cancelled scan.
- Driver package hosts are validated exactly (including redirect targets), and
  archives are limited in entry count and total size before extraction.
- Logging works across the tray process, the scheduled task and the elevated
  instance at the same time.
- Smaller fixes: startup entry follows the actual exe path, battery menu shows
  no selection when the mode is unknown, touchscreen state is reported as
  unknown when the device node cannot be opened, HUNTER mode no longer shows a
  false "performance mode off" card, and notification cleanup is safer.
