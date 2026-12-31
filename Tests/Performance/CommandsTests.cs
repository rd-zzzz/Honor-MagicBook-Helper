namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyPowerUnlockCommand()
    {
        var elevated = PrivilegedHardware.ResolveElevationArgument(PrivilegedHardware.PowerUnlockTaskArgument);
        AssertEqual(elevated, PrivilegedHardware.PowerUnlockElevationArgument, "performance fallback uses the hardware-only entry");
        AssertEqual(PrivilegedHardware.ResolveElevationArgument("--apply-battery-mode"), "--set-battery-mode",
            "the fallback convention for other commands is preserved");

        bool? firmwareActive = null;
        bool? manualPreference = null;
        var hardwareWrites = 0;
        var preferenceWrites = 0;
        var registrations = 0;
        var operations = new Program.PowerUnlockOperations(
            enabled => { firmwareActive = enabled; hardwareWrites++; },
            enabled => { manualPreference = enabled; preferenceWrites++; },
            () => registrations++);

        AssertEqual(Program.RunCommand([elevated, "true"], operations), 0, "automatic elevation succeeds");
        Assert(firmwareActive == true && manualPreference is null && hardwareWrites == 1
            && preferenceWrites == 0 && registrations == 1, "elevation applies hardware and registers without creating a preference");

        AssertEqual(Program.RunCommand(["--set-power-unlock", "false"], operations), 0, "the explicit CLI command succeeds");
        Assert(firmwareActive == false && manualPreference == false && preferenceWrites == 1 && registrations == 2,
            "the manual command stores its preference and registers");

        AssertEqual(Program.RunCommand([elevated, "true"], operations), 0, "elevation succeeds with an existing manual preference");
        Assert(firmwareActive == true && manualPreference == false && preferenceWrites == 1 && registrations == 3,
            "elevation does not overwrite the existing manual preference");

        manualPreference = true; // Simulate a preference loaded from another process.
        AssertEqual(Program.RunCommand([PrivilegedHardware.PowerUnlockTaskArgument, "false"], operations), 0, "the task command succeeds");
        Assert(firmwareActive == false && manualPreference == true && preferenceWrites == 1 && registrations == 3,
            "the task changes hardware without persisting a preference or registering again");
        AssertEqual(Program.RunCommand([elevated, "invalid"], operations), 2, "invalid elevated values retain the argument error code");
        Assert(hardwareWrites == 4 && preferenceWrites == 1 && registrations == 4,
            "invalid input does not write hardware or preferences and still attempts registration");
    }

    private static void VerifyPerformanceRejection()
    {
        const string argument = PrivilegedHardware.PowerUnlockTaskArgument;
        const string elevated = PrivilegedHardware.PowerUnlockElevationArgument;
        var writes = 0;
        var registrations = 0;
        var operations = new Program.PowerUnlockOperations(
            _ => { writes++; throw new PerformanceRejectedException("firmware refused"); },
            _ => throw new Exception("refusal must not persist manual preferences"), () => registrations++);
        var code = Program.RunCommand([elevated, "true"], operations);
        Assert(code == PerformanceRejectedException.ExitCode && writes == 1 && registrations == 1,
            "UAC returns a dedicated refusal and still registers once");

        bool Decode(Elevation elevation) =>
            PrivilegedHardware.DecodeCommandResult(argument, ["id", code.ToString(), "refused"], elevation);

        foreach (var uac in new[] { false, true })
        {
            var tasks = 0;
            var prompts = 0;
            var (outcome, error) = HardwareCommand.ApplyInlineAsync(() =>
            {
                tasks++;
                return Task.FromResult(!uac && Decode(Elevation.Interactive));
            }, () =>
            {
                prompts++;
                PrivilegedHardware.CheckElevatedPerformanceResult(elevated, code);
                return Task.FromResult(code == 0);
            }).GetAwaiter().GetResult();
            Assert(tasks == 1 && prompts == (uac ? 1 : 0)
                && outcome == HardwareApplyOutcome.PerformanceRejected && !string.IsNullOrEmpty(error),
                $"firmware refusal must survive the {(uac ? "UAC" : "task")} path without another write");
            foreach (var target in new WindowsPowerMode?[] { null, WindowsPowerMode.BestPerformance, WindowsPowerMode.Balanced })
            foreach (var current in new[] { true, false })
            foreach (var hunter in new[] { true, false })
            foreach (var allowed in new[] { true, false })
            foreach (var success in new[] { true, false })
            {
                var overlays = 0;
                var notifications = 0;
                var result = PerformanceApplyService.ResolveAfterBiosFailure(outcome, error, target,
                    () => current, () => hunter, () => allowed,
                    m => { Assert(m == target, "original overlay target"); overlays++; return success; },
                    () => notifications++);
                var attempt = current && target.HasValue && (target != WindowsPowerMode.BestPerformance || (!hunter && allowed));
                Assert(overlays == (attempt ? 1 : 0) && notifications == (attempt && success ? 1 : 0)
                    && result.Kind == (attempt && success ? PerformanceApplyKind.WindowsOnly : PerformanceApplyKind.Rejected)
                    && result.Outcome == HardwareApplyOutcome.PerformanceRejected,
                    "only an allowed, current Windows request can fall back and BIOS remains rejected");
            }
        }

        foreach (var failure in new[] { HardwareApplyOutcome.Busy, HardwareApplyOutcome.Failed, HardwareApplyOutcome.Declined })
        {
            var result = PerformanceApplyService.ResolveAfterBiosFailure(failure, null, WindowsPowerMode.BestPerformance,
                () => true, () => false, () => true, _ => throw new Exception("unexpected overlay"),
                () => throw new Exception("unexpected notification"));
            Assert(result.Kind == PerformanceApplyKind.Rejected && result.Outcome == failure,
                "busy, unconfirmed, cancelled and generic failures cannot impersonate a refusal");
        }

        foreach (var current in new[] { true, false })
        {
            var overlays = 0;
            var attempts = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => false, () => true, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.Balanced,
                _ => { }, _ => overlays++, () => throw new Exception("unexpected sync"), false,
                () => Task.FromResult(PerformanceReadiness.Ready), () => attempts == 0 || current,
                () => PerformanceModePolicy.TryAutomaticBiosChangeAsync(() =>
                {
                    attempts++;
                    return Task.FromResult(Decode(Elevation.AutomaticPower));
                })).GetAwaiter().GetResult();
            Assert(attempts == 1 && overlays == (current ? 1 : 0),
                "auto refusal rechecks the generation before setting Windows mode");
        }

        foreach (var failure in new Exception[] { new HardwareCommandBusyException("busy"),
            new HardwareCommandUnconfirmedException("unknown"), new PrivilegedCommandException("generic") })
        {
            try
            {
                PerformanceModePolicy.TryAutomaticBiosChangeAsync(() => Task.FromException<bool>(failure))
                    .GetAwaiter().GetResult();
                throw new Exception("unexpected automatic fallback");
            }
            catch (Exception exception) when (ReferenceEquals(exception, failure)) { }
        }
    }

    private static void VerifyPerformanceRollback()
    {
        Assert(PerformanceApplyService.PreferenceSuperseded(10, 11), "Fn+P supersedes a pending write");
        Assert(!PerformanceApplyService.PreferenceSuperseded(10, 10), "Current command can commit");
        var active = true;
        WindowsPowerMode? snapshot = WindowsPowerMode.BestPowerEfficiency;
        var readbacks = 0;
        var windowsRestores = 0;
        var windowsRestoreSucceeds = true;

        PerformanceApplyResult Rollback(Func<Task<bool>> disable)
            => PerformanceApplyService.RollbackInvalidEnableAsync(
                disable,
                value => active = value,
                () =>
                {
                    windowsRestores++;
                    if (windowsRestoreSucceeds)
                        snapshot = null;
                    return windowsRestoreSucceeds;
                },
                () => readbacks++).GetAwaiter().GetResult();

        var unavailable = Rollback(() => Task.FromResult(false));
        AssertEqual(unavailable.Outcome, HardwareApplyOutcome.Busy, "an unavailable rollback stays unconfirmed");
        Assert(active && snapshot == WindowsPowerMode.BestPowerEfficiency && readbacks == 1 && windowsRestores == 0,
            "failed rollback preserves the last confirmed state and restore snapshot");

        snapshot = WindowsPowerMode.Balanced; // Model a newer externally supplied restore snapshot.
        var unconfirmed = Rollback(() => Task.FromException<bool>(new HardwareCommandUnconfirmedException("simulated timeout")));
        AssertEqual(unconfirmed.Outcome, HardwareApplyOutcome.Busy, "a timed-out rollback stays unconfirmed");
        Assert(active && snapshot == WindowsPowerMode.Balanced && readbacks == 2 && windowsRestores == 0,
            "an unconfirmed result retains the newer snapshot and requests readback");

        windowsRestoreSucceeds = false;
        var overlayFailed = Rollback(() => Task.FromResult(true));
        AssertEqual(overlayFailed.Kind, PerformanceApplyKind.PowerModeSyncFailed, "a failed Windows overlay restore stays visible");
        Assert(!active && snapshot == WindowsPowerMode.Balanced, "confirmed firmware disable keeps the snapshot if Windows restore fails");

        windowsRestoreSucceeds = true;
        var recovered = Rollback(() => Task.FromResult(true));
        AssertEqual(recovered.Kind, PerformanceApplyKind.ConditionsChanged, "confirmed rollback can report that conditions changed");
        Assert(!active && snapshot is null && readbacks == 2 && windowsRestores == 2,
            "the snapshot is cleared only after confirmed firmware disable and Windows restore");
    }
}
