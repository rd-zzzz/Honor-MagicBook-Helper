using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Application state under HKCU\Software\HonorMagicBookHelper.
///
/// The key is opened once and stays open for the whole lifetime of the process:
/// building the tray menu reads a couple dozen values in a row, and opening the key
/// is noticeably more expensive than the read itself. GetValue and SetValue go to
/// the registry every time, so values written by the privileged instance of
/// the application are visible immediately - the exchange via PendingHardwareCommand is built on that.
/// </summary>
internal static class HardwareSettings
{
    private const string RegistryPath = @"Software\HonorMagicBookHelper";
    private const string KeyboardBacklightValue = "KeyboardBacklightLevel";
    private const string PreferredKeyboardBacklightValue = "PreferredKeyboardBacklightLevel";
    private const string KeyboardBacklightTimeoutValue = "KeyboardBacklightTimeout";
    private const string FnLockValue = "FnLockMode";
    private const string PreferredFnLockValue = "PreferredFnLockMode";
    private const string FnLockSupportedValue = "FnLockSupported";
    private const string LidOpenPowerOnValue = "LidOpenPowerOn";
    private const string LidOpenPowerOnSupportedValue = "LidOpenPowerOnSupported";
    private const string WinKeyLockModeValue = "WinKeyLockMode";
    private const string WinKeyLastDisabledModeValue = "WinKeyLastDisabledMode";
    private const string WinKeyToggleShortcutEnabledValue = "WinKeyToggleShortcutEnabled";
    private const ushort DefaultBacklightTimeout = 60;
    private const string PerformanceModeValue = "PerformanceModeActive";
    private const string PreferredPerformanceModeValue = "PreferredPerformanceModeActive";
    private const string HunterModeValue = "HunterModeActive";
    private const string BatteryProtectionValue = "BatteryProtectionMode";
    private const string PreferredBatteryProtectionValue = "PreferredBatteryProtectionMode";
    private const string OneTimeFullChargeRestoreValue = "OneTimeFullChargeRestoreMode";
    private const string OneTimeFullChargeBootStampValue = "OneTimeFullChargeBootStamp";
    private const string BacklightScheduleEnabledValue = "BacklightScheduleEnabled";
    private const string BacklightOnHourValue = "BacklightOnHour";
    private const string BacklightOffHourValue = "BacklightOffHour";
    private const string BacklightScheduleLevelValue = "BacklightScheduleLevel";
    private const string TouchpadHapticsValue = "TouchpadHapticsLevel";
    private const string TouchpadPressureValue = "TouchpadPressureSensitivity";
    private const string TouchpadEdgeGesturePrefix = "TouchpadEdgeGesture.";
    private const string HotkeyBindingPrefix = "Hotkey.";
    private const string RefreshRateSwitchValue = "RefreshRateSwitch";
    private const string BatteryRefreshRateValue = "BatteryRefreshRate";
    private const string AcRefreshRateValue = "AcRefreshRate";
    private const string SkipFullScreenRefreshRateValue = "SkipRefreshRateInFullScreen";
    private const string ExternalBrightnessSyncValue = "ExternalBrightnessSync";
    private const string EyeCareEnabledValue = "EyeCareEnabled";
    private const string EyeCareTemperatureValue = "EyeCareTemperature";
    private const string EyeCareScheduleEnabledValue = "EyeCareScheduleEnabled";
    private const string EyeCareOnHourValue = "EyeCareOnHour";
    private const string EyeCareOffHourValue = "EyeCareOffHour";
    private const string EyeCareNaturalLightValue = "EyeCareNaturalLight";
    private const string EyeCareColorModeValue = "EyeCareColorMode";
    private const string EyeCareColorSpaceValue = "EyeCareColorSpace";
    private const uint DefaultBatteryRefreshRate = 60;
    private const uint DefaultAcRefreshRate = 120;
    private const string PendingHardwareCommandValue = "PendingHardwareCommand";
    private const string PendingHardwareCommandStampValue = "PendingHardwareCommandStamp";
    private const string HardwareCommandResultValue = "HardwareCommandResult";
    private const string HonorServiceActionResultValue = "HonorServiceActionResult";
    private const string HonorServiceStartStateValue = "HonorServiceStartState";
    private const string HonorCoreServicesDisabledValue = "HonorCoreServicesDisabled";
    private const string HonorSecurityServicesDisabledValue = "HonorSecurityServicesDisabled";
    private const string HonorCoreServicesChangedValue = "HonorCoreServicesChanged";
    private const string HonorSecurityServicesChangedValue = "HonorSecurityServicesChanged";
    private const string SensorSnapshotValue = "SensorSnapshot";
    private const string HardwareCapabilityCacheValue = "HardwareCapabilityCache";
    private const string OverviewTilesValue = "OverviewTiles";
    private const string ControlPanelBoundsValue = "ControlPanelBounds";
    private const string ControlPanelTopMostValue = "ControlPanelTopMost";
    private const string ControlPanelPlacementValue = "ControlPanelPlacement";
    private const string InterfaceLanguageValue = "InterfaceLanguage";
    private const string ThemeModeValue = "ThemeMode";
    private const string WallpaperSyncValue = "WallpaperSync";
    private const string WallpaperLightValue = "WallpaperLight";
    private const string WallpaperDarkValue = "WallpaperDark";
    private const string NotificationsEnabledValue = "NotificationsEnabled";
    private const string FunctionHotkeysEnabledValue = "FunctionHotkeysEnabled";
    private const string StartupDefaultAppliedValue = "StartupDefaultApplied";
    private const string PrivilegedTaskVersionValue = "PrivilegedTaskVersion";
    private const string LastChargerWattsValue = "LastChargerWatts";
    private const string KeepAwakeDurationValue = "KeepAwakeDuration";
    private const string KeepAwakeStopOnUnplugValue = "KeepAwakeStopOnUnplug";
    private const string WindowsPowerModeAutoSwitchValue = "WindowsPowerModeAutoSwitch";
    private const string WindowsPowerModeOnBatteryValue = "WindowsPowerModeOnBattery";
    private const string WindowsPowerModeOnAcValue = "WindowsPowerModeOnAc";
    private const string WindowsPowerModeBeforePerformanceValue = "WindowsPowerModeBeforePerformance";
    private const string LowBatteryAlertEnabledValue = "LowBatteryAlertEnabled";
    private const string LowBatteryAlertPercentValue = "LowBatteryAlertPercent";
    private const string LowPowerChargerAlertEnabledValue = "LowPowerChargerAlertEnabled";
    private const string CallNoiseReductionPreferredValue = "CallNoiseReductionPreferred";
    private const string CurrentStateRevisionValue = "CurrentStateRevision";

    // Access comes from the UI thread, background tasks and the WMI event handler,
    // so access to the shared key is serialized.
    private static readonly Lock Gate = new();
    private static RegistryKey? _key;
    private static bool _deleted;
    private static int _fnLockPreferenceGeneration;
    private static int _performancePreferenceGeneration;
    private static int _batteryPreferenceGeneration;
    private static int _backlightPreferenceGeneration;
    private static int _autoPowerModeGeneration;

    internal static int FnLockPreferenceGeneration => Volatile.Read(ref _fnLockPreferenceGeneration);
    internal static int PerformancePreferenceGeneration => Volatile.Read(ref _performancePreferenceGeneration);
    internal static int BatteryPreferenceGeneration => Volatile.Read(ref _batteryPreferenceGeneration);
    internal static int BacklightPreferenceGeneration => Volatile.Read(ref _backlightPreferenceGeneration);
    internal static int AutoPowerModeGeneration => Volatile.Read(ref _autoPowerModeGeneration);

    internal static void BumpBatteryPreferenceGeneration()
        => Interlocked.Increment(ref _batteryPreferenceGeneration);

    /// <summary>
    /// Cross-process monotonic counter bumped on firmware hotkey events so an in-flight
    /// sensor read cannot overwrite a newer event-driven state with stale EC samples.
    /// </summary>
    internal static int CurrentStateRevision => ReadInt(CurrentStateRevisionValue) ?? 0;

    internal static void BumpCurrentStateRevision()
    {
        lock (Gate)
        {
            Retry(key =>
            {
                var next = (key.GetValue(CurrentStateRevisionValue) as int? ?? 0) + 1;
                key.SetValue(CurrentStateRevisionValue, next, RegistryValueKind.DWord);
            });
        }
    }

    // Called only under Gate.
    private static RegistryKey Key() => _key ??= Registry.CurrentUser.CreateSubKey(RegistryPath, true);

    /// <summary>
    /// A read-only handle on the same key, for the caller that wants to be woken by a write
    /// instead of polling for it: every privileged answer arrives as one. A separate handle
    /// rather than the cached one, so a notification cannot interact with the handle the
    /// whole process reads and writes through.
    /// </summary>
    internal static RegistryKey? OpenForNotification()
    {
        lock (Gate)
        {
            if (_deleted)
                return null;
        }
        return Registry.CurrentUser.OpenSubKey(RegistryPath);
    }

    /// <summary>
    /// Removes the whole key, for the uninstall cleanup. It has to be the last thing the
    /// process does with the settings: <see cref="Retry{T}"/> normally recreates the key on
    /// the next access, so once this runs a flag prevents late background threads from
    /// recreating it during shutdown.
    /// </summary>
    internal static void DeleteAll()
    {
        lock (Gate)
        {
            _deleted = true;
            _key?.Dispose();
            _key = null;
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, throwOnMissingSubKey: false);
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not remove the settings key", exception);
            }
        }
    }

    /// <summary>
    /// Registry access with recovery after the key has been deleted.
    ///
    /// The key is opened once and lives for the whole session, but an external program -
    /// a registry cleaner, an installer, a manual settings reset - may delete
    /// it from under the running application. The open handle then becomes
    /// marked for deletion: reads return nothing, and writes fail with
    /// IOException "an invalid operation was attempted on a registry key marked
    /// for deletion". Without a retry the tooltip would show "?" until the application
    /// is restarted, and the sensor poll would not run at all, so the very first
    /// failure drops the handle and repeats the access against the new key.
    /// </summary>
    private static T Retry<T>(Func<RegistryKey, T> action)
    {
        if (_deleted)
            return default!;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return action(Key());
            }
            catch (Exception) when (attempt == 0)
            {
                _key?.Dispose();
                _key = null;
            }
        }
    }

    private static void Retry(Action<RegistryKey> action)
    {
        if (_deleted)
            return;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                action(Key());
                return;
            }
            catch (Exception) when (attempt == 0)
            {
                _key?.Dispose();
                _key = null;
            }
        }
    }

    internal readonly record struct TooltipState(
        string? SensorSnapshot,
        bool PerformanceModeActive,
        bool HunterModeActive,
        KeyboardBacklightLevel? KeyboardBacklight,
        BatteryProtectionMode? BatteryProtection);

    /// <summary>Reads everything the tray tooltip needs in a single pass.</summary>
    internal static TooltipState ReadTooltipState()
    {
        lock (Gate)
        {
            return Retry(key => new TooltipState(
                key.GetValue(SensorSnapshotValue) as string,
                key.GetValue(PerformanceModeValue) as int? is { } performance && performance != 0,
                key.GetValue(HunterModeValue) as int? is { } hunter && hunter != 0,
                ParseEnum<KeyboardBacklightLevel>(key.GetValue(KeyboardBacklightValue) as string),
                ParseEnum<BatteryProtectionMode>(key.GetValue(BatteryProtectionValue) as string)));
        }
    }

    internal static string? SensorSnapshot
    {
        get => ReadString(SensorSnapshotValue);
        set => WriteString(SensorSnapshotValue, value);
    }

    internal static string? HardwareCapabilityCache
    {
        get => ReadString(HardwareCapabilityCacheValue);
        set => WriteString(HardwareCapabilityCacheValue, value);
    }

    internal static void RewriteHardwareCapabilityCache(Func<string?, string?> update)
    {
        lock (Gate)
        {
            Retry(key =>
            {
                var current = key.GetValue(HardwareCapabilityCacheValue) as string;
                var next = update(current);
                if (next is null || string.Equals(next, current, StringComparison.Ordinal))
                    return;
                key.SetValue(HardwareCapabilityCacheValue, next, RegistryValueKind.String);
            });
        }
    }

    internal static string? OverviewTilesRaw
    {
        get => ReadString(OverviewTilesValue);
        set => WriteString(OverviewTilesValue, value);
    }

    // Acquire before Gate and only for synchronous registry operations. This lock
    // must never span a WMI call, UI notification or await.
    private static readonly Mutex SnapshotMutex = new(false, @"Local\HonorMagicBookHelper.SensorSnapshot");

    internal readonly struct SnapshotLease : IDisposable
    {
        public void Dispose() => SnapshotMutex.ReleaseMutex();
    }

    internal static SnapshotLease LockSnapshot()
    {
        try
        {
            if (!SnapshotMutex.WaitOne(5000))
                throw new TimeoutException("Timed out waiting for the sensor snapshot lock");
        }
        catch (AbandonedMutexException) { }
        return new SnapshotLease();
    }

    internal static void RewriteSensorSnapshot(Func<string?, string?> update)
    {
        SnapshotLease lease;
        try
        {
            lease = LockSnapshot();
        }
        catch (TimeoutException exception)
        {
            // A successful hardware write must not be reported as failed just because the
            // cross-process snapshot patch could not be applied in time.
            AppLog.Error("Could not acquire the sensor snapshot lock; skipping the rewrite", exception);
            return;
        }

        using (lease)
        lock (Gate)
        {
            Retry(key =>
            {
                var current = key.GetValue(SensorSnapshotValue) as string;
                var next = update(current);
                if (next is null || string.Equals(next, current, StringComparison.Ordinal))
                    return;
                key.SetValue(SensorSnapshotValue, next, RegistryValueKind.String);
            });
        }
    }

    /// <summary>
    /// Position and size of the control panel as "X,Y,W,H". Stored as one string
    /// rather than four values: they are only ever read and written together, and a
    /// half-written set would open the window in a mixed state.
    /// </summary>
    internal static string? ControlPanelBounds
    {
        get => ReadString(ControlPanelBoundsValue);
        set => WriteString(ControlPanelBoundsValue, value);
    }

    /// <summary>
    /// Keep the panel above other windows. On by default: the panel is summoned
    /// with F10 or a click on the icon while something else is on screen, and a
    /// window that immediately hides behind the work in progress is useless.
    /// </summary>
    internal static bool ControlPanelTopMost
    {
        get => ReadInt(ControlPanelTopMostValue) is not { } value || value != 0;
        set => WriteInt(ControlPanelTopMostValue, value ? 1 : 0);
    }

    /// <summary>
    /// Centred against the bottom edge, or a free window that remembers where it was.
    /// Docked is the default: a panel summoned by one key belongs to a predictable place,
    /// not to wherever a drag left it. The stored bounds are kept while the panel is docked,
    /// so switching back to a floating window returns it to the place it used to have.
    /// </summary>
    internal static ControlPanelPlacement ControlPanelPlacement
    {
        get => ReadEnum<ControlPanelPlacement>(ControlPanelPlacementValue) ?? ControlPanelPlacement.Docked;
        set => WriteEnum<ControlPanelPlacement>(ControlPanelPlacementValue, value);
    }

    /// <summary>
    /// The interface language chosen in the settings page. null - nothing has been chosen,
    /// the system language applies. The absence of a value is meaningful here: it is what
    /// keeps a person who never opened the settings page on the language of their Windows.
    /// </summary>
    internal static AppLanguage? InterfaceLanguage
    {
        get => ReadEnum<AppLanguage>(InterfaceLanguageValue);
        set => WriteEnum<AppLanguage>(InterfaceLanguageValue, value);
    }

    /// <summary>
    /// Dark, light or whatever the system uses. Defaults to the system: that is the
    /// behaviour the application had before the settings page existed.
    /// </summary>
    internal static AppThemeMode ThemeMode
    {
        get => ReadEnum<AppThemeMode>(ThemeModeValue) ?? AppThemeMode.System;
        set => WriteEnum<AppThemeMode>(ThemeModeValue, value);
    }

    /// <summary>
    /// Whether the desktop picture follows the Windows light and dark mode. Off by default:
    /// nothing of this application's should change what the desktop looks like until the
    /// person asks for it.
    /// </summary>
    internal static bool WallpaperSyncEnabled
    {
        get => ReadInt(WallpaperSyncValue) is { } value && value != 0;
        set => WriteInt(WallpaperSyncValue, value ? 1 : 0);
    }

    /// <summary>The picture for the light mode, null until one has been picked.</summary>
    internal static string? WallpaperLightPath
    {
        get => ReadString(WallpaperLightValue) is { Length: > 0 } path ? path : null;
        set => WriteString(WallpaperLightValue, value);
    }

    /// <summary>The picture for the dark mode, null until one has been picked.</summary>
    internal static string? WallpaperDarkPath
    {
        get => ReadString(WallpaperDarkValue) is { Length: > 0 } path ? path : null;
        set => WriteString(WallpaperDarkValue, value);
    }

    /// <summary>
    /// Whether a key press is reported by a card in the corner of the screen. On by default:
    /// the camera and microphone keys have no light of their own, so silencing the card
    /// would leave those two switches with no feedback at all.
    /// </summary>
    internal static bool NotificationsEnabled
    {
        get => ReadInt(NotificationsEnabledValue) is not { } value || value != 0;
        set => WriteInt(NotificationsEnabledValue, value ? 1 : 0);
    }

    /// <summary>
    /// Whether this app reacts to HONOR WMI function keys (F3, F7, F8, F10, F12, YOYO,
    /// Fn+R) and shows pop-up cards for firmware-handled keys (Fn+P, Fn+Space). Turning
    /// it off lets PC Manager handle those shortcuts without duplicate toggles or cards,
    /// while still syncing performance-mode and backlight state silently.
    /// </summary>
    internal static bool FunctionHotkeysEnabled
    {
        get => ReadInt(FunctionHotkeysEnabledValue) is not { } value || value != 0;
        set => WriteInt(FunctionHotkeysEnabledValue, value ? 1 : 0);
    }

    /// <summary>
    /// Tracks whether the one-time default autostart registration has already been evaluated,
    /// so turning autostart off later (or disabling it in Task Manager) is never overwritten.
    /// </summary>
    internal static bool StartupDefaultApplied
    {
        get => ReadInt(StartupDefaultAppliedValue) is { } value && value != 0;
        set => WriteInt(StartupDefaultAppliedValue, value ? 1 : 0);
    }

    /// <summary>
    /// Schema version of the registered privileged scheduled task settings, so an already
    /// elevated task instance can self-upgrade outdated settings without raising a UAC prompt.
    /// </summary>
    internal static int PrivilegedTaskVersion
    {
        get => ReadInt(PrivilegedTaskVersionValue) ?? 0;
        set => WriteInt(PrivilegedTaskVersionValue, value);
    }

    /// <summary>
    /// Transient handoff slot for the one-shot --read-charger-watts privileged query;
    /// cleared immediately after reading so no stale wattage lingers in the registry.
    /// </summary>
    internal static int? LastChargerWatts
    {
        get => ReadInt(LastChargerWattsValue);
        set => WriteInt(LastChargerWattsValue, value);
    }

    internal static string? PendingHardwareCommand
    {
        get => ReadString(PendingHardwareCommandValue);
        set => WriteString(PendingHardwareCommandValue, value);
    }

    /// <summary>
    /// Environment.TickCount64 of the moment the command was written into the slot.
    /// A separate value rather than a fourth field of the command: the three-field
    /// format is also read by older builds that would reject an extra separator.
    /// </summary>
    internal static long? PendingHardwareCommandStamp
    {
        get => long.TryParse(ReadString(PendingHardwareCommandStampValue),
            System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
        set => WriteString(PendingHardwareCommandStampValue,
            value?.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Result of the privileged instance's last command: request number and code.</summary>
    internal static string? HardwareCommandResult
    {
        get => ReadString(HardwareCommandResultValue);
        set => WriteString(HardwareCommandResultValue, value);
    }

    /// <summary>
    /// Result of the last HONOR services action: time, target, number of services
    /// and processes. A separate value, not a field of the command result: the
    /// format of the latter is also read by older builds that do not know about the new field.
    /// </summary>
    internal static string? HonorServiceActionResult
    {
        get => ReadString(HonorServiceActionResultValue);
        set => WriteString(HonorServiceActionResultValue, value);
    }

    /// <summary>
    /// Start type and delayed-autostart flag of each HONOR service captured
    /// before this application disabled it, as "name=start,delayed;...".
    /// Restoring the captured value (instead of a hard-coded Automatic) keeps
    /// Manual or delayed services exactly as PC Manager installed them.
    /// </summary>
    internal static string? HonorServiceStartState
    {
        get => ReadString(HonorServiceStartStateValue);
        set => WriteString(HonorServiceStartStateValue, value);
    }

    /// <summary>
    /// True once "disable HONOR services" has actually disabled a core service and saved its
    /// start state. Kept separate from QiAnXin protection so disabling one group never causes
    /// the other group's manually disabled services to be re-enabled on a missing record.
    /// </summary>
    internal static bool HonorCoreServicesDisabledByHelper
    {
        get => ReadInt(HonorCoreServicesDisabledValue) is { } value && value != 0;
        set => WriteInt(HonorCoreServicesDisabledValue, value ? 1 : 0);
    }

    /// <summary>
    /// True once "disable QiAnXin protection" has actually disabled a security service and
    /// saved its start state. See <see cref="HonorCoreServicesDisabledByHelper"/>.
    /// </summary>
    internal static bool HonorSecurityServicesDisabledByHelper
    {
        get => ReadInt(HonorSecurityServicesDisabledValue) is { } value && value != 0;
        set => WriteInt(HonorSecurityServicesDisabledValue, value ? 1 : 0);
    }

    /// <summary>
    /// Semicolon-separated core service names whose start type the helper actually changed.
    /// A pre-existing manual disable is not recorded here, so losing the saved start state
    /// for one service still leaves another manually disabled service alone.
    /// </summary>
    internal static string? HonorCoreServicesChangedByHelper
    {
        get => ReadString(HonorCoreServicesChangedValue);
        set => WriteString(HonorCoreServicesChangedValue, value);
    }

    /// <summary>
    /// Per-service changed names for QiAnXin protection; see
    /// <see cref="HonorCoreServicesChangedByHelper"/>.
    /// </summary>
    internal static string? HonorSecurityServicesChangedByHelper
    {
        get => ReadString(HonorSecurityServicesChangedValue);
        set => WriteString(HonorSecurityServicesChangedValue, value);
    }

    internal static bool BacklightScheduleEnabled
    {
        get => ReadInt(BacklightScheduleEnabledValue) is { } value && value != 0;
        set => WriteInt(BacklightScheduleEnabledValue, value ? 1 : 0);
    }

    internal static int BacklightOnHour
    {
        get => ReadInt(BacklightOnHourValue) ?? 18;
        set => WriteInt(BacklightOnHourValue, Math.Clamp(value, 0, 23));
    }

    internal static int BacklightOffHour
    {
        get => ReadInt(BacklightOffHourValue) ?? 6;
        set => WriteInt(BacklightOffHourValue, Math.Clamp(value, 0, 23));
    }

    /// <summary>Level applied during the active schedule window.</summary>
    internal static KeyboardBacklightLevel BacklightScheduleLevel
    {
        get => ReadEnum<KeyboardBacklightLevel>(BacklightScheduleLevelValue) ?? KeyboardBacklightLevel.Low;
        set => WriteEnum<KeyboardBacklightLevel>(BacklightScheduleLevelValue, value);
    }

    /// <summary>
    /// Mode currently in the EC. The value is re-read on every sensor
    /// poll, so firmware that forgets the thresholds will overwrite it.
    /// </summary>
    internal static BatteryProtectionMode? BatteryProtection
    {
        get => ReadEnum<BatteryProtectionMode>(BatteryProtectionValue);
        set => WriteEnum(BatteryProtectionValue, value);
    }

    /// <summary>
    /// Mode the person selected in the menu. The sensor poll leaves it alone -
    /// it is the mode the thresholds return to after wake-up.
    /// </summary>
    internal static BatteryProtectionMode? PreferredBatteryProtection
    {
        get => ReadEnum<BatteryProtectionMode>(PreferredBatteryProtectionValue);
        set
        {
            lock (Gate)
            {
                Retry(key =>
                {
                    if (value is null)
                        key.DeleteValue(PreferredBatteryProtectionValue, throwOnMissingValue: false);
                    else
                        key.SetValue(PreferredBatteryProtectionValue, value.Value.ToString(), RegistryValueKind.String);
                });
                _batteryPreferenceGeneration++;
            }
        }
    }

    /// <summary>
    /// Carries over the choice made before the separate value existed: on the first
    /// launch of a new build, BatteryProtectionMode holds the last mode
    /// the user saw in the menu.
    /// </summary>
    internal static void SeedPreferredBatteryProtection()
    {
        lock (Gate)
        {
            Retry(key =>
            {
                if (key.GetValue(PreferredBatteryProtectionValue) is not null)
                    return;
                if (key.GetValue(BatteryProtectionValue) is string current)
                    key.SetValue(PreferredBatteryProtectionValue, current, RegistryValueKind.String);
            });
        }
    }

    /// <summary>
    /// Level currently in the EC. Re-read on every sensor poll, so firmware that resets
    /// the backlight on cold boot will overwrite it.
    /// </summary>
    internal static KeyboardBacklightLevel? KeyboardBacklight
    {
        get => ReadEnum<KeyboardBacklightLevel>(KeyboardBacklightValue);
        set => WriteEnum(KeyboardBacklightValue, value);
    }

    /// <summary>
    /// Level the person selected in the UI or via Fn+Space. Sensor polls leave it alone,
    /// so startup and post-wake restoration return the backlight to the user's choice.
    /// </summary>
    internal static KeyboardBacklightLevel? PreferredKeyboardBacklight
    {
        get => ReadEnum<KeyboardBacklightLevel>(PreferredKeyboardBacklightValue);
        set
        {
            lock (Gate)
            {
                Retry(key =>
                {
                    if (value is null)
                        key.DeleteValue(PreferredKeyboardBacklightValue, throwOnMissingValue: false);
                    else
                        key.SetValue(PreferredKeyboardBacklightValue, value.Value.ToString(), RegistryValueKind.String);
                });
                _backlightPreferenceGeneration++;
            }
        }
    }

    /// <summary>
    /// Carries over the backlight choice made before the separate value existed so the
    /// first startup sensor poll cannot erase it.
    /// </summary>
    internal static void SeedPreferredKeyboardBacklight()
    {
        lock (Gate)
        {
            Retry(key =>
            {
                if (key.GetValue(PreferredKeyboardBacklightValue) is not null)
                    return;
                if (key.GetValue(KeyboardBacklightValue) is string current)
                    key.SetValue(PreferredKeyboardBacklightValue, current, RegistryValueKind.String);
            });
        }
    }

    internal static bool HasStoredKeyboardBacklightTimeout
        => ReadInt(KeyboardBacklightTimeoutValue) is >= 0 and <= ushort.MaxValue;

    /// <summary>
    /// Backlight auto-off timeout in seconds; 0 - do not turn off.
    /// If the user has not chosen anything, the default applies - 1 minute.
    /// </summary>
    internal static ushort KeyboardBacklightTimeout
    {
        get => ReadInt(KeyboardBacklightTimeoutValue) is { } value and >= 0 and <= ushort.MaxValue
            ? (ushort)value
            : DefaultBacklightTimeout;
        set => WriteInt(KeyboardBacklightTimeoutValue, value);
    }

    /// <summary>
    /// Switching the refresh rate to follow the power source.
    ///
    /// Off by default: the application changes the display mode only after
    /// the person has chosen that in the menu. The downside is that on a fresh
    /// installation the item looks inactive until it is turned on.
    /// </summary>
    internal static bool RefreshRateSwitch
    {
        get => ReadInt(RefreshRateSwitchValue) is { } value && value != 0;
        set => WriteInt(RefreshRateSwitchValue, value ? 1 : 0);
    }

    internal static bool HasStoredBatteryRefreshRate
        => ReadInt(BatteryRefreshRateValue) is >= 0;

    internal static bool HasStoredAcRefreshRate
        => ReadInt(AcRefreshRateValue) is >= 0;

    /// <summary>Refresh rate on battery, Hz. 0 - do not switch.</summary>
    internal static uint BatteryRefreshRate
    {
        get => ReadInt(BatteryRefreshRateValue) is int value and >= 0
            ? (uint)value
            : DefaultBatteryRefreshRate;
        set => WriteInt(BatteryRefreshRateValue, (int)value);
    }

    /// <summary>Refresh rate on AC power, Hz. 0 - do not switch.</summary>
    internal static uint AcRefreshRate
    {
        get => ReadInt(AcRefreshRateValue) is int value and >= 0
            ? (uint)value
            : DefaultAcRefreshRate;
        set => WriteInt(AcRefreshRateValue, (int)value);
    }

    /// <summary>
    /// Resolves the battery target against the panel's actual rates: when unset, picks the
    /// rate closest to 60 Hz instead of forcing 60 onto e.g. 48/90 Hz panels.
    /// </summary>
    internal static uint ResolveBatteryRefreshRate(IReadOnlyList<uint> available)
    {
        if (HasStoredBatteryRefreshRate)
            return BatteryRefreshRate;
        return available.Count > 0
            ? RefreshRateController.Nearest(available, DefaultBatteryRefreshRate)
            : DefaultBatteryRefreshRate;
    }

    /// <summary>
    /// Resolves the AC target against the panel's actual rates: when unset, picks the
    /// panel's highest supported rate (90/120/144/165/240 Hz...) instead of hardcoding 120 Hz.
    /// </summary>
    internal static uint ResolveAcRefreshRate(IReadOnlyList<uint> available)
    {
        if (HasStoredAcRefreshRate)
            return AcRefreshRate;
        return available.Count > 0 ? available[^1] : DefaultAcRefreshRate;
    }

    /// <summary>
    /// Do not touch the refresh rate while a full-screen application is on screen: switching
    /// the mode rips a frame out of the game and restarts video output.
    /// </summary>
    internal static bool SkipRefreshRateInFullScreen
    {
        get => ReadInt(SkipFullScreenRefreshRateValue) is not { } value || value != 0;
        set => WriteInt(SkipFullScreenRefreshRateValue, value ? 1 : 0);
    }

    internal static bool ExternalBrightnessSync
    {
        get => ReadInt(ExternalBrightnessSyncValue) is { } value && value != 0;
        set => WriteInt(ExternalBrightnessSyncValue, value ? 1 : 0);
    }

    /// <summary>
    /// The eye-care mode. Off by default: a tinted screen is a visible change the application
    /// must be asked for, not one it applies on first start.
    /// </summary>
    internal static bool EyeCareEnabled
    {
        get => ReadInt(EyeCareEnabledValue) is { } value && value != 0;
        set => WriteInt(EyeCareEnabledValue, value ? 1 : 0);
    }

    /// <summary>Colour temperature preset, see <see cref="EyeCareTemperature"/>.</summary>
    internal static EyeCareTemperature EyeCareTemperature
    {
        get => ReadEnum<EyeCareTemperature>(EyeCareTemperatureValue) is { } value
               && Enum.IsDefined(value)
            ? value
            : EyeCareTemperature.Standard;
        set => WriteEnum<EyeCareTemperature>(EyeCareTemperatureValue, value);
    }

    internal static bool EyeCareScheduleEnabled
    {
        get => ReadInt(EyeCareScheduleEnabledValue) is { } value && value != 0;
        set => WriteInt(EyeCareScheduleEnabledValue, value ? 1 : 0);
    }

    internal static int EyeCareOnHour
    {
        get => ReadInt(EyeCareOnHourValue) ?? 19;
        set => WriteInt(EyeCareOnHourValue, Math.Clamp(value, 0, 23));
    }

    internal static int EyeCareOffHour
    {
        get => ReadInt(EyeCareOffHourValue) ?? 7;
        set => WriteInt(EyeCareOffHourValue, Math.Clamp(value, 0, 23));
    }

    /// <summary>The backlight rhythm: a flat minute-by-minute variation of the panel brightness.</summary>
    internal static bool EyeCareNaturalLight
    {
        get => ReadInt(EyeCareNaturalLightValue) is { } value && value != 0;
        set => WriteInt(EyeCareNaturalLightValue, value ? 1 : 0);
    }

    /// <summary>
    /// E-book or comfort display, one at a time: both program the same 3D LUT, so a single
    /// value keeps "two modes on" from ever being representable.
    /// </summary>
    internal static EyeCareColorMode EyeCareColorMode
    {
        get => ReadEnum<EyeCareColorMode>(EyeCareColorModeValue) is { } value
               && Enum.IsDefined(value)
            ? value
            : EyeCareColorMode.Off;
        set => WriteEnum<EyeCareColorMode>(EyeCareColorModeValue, value);
    }

    /// <summary>Native, sRGB or P3 - the gamut the panel is asked to reproduce.</summary>
    internal static EyeCareColorSpace EyeCareColorSpace
    {
        get => ReadEnum<EyeCareColorSpace>(EyeCareColorSpaceValue) is { } value
               && Enum.IsDefined(value)
            ? value
            : EyeCareColorSpace.Native;
        set => WriteEnum<EyeCareColorSpace>(EyeCareColorSpaceValue, value);
    }

    /// <summary>Fn Lock mode currently reported by the EC.</summary>
    internal static FnLockMode? FnLock
    {
        get => ReadEnum<FnLockMode>(FnLockValue) is { } value && Enum.IsDefined(value) ? value : null;
        set => WriteEnum(FnLockValue, value);
    }

    /// <summary>
    /// Fn Lock mode chosen by the user. Sensor polls leave it alone so models whose EC
    /// resets the INVR flag on reboot or sleep can restore it.
    /// </summary>
    internal static FnLockMode? PreferredFnLock
    {
        get => ReadEnum<FnLockMode>(PreferredFnLockValue) is { } value && Enum.IsDefined(value) ? value : null;
        set
        {
            lock (Gate)
            {
                Retry(key =>
                {
                    if (value is null)
                        key.DeleteValue(PreferredFnLockValue, throwOnMissingValue: false);
                    else
                        key.SetValue(PreferredFnLockValue, value.Value.ToString(), RegistryValueKind.String);
                });
                _fnLockPreferenceGeneration++;
            }
        }
    }

    internal static void SeedPreferredFnLock()
    {
        lock (Gate)
        {
            Retry(key =>
            {
                if (key.GetValue(PreferredFnLockValue) is not null)
                    return;
                if (key.GetValue(FnLockValue) is string current)
                    key.SetValue(PreferredFnLockValue, current, RegistryValueKind.String);
            });
        }
    }

    /// <summary>
    /// Cached result of probing BIOS WMI GFRS (0x0604) in the privileged sensor read:
    /// null until probed, true when supported, false when BIOS rejects the command.
    /// </summary>
    internal static bool? FnLockSupported
    {
        get => ReadInt(FnLockSupportedValue) is { } value ? value != 0 : null;
        set => WriteInt(FnLockSupportedValue, value is { } supported ? (supported ? 1 : 0) : null);
    }

    /// <summary>Whether BIOS "Power on when lid opens" is currently enabled.</summary>
    internal static bool? LidOpenPowerOn
    {
        get => ReadInt(LidOpenPowerOnValue) is { } value ? value != 0 : null;
        set => WriteInt(LidOpenPowerOnValue, value is { } enabled ? (enabled ? 1 : 0) : null);
    }

    /// <summary>
    /// Cached result of probing BIOS WMI 0x1E06 (lid-open power-on) in the privileged sensor read:
    /// null until probed, true when supported, false when BIOS rejects the command.
    /// </summary>
    internal static bool? LidOpenPowerOnSupported
    {
        get => ReadInt(LidOpenPowerOnSupportedValue) is { } value ? value != 0 : null;
        set => WriteInt(LidOpenPowerOnSupportedValue, value is { } supported ? (supported ? 1 : 0) : null);
    }

    internal static TouchpadHapticsLevel? TouchpadHaptics
    {
        get => ReadEnum<TouchpadHapticsLevel>(TouchpadHapticsValue);
        set => WriteEnum(TouchpadHapticsValue, value);
    }

    /// <summary>
    /// Press sensitivity of the force touchpad. null - the user has not chosen a level,
    /// the firmware default applies (PC Manager shows High on a fresh profile).
    /// </summary>
    internal static TouchpadPressureSensitivity? TouchpadPressure
    {
        get => ReadEnum<TouchpadPressureSensitivity>(TouchpadPressureValue);
        set => WriteEnum(TouchpadPressureValue, value);
    }

    /// <summary>
    /// The action a function key was given. null - the key still does what it did before
    /// the mapping existed; an unreadable value falls back to the same default instead of
    /// leaving the key dead.
    /// </summary>
    internal static HotkeyAction? GetHotkeyBinding(HotkeyKey key)
        => ReadEnum<HotkeyAction>(HotkeyBindingPrefix + key);

    internal static void SetHotkeyBinding(HotkeyKey key, HotkeyAction? action)
        => WriteEnum(HotkeyBindingPrefix + key, action);

    internal static bool PerformanceModeActive
    {
        get => ReadInt(PerformanceModeValue) is { } value && value != 0;
        set => WriteInt(PerformanceModeValue, value ? 1 : 0);
    }

    /// <summary>
    /// User's manual performance mode choice when automatic Windows power mode switching
    /// is off. Sensor polls leave it alone so startup can restore it on AC power.
    /// </summary>
    internal static bool? PreferredPerformanceMode
    {
        get => ReadInt(PreferredPerformanceModeValue) is { } value ? value != 0 : null;
        set
        {
            lock (Gate)
            {
                Retry(key =>
                {
                    if (value is null)
                        key.DeleteValue(PreferredPerformanceModeValue, throwOnMissingValue: false);
                    else
                        key.SetValue(PreferredPerformanceModeValue, value.Value ? 1 : 0, RegistryValueKind.DWord);
                });
                _performancePreferenceGeneration++;
            }
        }
    }

    internal static void SeedPreferredPerformanceMode()
    {
        lock (Gate)
        {
            Retry(key =>
            {
                if (key.GetValue(PreferredPerformanceModeValue) is not null)
                    return;
                // Do not infer a manual preference from PerformanceModeActive while automatic
                // Windows power mode switching owns performance mode.
                if (key.GetValue(WindowsPowerModeAutoSwitchValue) is int autoSwitch && autoSwitch != 0)
                    return;
                if (key.GetValue(PerformanceModeValue) is int current)
                    key.SetValue(PreferredPerformanceModeValue, current != 0 ? 1 : 0, RegistryValueKind.DWord);
            });
        }
    }

    /// <summary>
    /// HUNTER mode, the third mode of gaming models. Only
    /// HONOR PC Manager enables it; the application shows the mode but does not switch it.
    /// </summary>
    internal static bool HunterModeActive
    {
        get => ReadInt(HunterModeValue) is { } value && value != 0;
        set => WriteInt(HunterModeValue, value ? 1 : 0);
    }

    /// <summary>
    /// Non-null while "charge to 100% once" is active: stores the limit to restore when the
    /// adapter is unplugged or on the next boot after shutdown.
    /// </summary>
    internal static BatteryProtectionMode? OneTimeFullChargeRestoreMode
    {
        get => ReadEnum<BatteryProtectionMode>(OneTimeFullChargeRestoreValue);
        set => WriteEnum(OneTimeFullChargeRestoreValue, value);
    }

    internal static string? OneTimeFullChargeBootStamp
    {
        get => ReadString(OneTimeFullChargeBootStampValue);
        set => WriteString(OneTimeFullChargeBootStampValue, value);
    }

    internal static KeepAwakeDuration KeepAwakeDuration
    {
        get => ReadEnum<KeepAwakeDuration>(KeepAwakeDurationValue) ?? KeepAwakeDuration.Indefinite;
        set => WriteEnum<KeepAwakeDuration>(KeepAwakeDurationValue, value);
    }

    internal static bool KeepAwakeStopOnUnplug
    {
        get => ReadInt(KeepAwakeStopOnUnplugValue) is not 0;
        set => WriteInt(KeepAwakeStopOnUnplugValue, value ? 1 : 0);
    }

    internal static bool WindowsPowerModeAutoSwitch
    {
        get => ReadInt(WindowsPowerModeAutoSwitchValue) is { } value && value != 0;
        set
        {
            WriteInt(WindowsPowerModeAutoSwitchValue, value ? 1 : 0);
            Interlocked.Increment(ref _autoPowerModeGeneration);
        }
    }

    internal static WindowsPowerMode WindowsPowerModeOnBattery
    {
        // High performance requires AC power, so battery auto-switch never holds BestPerformance.
        get => ReadEnum<WindowsPowerMode>(WindowsPowerModeOnBatteryValue) switch
        {
            WindowsPowerMode.BestPowerEfficiency => WindowsPowerMode.BestPowerEfficiency,
            WindowsPowerMode.Balanced => WindowsPowerMode.Balanced,
            WindowsPowerMode.BestPerformance => WindowsPowerMode.Balanced,
            _ => WindowsPowerMode.BestPowerEfficiency
        };
        set
        {
            WriteEnum<WindowsPowerMode>(
                WindowsPowerModeOnBatteryValue,
                value == WindowsPowerMode.BestPerformance ? WindowsPowerMode.Balanced : value);
            Interlocked.Increment(ref _autoPowerModeGeneration);
        }
    }

    internal static WindowsPowerMode WindowsPowerModeOnAc
    {
        get => ReadEnum<WindowsPowerMode>(WindowsPowerModeOnAcValue) ?? WindowsPowerMode.Balanced;
        set
        {
            WriteEnum<WindowsPowerMode>(WindowsPowerModeOnAcValue, value);
            Interlocked.Increment(ref _autoPowerModeGeneration);
        }
    }

    internal static WindowsPowerMode? WindowsPowerModeBeforePerformance
    {
        get => ReadEnum<WindowsPowerMode>(WindowsPowerModeBeforePerformanceValue) is { } value
            && value != WindowsPowerMode.BestPerformance
            ? value
            : null;
        set => WriteEnum<WindowsPowerMode>(
            WindowsPowerModeBeforePerformanceValue,
            value is { } mode && mode != WindowsPowerMode.BestPerformance ? mode : null);
    }

    internal static bool LowBatteryAlertEnabled
    {
        get => ReadInt(LowBatteryAlertEnabledValue) is { } value && value != 0;
        set => WriteInt(LowBatteryAlertEnabledValue, value ? 1 : 0);
    }

    internal static int LowBatteryAlertPercent
    {
        get => ReadInt(LowBatteryAlertPercentValue) is { } value && value is 15 or 20 or 25 ? value : 20;
        set => WriteInt(LowBatteryAlertPercentValue, value is 15 or 20 or 25 ? value : 20);
    }

    internal static bool LowPowerChargerAlertEnabled
    {
        get => ReadInt(LowPowerChargerAlertEnabledValue) is { } value && value != 0;
        set => WriteInt(LowPowerChargerAlertEnabledValue, value ? 1 : 0);
    }

    internal static bool? DecodeCallNoiseReductionPreferred(int? raw)
        => raw is { } value ? value != 0 : null;

    internal static int? EncodeCallNoiseReductionPreferred(bool? value)
        => value.HasValue ? (value.Value ? 1 : 0) : null;

    /// <summary>
    /// User's chosen call noise reduction state, null until explicitly toggled here.
    /// Replayed on audio output device changes without overriding hardware on fresh install.
    /// </summary>
    internal static bool? CallNoiseReductionPreferred
    {
        get => DecodeCallNoiseReductionPreferred(ReadInt(CallNoiseReductionPreferredValue));
        set => WriteInt(CallNoiseReductionPreferredValue, EncodeCallNoiseReductionPreferred(value));
    }

    internal static WinKeyLockMode WinKeyLockMode
    {
        get => ReadEnum<WinKeyLockMode>(WinKeyLockModeValue) ?? WinKeyLockMode.Normal;
        set => WriteEnum<WinKeyLockMode>(WinKeyLockModeValue, value);
    }

    internal static WinKeyLockMode WinKeyLastDisabledMode
    {
        get => ReadEnum<WinKeyLockMode>(WinKeyLastDisabledModeValue) is WinKeyLockMode.BlockStandalone
            ? WinKeyLockMode.BlockStandalone
            : WinKeyLockMode.BlockAll;
        set => WriteEnum<WinKeyLockMode>(
            WinKeyLastDisabledModeValue,
            value == WinKeyLockMode.BlockStandalone ? WinKeyLockMode.BlockStandalone : WinKeyLockMode.BlockAll);
    }

    internal static bool WinKeyToggleShortcutEnabled
    {
        get => ReadInt(WinKeyToggleShortcutEnabledValue) is not { } value || value != 0;
        set => WriteInt(WinKeyToggleShortcutEnabledValue, value ? 1 : 0);
    }

    /// <summary>
    /// State of the edge gesture. null - the user has not changed it,
    /// the firmware default applies (the gesture is on).
    /// </summary>
    internal static bool? GetTouchpadEdgeGesture(TouchpadEdgeGesture gesture)
        => ReadInt(TouchpadEdgeGesturePrefix + gesture) is { } value ? value != 0 : null;

    internal static void SetTouchpadEdgeGesture(TouchpadEdgeGesture gesture, bool? enabled)
        => WriteInt(TouchpadEdgeGesturePrefix + gesture, enabled.HasValue ? enabled.Value ? 1 : 0 : null);

    private static string? ReadString(string name)
    {
        lock (Gate)
            return Retry(key => key.GetValue(name) as string);
    }

    private static void WriteString(string name, string? value)
    {
        lock (Gate)
        {
            Retry(key =>
            {
                if (value is null)
                    key.DeleteValue(name, false);
                else
                    key.SetValue(name, value, RegistryValueKind.String);
            });
        }
    }

    private static int? ReadInt(string name)
    {
        lock (Gate)
            return Retry(key => key.GetValue(name) as int?);
    }

    private static void WriteInt(string name, int? value)
    {
        lock (Gate)
        {
            Retry(key =>
            {
                if (value is null)
                    key.DeleteValue(name, false);
                else
                    key.SetValue(name, value.Value, RegistryValueKind.DWord);
            });
        }
    }

    private static T? ReadEnum<T>(string name) where T : struct, Enum
        => ParseEnum<T>(ReadString(name));

    private static void WriteEnum<T>(string name, T? value) where T : struct, Enum
        => WriteString(name, value?.ToString());

    internal static T? ParseEnum<T>(string? value) where T : struct, Enum
        => value is not null && !value.Contains(',') && Enum.TryParse<T>(value, out var parsed)
            && Enum.IsDefined(parsed) ? parsed : null;
}
