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
        Run("ControlPanelForm.TryResolvePageShortcut", VerifyPageShortcuts);
        Run("ControlPanelForm.ShouldSaveBounds", VerifyShouldSaveBounds);
        Run("Controls.Accessibility", VerifyControlAccessibility);
        Run("WinKeyHookFilter", VerifyWinKeyHookFilter);
        Run("BrightnessRhythm.Scheduling", VerifyBrightnessRhythm);
        Run("BatteryProtectionController", VerifyBatteryProtection);
        Run("RefreshRateController", VerifyRefreshRates);
        Run("DisplayColorProfile", VerifyColorProfile);
        Run("HardwareSensorSnapshot", VerifySensorSnapshot);
        Run("LidOpenPowerOnController", VerifyLidOpenPowerOn);
        Run("PrivilegedHardware.ResumeAndPatch", VerifyPrivilegedResumeAndPatch);
        Run("DriverUpdateService.HostAndVersions", VerifyDriverHostAndVersions);
        Run("ApplicationUpdateService.ProxyRoute", VerifyProxyRoute);
        Run("ApplicationUpdateService.RateLimit", VerifyRateLimit);
        Run("DriverManagerForm.HaveComponentIdsChanged", VerifyDriverComponentDiff);
        Run("ResilientWmiWatcher.Backoff", VerifyWmiBackoff);
        Run("WindowsPowerModeService.Binding", VerifyWindowsPowerModeBinding);
        Run("HonorServices.ParsingAndFormatting", VerifyHonorServices);
        Run("AuditFixes.PureHelpers", VerifyAuditFixes);
        Run("OverviewPage.SensorHint", VerifySensorHint);
        Run("OverviewTileLayout", VerifyOverviewTileLayout);
        Run("Motion.NavPill", VerifyNavPillMotion);
        Run("NavItem.SelectionFade", VerifyNavSelectionFade);
        Run("Metrics.PanelDensity", VerifyPanelDensity);
        Run("OverviewTileLayout.AdaptiveGrid", VerifyAdaptiveTileGrid);
        Run("DeviceState.BatteryPercent", VerifyBatteryPercent);
        Run("BatteryCapacityReader.ParseBatteryInformation", VerifyBatteryCapacityIoctl);
        Run("HardwareSensors.NormalizeFanRpm", VerifyFanRpmFilter);
        Run("KeyboardBacklightController.FallbackForError", VerifyBacklightFallback);
        Run("PowerAlertService.ChargerEvents", VerifyChargerEventAlerts);
        Run("HardwareSelfTestService.SanitizedIds", VerifySelfTestHelpers);
        Run("SenaryMicrophoneBackends", VerifySenaryMicrophoneBackends);
        Run("TouchpadVendorLink.Discovery", VerifyTouchpadDiscovery);
        Run("ForteMediaMicrophoneBackend", VerifyForteMediaMicrophoneBackend);
        Run("SpeakerEffectBackends", VerifySpeakerEffectBackends);
        Run("CallNoiseReductionBackends", VerifyCallNoiseReductionBackends);
        Run("CallNoiseSyncService.Scheduling", VerifyCallNoiseSyncScheduling);
        Run("CallNoiseSyncService.SystemTimer", VerifyCallNoiseSyncSystemTimer);
        Run("BiosColorCalibration", VerifyBiosColorCalibration);
        Run("Batch1AuditFixes", VerifyBatch1AuditFixes);
        Run("Batch2AuditFixes", VerifyBatch2AuditFixes);
        Run("Batch3AuditFixes", VerifyBatch3AuditFixes);
        Run("Batch4AuditFixes", VerifyBatch4AuditFixes);
        Run("Batch5AuditFixes", VerifyBatch5AuditFixes);
        Run("Batch6AuditFixes", VerifyBatch6AuditFixes);
        Run("Batch7AuditFixes", VerifyBatch7AuditFixes);
        Run("Batch8AuditFixes", VerifyBatch8AuditFixes);
        Run("PostAuditReviewFixes", VerifyPostAuditReviewFixes);
        Run("ReviewFixes", VerifyReviewFixes);
        Run("OverviewReadAndScheduleRecovery", VerifyOverviewReadAndScheduleRecovery);
        Run("Overview.TouchscreenShortcut", () => VerifyTouchscreenTileReplacement().GetAwaiter().GetResult());
        Run("Performance.PowerUnlockCommand", VerifyPowerUnlockCommand);
        Run("Performance.FirmwareRejection", VerifyPerformanceRejection);
        Run("WakeRecovery.CommandResults", VerifyWakeCommandResults);
        Run("Performance.Rollback", VerifyPerformanceRollback);
        Run("DriverUpdateService.BrnH56CatalogAndOutcomes", VerifyBrnH56CatalogAndOutcomes);
        Run("DriverTransferService.ProgressAndState", VerifyDriverTransferProgressAndState);
        Run("DriverTransferService.ZipLimitsAndRoundTrip", VerifyDriverZipLimitsAndRoundTrip);
        Run("HardwareCapabilities.PolicyAndPersistence", VerifyHardwareCapabilities);
        Run("DriverUpdateService.MraCatalogAndBoundaries", VerifyMraCatalogAndBoundaries);
        Run("Performance.CapabilityGating", VerifyPerformanceCapabilityGating);
        Run("HardwareSelfTestService.EnhancedReportAndRedaction", VerifyEnhancedSelfTest);
        Run("MagneticCameraPolicy.Transitions", VerifyMagneticCameraPolicy);
        Run("WakeRecoveryPolicy.RetriesAndGuards", VerifyWakeRecoveryPolicy);
        Run("DisplayColorProfile.EdidFallbackAndPriority", VerifyEdidFallbackAndPriority);
        Run("AudioDiagnostics.Classification", VerifyAudioDiagnostics);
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
