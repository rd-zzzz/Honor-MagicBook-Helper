namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyHonorServices()
    {
        AssertEqual(
            HonorServicesController.ParseImagePath("\"c:\\program files (x86)\\qianxin\\ifl\\QaxEngManager.exe\" /svc-QaxEngManager"),
            @"c:\program files (x86)\qianxin\ifl\QaxEngManager.exe",
            "Quoted ImagePath with arguments");
        AssertEqual(
            HonorServicesController.ParseImagePath(@"C:\Windows\System32\RPC\OSD\osdservice.exe"),
            @"C:\Windows\System32\RPC\OSD\osdservice.exe",
            "Unquoted ImagePath");
        AssertEqual(HonorServicesController.ParseImagePath(@"\SystemRoot\System32\svchost.exe"), null, "SystemRoot rejected");
        AssertEqual(HonorServicesController.ParseImagePath(@"\??\C:\driver.sys"), null, "NT device path rejected");

        Assert(HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\PCManager\qspublic\qaxdefender.exe"), "qspublic kept");
        Assert(HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\HnLcdEnhancement\LCD_Service.exe"), "HnLcdEnhancement kept");
        Assert(HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\Driver\helper.exe"), "Driver kept");
        Assert(HonorServicesController.IsKeptProcessPath(@"D:\Portable Software\HonorMagicBookHelper.exe"), "Helper exe kept");
        Assert(!HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\BasicService\HnCloudService.exe"), "Core component swept");

        AssertEqual(
            HonorServicesPage.FormatServicesSummary([
                new HonorServicesController.HonorServiceState("QAXDefender.SDK", false, false, false),
                new HonorServicesController.HonorServiceState("QaxEngManager", false, false, false)
            ], isCore: false),
            L.T("не установлена", "not installed", "未安装"),
            "Uninstalled security summary");

        AssertEqual(
            HonorServicesPage.FormatServicesSummary([
                new HonorServicesController.HonorServiceState("QAXDefender.SDK", true, false, true),
                new HonorServicesController.HonorServiceState("QaxEngManager", true, true, false)
            ], isCore: false),
            string.Format(L.T("работает {0} из {1}", "running {0} of {1}", "运行中 {0} / {1}"), 1, 2),
            "Partial running security summary shows 1 of 2");

        AssertEqual(
            HonorServicesPage.FormatServicesSummary([
                new HonorServicesController.HonorServiceState("QAXDefender.SDK", true, false, true),
                new HonorServicesController.HonorServiceState("QaxEngManager", true, false, true)
            ], isCore: false),
            L.T("отключена", "disabled", "已禁用"),
            "Both security services disabled summary");

        var (_, notInstalledError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 0, 0, 0, null));
        Assert(!notInstalledError, "Uninstalled security action is not an error");

        var (secFailLine, secFailError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 1, 0, 0, "未能禁用奇安信防护，详情见日志。"));
        Assert(secFailError, "Failed security disable is error");
        Assert(secFailLine.EndsWith(
                L.T("отключено частично · 1", "partially disabled · 1", "部分已禁用 · 1 项"),
                StringComparison.Ordinal),
            "Failed partial security disable must report partial disable");

        Assert(HonorServicesController.HonorServiceActionResult.TryParse(
                "2026-12-15T10:00:00.0000000+08:00|core|0|4|12", out var legacyResult)
            && legacyResult.ProcessesRemaining == -1,
            "Legacy 5-field service action result parses with unknown remaining count");

        var yesterday = DateTime.Now.Date.AddDays(-1).AddHours(14).AddMinutes(30);
        var (yesterdayLine, _) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(yesterday, "core", false, 4, 2, 0, null));
        Assert(yesterdayLine.StartsWith(yesterday.ToString("yyyy-MM-dd HH:mm"), StringComparison.Ordinal),
            "Previous-day service action includes date prefix");

        var (restoredLine, restoredError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 5, 0, 0, null));
        Assert(!restoredError && restoredLine.EndsWith(
                L.T("службы HONOR восстановлены · 5", "HONOR services restored · 5", "已恢复 5 个荣耀服务"),
                StringComparison.Ordinal),
            "Core re-enable formats as restored");

        var (partialRestoreLine, partialRestoreError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 3, 0, 0, "部分荣耀服务未能恢复，详情见日志。"));
        Assert(partialRestoreError && partialRestoreLine.EndsWith(
                L.T("службы HONOR восстановлены частично · 3", "HONOR services partially restored · 3", "部分已恢复 3 个荣耀服务"),
                StringComparison.Ordinal),
            "Partial core restore uses restored phrasing");

        // A service that was already disabled before capture is recorded as disabled, and a
        // later re-enable leaves it alone instead of turning it back on.
        AssertEqual(HonorServicesController.CapturedStartType(4, false, false, 4), 4u, "Already-disabled service captured as disabled");
        AssertEqual(HonorServicesController.CapturedStartType(2, false, false, 4), 2u, "Current automatic state captured when disabling");
        AssertEqual(HonorServicesController.CapturedStartType(4, false, true, 2), 4u,
            "Stale saved automatic state is ignored for an unowned disabled service");
        AssertEqual(HonorServicesController.CapturedStartType(4, true, true, 3), 3u,
            "Owned service keeps its previous capture");
        AssertEqual(HonorServicesController.CapturedStartType(3, false, true, 2), 3u,
            "Current non-disabled state wins over a stale saved record");
        Assert(!HonorServicesController.ShouldMarkHelperChanged(HonorServicesController.CapturedStartType(4, false, true, 2)),
            "Saved=2 + current=4 without ownership is captured as Disabled and not marked");
        AssertEqual(HonorServicesController.RestoredStartType(true, 4, null, false), null, "Pre-disabled service is left disabled");
        AssertEqual(HonorServicesController.RestoredStartType(true, 4, 2, true), null, "Captured-disabled service changed outside is still left alone");
        AssertEqual(HonorServicesController.RestoredStartType(true, 3, 4, false), null,
            "Stale saved manual state is not restored without ownership");
        AssertEqual(HonorServicesController.RestoredStartType(true, 2, 4, false), null,
            "Stale saved automatic state is not restored without ownership");
        AssertEqual(HonorServicesController.RestoredStartType(true, 3, 4, true), 3u, "Owned manual capture restored");
        AssertEqual(HonorServicesController.RestoredStartType(true, 2, 4, true), 2u, "Owned automatic capture restored");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, 3, false), 3u, "Existing manual start preserved");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, 4, false), null, "Disabled without capture and never disabled by helper is left disabled");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, 4, true), 2u, "Disabled without capture after helper disabled restores automatic");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, null, false), 2u, "Unreadable start restores automatic");

        var legacyInstalled = new[] { "MBAMainService", "GuardService" };
        var legacyAllDisabled = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase)
        {
            ["MBAMainService"] = 4u,
            ["GuardService"] = 4u
        };
        AssertEqual(HonorServicesController.SelectLegacyHelperChangedNames(
                ["MBAMainService"], legacyInstalled, legacyAllDisabled),
            "MBAMainService", "Legacy migration keeps saved state when all installed group services are disabled");
        var legacyPartiallyRunning = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase)
        {
            ["MBAMainService"] = 4u,
            ["GuardService"] = 2u
        };
        AssertEqual(HonorServicesController.SelectLegacyHelperChangedNames(
                ["MBAMainService"], legacyInstalled, legacyPartiallyRunning),
            string.Empty,
            "Legacy migration drops stale saved state after a completed group restore");
        AssertEqual(HonorServicesController.SelectLegacyHelperChangedNames(
                ["MBAMainService", "OtherService"], legacyInstalled, legacyAllDisabled),
            "MBAMainService", "Legacy migration excludes saved records of uninstalled services");

        // Services left disabled because they were the person's own choice are not "not installed".
        var (keptLine, keptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null, 2));
        Assert(!keptError && keptLine.EndsWith(
                L.T("службы HONOR оставлены отключёнными · 2", "HONOR services kept disabled · 2", "荣耀服务保持禁用 2 项"),
                StringComparison.Ordinal),
            "Kept-disabled services use their own phrasing");
        var (keptSecurityLine, keptSecurityError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", true, 0, 0, 0, null, 1));
        Assert(!keptSecurityError && keptSecurityLine.EndsWith(
                L.T("оставлено отключёнными · 1", "kept disabled · 1", "保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Kept-disabled security services use their own phrasing");
        var (zeroLine, _) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null));
        Assert(zeroLine.EndsWith(
                L.T("не установлены, делать нечего", "not installed, nothing to do", "未安装，无需操作"),
                StringComparison.Ordinal),
            "Zero counts without kept services still mean not installed");
        var keptResult = new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 1, 0, 0, null, 2);
        Assert(HonorServicesController.HonorServiceActionResult.TryParse(keptResult.Serialize(), out var keptRoundtrip)
            && keptRoundtrip.Kept == 2 && keptRoundtrip.Services == 1 && keptRoundtrip.External == 0,
            "Kept count round-trips through serialization");

        // External changes are distinguished from services truly kept disabled.
        AssertEqual(HonorServicesController.ClassifySkippedRestore(4), HonorServicesController.RestoreOutcome.LeftDisabled,
            "Still-disabled service classifies as LeftDisabled");
        AssertEqual(HonorServicesController.ClassifySkippedRestore(null), HonorServicesController.RestoreOutcome.LeftDisabled,
            "Unreadable Start classifies as LeftDisabled");
        AssertEqual(HonorServicesController.ClassifySkippedRestore(2), HonorServicesController.RestoreOutcome.LeftExternal,
            "Automatic Start classifies as LeftExternal");
        AssertEqual(HonorServicesController.ClassifySkippedRestore(3), HonorServicesController.RestoreOutcome.LeftExternal,
            "Manual Start classifies as LeftExternal");

        Assert(HonorServicesController.HonorServiceActionResult.TryParse(
                "2026-12-26T10:00:00.0000000+08:00|core|1|0|0|0||2", out var legacy8Result)
            && legacy8Result.Kept == 2 && legacy8Result.External == 0,
            "Legacy 8-field service action result parses with External == 0");

        var externalResult = new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null, 1, 2);
        Assert(HonorServicesController.HonorServiceActionResult.TryParse(externalResult.Serialize(), out var externalRoundtrip)
            && externalRoundtrip.Kept == 1 && externalRoundtrip.External == 2,
            "Kept and External counts round-trip through 9-field serialization");

        var (externalLine, externalError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null, 0, 1));
        Assert(!externalError && externalLine.EndsWith(
                L.T("оставлено без изменений · 1", "left as changed · 1", "保留外部设置 · 1 项"),
                StringComparison.Ordinal),
            "Externally changed core service does not claim kept disabled");

        var (mixedLine, mixedError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", true, 0, 0, 0, null, 1, 1));
        Assert(!mixedError && mixedLine.EndsWith(
                L.T("оставлено отключёнными · 1 · без изменений · 1",
                    "kept disabled · 1 · left as changed · 1",
                    "保持禁用 · 1 项 · 保留外部设置 · 1 项"),
                StringComparison.Ordinal),
            "Mixed kept and externally changed counts format distinctly");

        // Restored services plus kept/external ones must report both parts of the outcome.
        var (restoredKeptLine, restoredKeptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 4, 0, 0, null, 1));
        Assert(!restoredKeptError && restoredKeptLine.EndsWith(
                L.T("службы HONOR восстановлены · 4 · оставлено отключёнными · 1",
                    "HONOR services restored · 4 · kept disabled · 1",
                    "已恢复 4 个荣耀服务 · 保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Restored core services also report kept-disabled services");
        var (restoredExternalLine, restoredExternalError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 4, 0, 0, null, 0, 1));
        Assert(!restoredExternalError && restoredExternalLine.EndsWith(
                L.T("службы HONOR восстановлены · 4 · оставлено без изменений · 1",
                    "HONOR services restored · 4 · left as changed · 1",
                    "已恢复 4 个荣耀服务 · 保留外部设置 · 1 项"),
                StringComparison.Ordinal),
            "Restored core services also report externally changed services");
        var (restoredSecurityKeptLine, restoredSecurityKeptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", true, 4, 0, 0, null, 1));
        Assert(!restoredSecurityKeptError && restoredSecurityKeptLine.EndsWith(
                L.T("включено · 4 · оставлено отключёнными · 1",
                    "re-enabled · 4 · kept disabled · 1",
                    "已重新启用 4 项 · 保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Re-enabled security services also report kept-disabled services");
        var (partialRestoredKeptLine, partialRestoredKeptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 4, 0, 0, "部分荣耀服务未能恢复，详情见日志。", 1));
        Assert(partialRestoredKeptError && partialRestoredKeptLine.EndsWith(
                L.T("службы HONOR восстановлены частично · 4 · оставлено отключёнными · 1",
                    "HONOR services partially restored · 4 · kept disabled · 1",
                    "部分已恢复 4 个荣耀服务 · 保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Partially restored core services also report kept-disabled services");

        AssertEqual(
            HonorServicesPage.FormatMixedStatus(false, 2, 1, 0),
            L.T("Службы HONOR · восстановлено · 2 · оставлено отключёнными · 1",
                "HONOR services · restored · 2 · kept disabled · 1",
                "荣耀服务 · 已恢复 2 项 · 保持禁用 · 1 项"),
            "Mixed core status line reports both restored and kept-disabled counts");
        AssertEqual(
            HonorServicesPage.FormatMixedStatus(true, 1, 0, 1),
            L.T("Защита QiAnXin · включено · 1 · оставлено без изменений · 1",
                "QiAnXin protection · re-enabled · 1 · left as changed · 1",
                "奇安信防护 · 已重新启用 1 项 · 保留外部设置 · 1 项"),
            "Mixed security status line reports both re-enabled and externally changed counts");
        AssertEqual(
            HonorServicesPage.FormatMixedStatus(false, 0, 2, 0),
            L.T("Службы HONOR · оставлено отключёнными · 2",
                "HONOR services · kept disabled · 2",
                "荣耀服务 · 保持禁用 · 2 项"),
            "Zero-restored mixed status line still reports only kept-disabled count");

        // Ending leftover processes succeeded even when no security service remained installed.
        var (securityProcessesLine, securityProcessesError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 0, 2, 0, null));
        Assert(!securityProcessesError && securityProcessesLine.EndsWith(
                L.T("завершено процессов · 2", "processes ended · 2", "已结束 2 个进程"),
                StringComparison.Ordinal),
            "Security disable ending processes without installed services reports success");
        var (securityFailedLine, securityFailedError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 0, 0, 0, "error"));
        Assert(securityFailedError && securityFailedLine.EndsWith(
                L.T("отключить не удалось", "could not be disabled", "禁用失败"),
                StringComparison.Ordinal),
            "Security disable with an error and no services still reports failure");

        // Only services whose state was not already disabled belong to the helper.
        Assert(HonorServicesController.ShouldMarkHelperChanged(2), "Disabling an automatic service marks helper ownership");
        Assert(HonorServicesController.ShouldMarkHelperChanged(3), "Disabling a manual service marks helper ownership");
        Assert(!HonorServicesController.ShouldMarkHelperChanged(4), "A pre-disabled service is not marked as helper-disabled");
        AssertEqual(HonorServicesController.AddHelperChangedName(null, "MBAMainService"), "MBAMainService",
            "Changed-name list starts with the first service");
        AssertEqual(HonorServicesController.AddHelperChangedName("MBAMainService", "mbamainservice"), "MBAMainService",
            "Changed-name list is case-insensitive and deduplicated");
        Assert(HonorServicesController.ContainsHelperChangedName("MBAMainService;GuardService", "guardservice"),
            "Changed-name lookup is case-insensitive");
        Assert(!HonorServicesController.ContainsHelperChangedName(null, "GuardService"),
            "Absent changed-name list contains nothing");
        AssertEqual(HonorServicesController.RemoveHelperChangedNames("MBAMainService;GuardService;OSDServer", ["GuardService"]),
            "MBAMainService;OSDServer", "Removing a changed name preserves the rest");
        AssertEqual(HonorServicesController.RemoveHelperChangedNames("GuardService", ["GuardService"]), string.Empty,
            "Removing the last changed name leaves an explicit empty list");
        AssertEqual(HonorServicesController.RemoveSavedStartStates("MBAMainService=2,0;GuardService=4,0;OSDServer=3,1", ["GuardService", "OSDServer"]),
            "MBAMainService=2,0", "Successful re-enable removes restored and skipped saved start states");
        Assert(HonorServicesController.RemoveSavedStartStates("GuardService=4,0", ["GuardService"]) is null,
            "Removing every saved start state clears the value");
        AssertEqual(HonorServicesController.RemoveSavedStartStates("MBAMainService=2,0;GuardService=4,0", ["MBAMainService"]),
            "GuardService=4,0", "Failed restore keeps its saved start state");
        Assert(HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 4, disabledCount: 4, anyHelperOwned: false),
            "All disabled runnable services without helper ownership trigger fallback restore");
        Assert(!HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 0, disabledCount: 0, anyHelperOwned: false),
            "No runnable services never trigger fallback restore");
        Assert(!HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 4, disabledCount: 3, anyHelperOwned: false),
            "Partially running group keeps manually disabled service untouched");
        Assert(!HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 4, disabledCount: 4, anyHelperOwned: true),
            "Group with helper-owned services uses per-service restore instead of fallback");
        AssertEqual(HonorServicesController.FallbackRestoreStartType(hasSavedState: true, savedStartType: 3), 3u,
            "Fallback restore keeps a saved manual start type");
        AssertEqual(HonorServicesController.FallbackRestoreStartType(hasSavedState: true, savedStartType: 4), 2u,
            "Fallback restore overrides a disabled saved record with Automatic");
        AssertEqual(HonorServicesController.FallbackRestoreStartType(hasSavedState: false, savedStartType: 4), 2u,
            "Fallback restore defaults to Automatic when no saved record exists");

        // Mic mute LED epoch guard prevents stale updates from overwriting newer mute transitions.
        Assert(MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: false),
            "Matching epoch with changed mute state applies LED update");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: false),
            "Matching epoch with unchanged LED skips duplicate write");
        Assert(MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: true),
            "Matching epoch with force rewrites LED");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: -1, targetMuted: true, force: false),
            "Stale epoch update is dropped");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: true),
            "Stale epoch update is dropped even when force is true");
        Assert(MicMuteService.IsStableEpochSnapshot(7, 7), "Equal epoch before/after mute read is stable");
        Assert(!MicMuteService.IsStableEpochSnapshot(7, 8), "Epoch advancing during mute read is rejected");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: false),
            MicLedUpdateDecision.Apply, "Matching epoch and changed state applies");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: false),
            MicLedUpdateDecision.AlreadyCurrent, "Matching epoch and same state is already current");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: true),
            MicLedUpdateDecision.Superseded, "Stale epoch reports supersession");
        Assert(!MicMuteService.ShouldReportToggle(MicLedUpdateDecision.Superseded),
            "Superseded toggle suppresses stale notification");
        Assert(MicMuteService.ShouldReportToggle(MicLedUpdateDecision.Apply)
            && MicMuteService.ShouldReportToggle(MicLedUpdateDecision.AlreadyCurrent),
            "Applied and already-current toggles still notify");
    }
}
