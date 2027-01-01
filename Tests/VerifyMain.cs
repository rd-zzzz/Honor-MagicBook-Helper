namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static int _passed;
    private static string _currentSuite = "Setup";

    [STAThread]
    private static int Main()
    {
        try
        {
            AppLog.UseDirectory(Path.Combine(AppContext.BaseDirectory, "logs"));
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            WindowsFormsSynchronizationContext.AutoInstall = false;
            VerifySuites();
            Console.WriteLine($"ALL {_passed} VERIFICATION SUITES PASSED.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"[FAIL] {_currentSuite} after {_passed} passed suites");
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void VerifySuites()
    {
        Run("Verification.LogIsolation", VerifyLogIsolation);

        // Audio
        Run("CallNoisePersistence.PreferenceLifecycle", VerifyPreferenceLifecycle);
        Run("CallNoisePersistence.WriteOrdering", VerifyWriteOrdering);
        Run("CallNoisePersistence.DeferredReplay", VerifyDeferredReplay);
        Run("CallNoiseReduction.RpcRequests", VerifyRpcRequests);
        Run("CallNoiseReduction.DeviceCapabilities", VerifyDeviceCapabilities);
        Run("CallNoiseReduction.MalformedJson", VerifyMalformedJson);
        Run("CallNoiseReduction.SupportProbes", VerifySupportProbes);
        Run("CallNoiseReduction.DownlinkModes", VerifyDownlinkModes);
        Run("CallNoiseReduction.ProbeClassification", VerifyProbeClassification);
        Run("CallNoiseReduction.ReadSharing", VerifyReadSharing);
        Run("CallNoiseReduction.ProbeRetries", VerifyProbeRetries);
        Run("CallNoiseSyncService.Scheduling", VerifyCallNoiseSyncScheduling);
        Run("CallNoiseSyncService.SystemTimer", VerifyCallNoiseSyncSystemTimer);
        Run("AudioDiagnostics.Classification", VerifyAudioDiagnostics);
        Run("Microphone.ToggleReconciliation", VerifyToggleReconciliation);
        Run("Microphone.ProbeReconciliation", VerifyProbeReconciliation);
        Run("SenaryMicrophoneBackends", VerifySenaryMicrophoneBackends);
        Run("ForteMediaMicrophoneBackend", VerifyForteMediaMicrophoneBackend);
        Run("ReadConcurrency.TimeoutAndReentry", VerifyTimeoutAndReentry);
        Run("ReadConcurrency.CallNoiseToggleRead", VerifyCallNoiseToggleRead);
        Run("ReadConcurrency.MicMuteReadBurst", VerifyMicMuteReadBurst);
        Run("Speaker.ProfileRollback", VerifyProfileRollback);
        Run("Speaker.DtsRecovery", VerifyDtsRecovery);
        Run("Speaker.SpeakerProtocols", VerifySpeakerProtocols);
        Run("Speaker.BackendSelection", VerifyBackendSelection);
        Run("Speaker.NahimicWrites", VerifyNahimicWrites);

        // ControlPanel
        Run("ControlPanelForm.TryResolvePageShortcut", VerifyPageShortcuts);
        Run("ControlPanelForm.ShouldSaveBounds", VerifyShouldSaveBounds);
        Run("Controls.Accessibility", VerifyControlAccessibility);
        Run("Controls.HourStepperSizing", VerifyHourStepperSizing);
        Run("Controls.ContrastAndAccessibility", VerifyContrastAndAccessibility);
        Run("OverviewPage.SensorHint", VerifySensorHint);
        Run("Layout.ScalingAndBounds", VerifyScalingAndBounds);
        Run("Layout.TitleScaling", VerifyTitleScaling);
        Run("Motion.NavPill", VerifyNavPillMotion);
        Run("NavItem.SelectionFade", VerifyNavSelectionFade);
        Run("Metrics.PanelDensity", VerifyPanelDensity);
        Run("OverviewTileLayout.AdaptiveGrid", VerifyAdaptiveTileGrid);
        Run("Notifications.AccentAndMotion", VerifyAccentAndMotion);
        Run("OverviewRefresh.SnapshotFreshness", VerifySnapshotFreshness);
        Run("Overview.TouchscreenShortcut", () => VerifyTouchscreenTileReplacement().GetAwaiter().GetResult());
        Run("OverviewTiles.AnimationExpiry", VerifyAnimationExpiry);
        Run("OverviewTiles.OverviewTilePersistence", VerifyOverviewTilePersistence);
        Run("OverviewTiles.OverviewTileCatalog", VerifyOverviewTileCatalog);
        Run("OverviewTiles.OverviewTileMoves", VerifyOverviewTileMoves);
        Run("OverviewTiles.OverviewTileCycles", VerifyOverviewTileCycles);

        // Display
        Run("BrightnessRhythm.Scheduling", VerifyBrightnessRhythm);
        Run("Brightness.ProbeOrdering", VerifyProbeOrdering);
        Run("Brightness.DdcOutcomes", VerifyDdcOutcomes);
        Run("Calibration.ReadRequests", VerifyReadRequests);
        Run("Calibration.RestoreFiles", VerifyRestoreFiles);
        Run("RefreshRateController", VerifyRefreshRates);
        Run("DisplayColorProfile.Directory", VerifyColorDirectory);
        Run("DisplayColorProfile", VerifyColorProfile);
        Run("Color.LutBackup", VerifyLutBackup);
        Run("Color.GammaAndRefresh", VerifyGammaAndRefresh);
        Run("DisplayColorProfile.EdidFallbackAndPriority", VerifyEdidFallbackAndPriority);
        Run("Wallpaper.SyncGates", VerifySyncGates);
        Run("WhitePoint.GamutReadback", VerifyGamutReadback);
        Run("WhitePoint.DisplayIdentity", VerifyDisplayIdentity);
        Run("WhitePoint.BackupStorage", VerifyBackupStorage);
        Run("WhitePoint.BackupMatching", VerifyBackupMatching);

        // Drivers
        Run("DriverUpdateService.HostAndVersions", VerifyDriverHostAndVersions);
        Run("DriverManagerForm.HaveComponentIdsChanged", VerifyDriverComponentDiff);
        Run("Catalog.SupportTies", VerifySupportTies);
        Run("Catalog.PlatformCoverage", VerifyPlatformCoverage);
        Run("Catalog.PlaceholderCoverage", VerifyPlaceholderCoverage);
        Run("Catalog.SourceStatus", VerifySourceStatus);
        Run("Catalog.UiStatus", VerifyUiStatus);
        Run("Catalog.BranchSelection", VerifyBranchSelection);
        Run("Catalog.InstalledDevices", VerifyInstalledDevices);
        Run("Catalog.SerialConsent", VerifySerialCatalog);
        Run("Catalog.SerialSummary", VerifySerialSummary);
        Run("Catalog.BiosGate", VerifyBiosCatalogGate);
        Run("Catalog.BoardTemplates", VerifyBoardTemplates);
        Run("DriverUpdateService.MraCatalogAndBoundaries", VerifyMraCatalogAndBoundaries);
        Run("Transfer.ArchivePaths", VerifyArchivePaths);
        Run("Transfer.OwnershipAndResults", VerifyOwnershipAndResults);
        Run("Transfer.ExportProgress", VerifyExportProgress);
        Run("Transfer.TransferLifecycle", VerifyTransferLifecycle);
        Run("DriverTransferService.ZipLimitsAndRoundTrip", VerifyDriverZipLimitsAndRoundTrip);

        // Hardware
        Run("BatteryProtectionController", VerifyBatteryProtection);
        Run("Battery.ChargerPolicy", VerifyChargerPolicy);
        Run("Battery.ReportPaths", VerifyReportPaths);
        Run("Battery.RestoreGeneration", VerifyRestoreGeneration);
        Run("Battery.RelativeCapacity", VerifyRelativeCapacity);
        Run("DeviceState.BatteryPercent", VerifyBatteryPercent);
        Run("BatteryCapacityReader.ParseBatteryInformation", VerifyBatteryCapacityIoctl);
        Run("PowerAlertService.ChargerEvents", VerifyChargerEventAlerts);
        Run("HardwareCapabilities.CoreVisibility", VerifyCoreVisibility);
        Run("HardwareCapabilities.PolicyAndPersistence", VerifyHardwareCapabilities);
        Run("WinKeyHookFilter", VerifyWinKeyHookFilter);
        Run("Keyboard.MuteIndicator", VerifyMuteIndicator);
        Run("Keyboard.FirmwareEvents", VerifyFirmwareEvents);
        Run("Keyboard.ModeTransitions", VerifyModeTransitions);
        Run("Keyboard.ScheduleEdges", VerifyScheduleEdges);
        Run("Keyboard.ScheduleFeedback", VerifyScheduleFeedback);
        Run("Keyboard.ScheduleRecovery", VerifyScheduleRecovery);
        Run("KeyboardBacklightController.FallbackForError", VerifyBacklightFallback);
        Run("Keyboard.BacklightScheduleRecovery", VerifyBacklightScheduleRecovery);
        Run("MagneticCamera.CameraMuteAvailability", VerifyCameraMuteAvailability);
        Run("MagneticCameraPolicy.Transitions", VerifyMagneticCameraPolicy);
        Run("LidOpenPowerOnController", VerifyLidOpenPowerOn);
        Run("PrivilegedHardware.ResumeAndPatch", VerifyPrivilegedResumeAndPatch);
        Run("PrivilegedCommands.SlotConflicts", VerifySlotConflicts);
        Run("PrivilegedCommands.ArgumentValidation", VerifyArgumentValidation);
        Run("PrivilegedCommands.TaskReadiness", VerifyTaskReadiness);
        Run("PrivilegedCommands.RecordedPermissions", VerifyRecordedPermissions);
        Run("SelfTest.ShortUsernames", VerifyShortUsernames);
        Run("SelfTest.ReportSafety", VerifyReportSafety);
        Run("SelfTest.ReportCleanup", VerifyReportCleanup);
        Run("SelfTest.ControlReport", VerifyControlReport);
        Run("SelfTest.SanitizedIds", VerifySanitizedIds);
        Run("HardwareSelfTestService.EnhancedReportAndRedaction", VerifyEnhancedSelfTest);
        Run("HardwareSensorSnapshot", VerifySensorSnapshot);
        Run("ResilientWmiWatcher.Backoff", VerifyWmiBackoff);
        Run("Sensors.WatcherRecovery", VerifyWatcherRecovery);
        Run("Sensors.SamplingGaps", VerifySamplingGaps);
        Run("Sensors.ModeReconciliation", VerifyModeReconciliation);
        Run("HardwareSensors.NormalizeFanRpm", VerifyFanRpmFilter);
        Run("Touchpad.DevicePaths", VerifyDevicePaths);
        Run("Touchpad.ReadOnlyCandidates", VerifyReadOnlyTouchpads);
        Run("Touchpad.Discovery", VerifyDiscovery);
        Run("Touchpad.CornerActions", VerifyCornerActions);
        Run("Touchpad.CapabilityChanges", VerifyCapabilityChanges);
        Run("Touchscreen.DeviceStatus", VerifyDeviceStatus);
        Run("WakeRecovery.CommandResults", VerifyWakeCommandResults);
        Run("WakeRecoveryPolicy.RetriesAndGuards", VerifyWakeRecoveryPolicy);

        // Infrastructure
        Run("Build.SourceExclusions", VerifySourceExclusions);
        Run("HonorServices.StatusMessages", VerifyStatusMessages);
        Run("HonorServices.LegacyOwnership", VerifyLegacyOwnership);
        Run("HonorServices.RestoreSummary", VerifyRestoreSummary);
        Run("HonorServices.RestoreGuards", VerifyRestoreGuards);
        Run("HonorServices.StopConfirmation", VerifyStopConfirmation);
        Run("HonorServices.ProcessIdentity", VerifyProcessIdentity);
        Run("HonorServices.RestoreStartTypes", VerifyRestoreStartTypes);
        Run("KeepAwake.Expiration", VerifyExpiration);
        Run("Logging.RotationRollback", VerifyRotationRollback);
        Run("Startup.StartupApproval", VerifyStartupApproval);
        Run("Startup.SettingsBroadcast", VerifySettingsBroadcast);
        Run("ApplicationUpdateService.ProxyRoute", VerifyProxyRoute);
        Run("ApplicationUpdateService.RateLimit", VerifyRateLimit);
        Run("DriverUpdateService.BrowserDownload", VerifyBrowserDownload);
        Run("Updates.ReleaseAssets", VerifyReleaseAssets);
        Run("Updates.UninstallGuards", VerifyUninstallGuards);
        Run("Updates.RestoreCandidates", VerifyRestoreCandidates);
        Run("Updates.RedirectBypass", VerifyRedirectBypass);

        // Performance
        Run("Automatic.AutoSwitch", VerifyAutoSwitch);
        Run("Capabilities.CapabilityGating", VerifyCapabilityGating);
        Run("Performance.ProbeQueue", VerifyProbeQueue);
        Run("Performance.PowerUnlockCommand", VerifyPowerUnlockCommand);
        Run("Performance.FirmwareRejection", VerifyPerformanceRejection);
        Run("Performance.Rollback", VerifyPerformanceRollback);
        Run("WindowsPowerModeService.Binding", VerifyWindowsPowerModeBinding);
        Run("WindowsPowerMode.AutoSwitchGeneration", VerifyAutoSwitchGeneration);
    }

    private static void Run(string name, Action body)
    {
        _currentSuite = name;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        body();
        _passed++;
        Console.WriteLine($"[PASS] {name} ({stopwatch.ElapsedMilliseconds} ms)");
    }
}
