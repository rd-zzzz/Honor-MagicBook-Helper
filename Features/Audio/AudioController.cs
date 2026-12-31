namespace HonorMagicBookHelper;

internal enum CallNoiseSyncAttemptResult
{
    SkippedNoPreference,
    DeferredNoBackend,
    DeferredBusy,
    DeferredReadError,
    DeferredWriteError,
    Completed
}

internal readonly record struct CallNoiseSyncOutcome(
    CallNoiseSyncAttemptResult Result,
    CallNoiseProbeScheduleStatus ProbeStatus = CallNoiseProbeScheduleStatus.AlreadyResolved,
    long RetryAfterMilliseconds = 0);

/// <summary>
/// The speaker presets, from the point of view of the window and the tray menu. The state is
/// read from the active speaker backend every time instead of being remembered, because PC
/// Manager writes the same value and whichever tool changed it last is the truth.
/// </summary>
internal static class AudioController
{
    // RPC_C_OPT_CALL_TIMEOUT is ignored on ncalrpc, so a deadlocked DtsApo4Service can hang
    // the native call forever; wait only this long for UI responsiveness and keep the
    // single-flight flag set until the native call exits so threads cannot pile up or race.
    private static readonly TimeSpan DtsOperationTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MicrophoneOperationTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CallNoiseOperationTimeout = TimeSpan.FromSeconds(5);
    private static int _dtsWriteInFlight;
    private static int _dtsInFlightProfileRaw = -1;
    private static int _microphoneWriteInFlight;
    private static int _callNoiseWriteInFlight;
    private static int _callNoiseInFlightTargetRaw = -1;

    internal static AudioProfile? InFlightDtsProfile
    {
        get
        {
            var raw = Volatile.Read(ref _dtsInFlightProfileRaw);
            return raw >= 0 && Enum.IsDefined((AudioProfile)raw) ? (AudioProfile)raw : null;
        }
    }

    internal static bool IsCallNoiseWriteInFlight
        => Volatile.Read(ref _callNoiseWriteInFlight) != 0;

    internal static bool? InFlightCallNoiseTarget
        => Volatile.Read(ref _callNoiseInFlightTargetRaw) switch
        {
            0 => false,
            1 => true,
            _ => null
        };

    /// <summary>
    /// Raised on a background thread after an in-flight DTS:X Ultra user-mode write exits
    /// (including after a 5 s UI timeout), so open pages can reconcile late results.
    /// </summary>
    internal static event Action<AudioProfile, SpeakerWriteStatus>? DtsWriteCompleted;

    /// <summary>
    /// Raised on a background thread after an in-flight call noise reduction write exits
    /// (including after a 5 s UI timeout), so open pages can reconcile late results.
    /// </summary>
    internal static event Action<bool, CallNoiseReductionWriteStatus>? CallNoiseWriteCompleted;

    internal static bool TryBeginDtsWrite()
        => Interlocked.CompareExchange(ref _dtsWriteInFlight, 1, 0) == 0;

    internal static void EndDtsWrite()
    {
        Volatile.Write(ref _dtsInFlightProfileRaw, -1);
        Volatile.Write(ref _dtsWriteInFlight, 0);
    }

    internal static bool TryBeginMicrophoneWrite()
        => Interlocked.CompareExchange(ref _microphoneWriteInFlight, 1, 0) == 0;

    internal static void EndMicrophoneWrite()
        => Volatile.Write(ref _microphoneWriteInFlight, 0);

    internal static bool TryBeginCallNoiseWrite()
        => Interlocked.CompareExchange(ref _callNoiseWriteInFlight, 1, 0) == 0;

    internal static event Action? CallNoiseSlotReleased;
    internal static event Action? SpeakerProfileChanged;

    private static void NotifySpeakerProfileChanged()
    {
        if (SpeakerProfileChanged is not { } handlers)
            return;
        foreach (var handler in handlers.GetInvocationList())
        {
            try { ((Action)handler)(); }
            catch (Exception exception) { AppLog.Error("Speaker profile change handler failed", exception); }
        }
    }

    internal static void EndCallNoiseWrite()
    {
        Volatile.Write(ref _callNoiseInFlightTargetRaw, -1);
        Volatile.Write(ref _callNoiseWriteInFlight, 0);
        CallNoiseSlotReleased?.Invoke();
    }

    internal static (HardwareApplyOutcome Outcome, string? Error) MapDtsWriteException(Exception exception)
        => exception is TimeoutException
            ? (HardwareApplyOutcome.Busy, L.T(
                "Служба DTS:X Ultra ещё применяет профиль звука. Результат пока не подтверждён.",
                "DTS:X Ultra is still applying the audio profile. The result is not confirmed yet.",
                "DTS:X Ultra 仍在应用该音效模式，结果尚未确认。"))
            : (HardwareApplyOutcome.Failed, L.T(
                "Не удалось применить звуковой профиль.",
                "Could not apply the audio profile.",
                "无法应用音效模式。"));

    internal static (HardwareApplyOutcome Outcome, string? Error) MapMicrophoneWriteException(Exception exception)
        => exception is TimeoutException
            ? (HardwareApplyOutcome.Busy, L.T(
                "Служба микрофона не отвечает. Результат пока не подтверждён.",
                "The microphone service is not responding. The result is not confirmed yet.",
                "麦克风服务未响应，结果尚未确认。"))
            : (HardwareApplyOutcome.Failed, L.T(
                "Драйвер не принял режим микрофона.",
                "The driver did not accept the microphone mode.",
                "驱动没有接受麦克风拾音模式。"));

    internal static (HardwareApplyOutcome Outcome, string? Error) MapCallNoiseWriteException(Exception exception)
        => exception is TimeoutException
            ? (HardwareApplyOutcome.Busy, L.T(
                "Служба звука не отвечает. Результат пока не подтверждён.",
                "The audio service is not responding. The result is not confirmed yet.",
                "音频服务未响应，结果尚未确认。"))
            : (HardwareApplyOutcome.Failed, L.T(
                "Драйвер не принял настройку шумоподавления звонков.",
                "The driver did not accept the call noise reduction setting.",
                "驱动没有接受通话降噪设置。"));

    private static void RaiseCallNoiseWriteCompleted(bool enabled, CallNoiseReductionWriteStatus status)
    {
        if (CallNoiseWriteCompleted is not { } handlers)
            return;

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<bool, CallNoiseReductionWriteStatus>)handler)(enabled, status);
            }
            catch (Exception exception)
            {
                AppLog.Error("Call noise reduction write completion handler failed", exception);
            }
        }
    }

    private static void RaiseDtsWriteCompleted(AudioProfile profile, SpeakerWriteStatus status)
    {
        if (DtsWriteCompleted is not { } handlers)
            return;

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<AudioProfile, SpeakerWriteStatus>)handler)(profile, status);
            }
            catch (Exception exception)
            {
                AppLog.Error("DTS write completion handler failed", exception);
            }
        }
    }

    private static Task<SpeakerWriteStatus> StartDtsWriteWithTimeout(AudioProfile profile)
    {
        Volatile.Write(ref _dtsInFlightProfileRaw, (int)profile);
        Task<SpeakerWriteStatus> task;
        try
        {
            task = Task.Run(() =>
            {
                var status = SpeakerWriteStatus.Failed;
                try
                {
                    status = SpeakerEffectController.WriteDirect(profile);
                    return status;
                }
                finally
                {
                    EndDtsWrite();
                    RaiseDtsWriteCompleted(profile, status);
                }
            });
        }
        catch
        {
            EndDtsWrite();
            throw;
        }

        return task.WaitAsync(DtsOperationTimeout);
    }

    private static Task<MicrophoneWriteStatus> StartMicrophoneWrite(MicrophoneScene scene)
    {
        Task<MicrophoneWriteStatus> task;
        try
        {
            task = Task.Run(() =>
            {
                try
                {
                    return MicrophoneSceneController.WriteDirect(scene);
                }
                finally
                {
                    EndMicrophoneWrite();
                }
            });
        }
        catch
        {
            EndMicrophoneWrite();
            throw;
        }

        return task;
    }

    private static Task<CallNoiseReductionWriteStatus> StartCallNoiseWriteWithTimeout(bool enabled)
    {
        Volatile.Write(ref _callNoiseInFlightTargetRaw, enabled ? 1 : 0);
        Task<CallNoiseReductionWriteStatus> task;
        try
        {
            task = Task.Run(() =>
            {
                var status = CallNoiseReductionWriteStatus.Failed;
                try
                {
                    status = CallNoiseReductionController.WriteDirect(enabled);
                    if (status == CallNoiseReductionWriteStatus.Applied)
                        HardwareSettings.CallNoiseReductionPreferred = enabled;
                    return status;
                }
                finally
                {
                    EndCallNoiseWrite();
                    RaiseCallNoiseWriteCompleted(enabled, status);
                }
            });
        }
        catch
        {
            EndCallNoiseWrite();
            throw;
        }

        return task.WaitAsync(CallNoiseOperationTimeout);
    }

    /// <summary>
    /// Any supported audio section is enough for the page to exist: speaker presets,
    /// microphone pickup modes, or call noise reduction.
    /// </summary>
    internal static bool IsSupported
        => SpeakerEffectController.IsAvailable
           || MicrophoneSceneController.IsAvailableCached
           || CallNoiseReductionController.IsAvailableCached;

    internal static AudioProfile? Current => SpeakerEffectController.Current;

    private static readonly Lock SceneReadGate = new();
    private static Task<MicrophoneScene?>? _sceneRead;

    internal static Task<MicrophoneScene?> ReadMicrophoneAsync(bool commit = true)
    {
        lock (SceneReadGate)
        {
            if (_sceneRead is not { IsCompleted: false })
            {
                _sceneRead = Task.Run(() => MicrophoneSceneController.Read(commit));
                _ = _sceneRead.ContinueWith(failed => AppLog.Error("Microphone read failed", failed.Exception),
                    CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }
            return _sceneRead.WaitAsync(MicrophoneOperationTimeout);
        }
    }

    internal static MicrophoneScene? CachedMicrophone => MicrophoneSceneController.CachedScene;

    internal static bool? CallNoiseReduction => CallNoiseReductionController.Read();

    internal static bool? CachedCallNoiseReduction => CallNoiseReductionController.CachedEnabled;

    internal static Task<bool?> ReadCallNoiseReductionAsync()
        => ReadCallNoiseReductionAsync(CallNoiseReductionController.ReadSharedAsync, CallNoiseOperationTimeout);

    internal static async Task<bool?> ReadCallNoiseReductionAsync(Func<Task<bool?>> readShared, TimeSpan timeout)
    {
        try
        {
            // The native read stays shared after a UI timeout. A retry must join it until it exits.
            return await readShared().WaitAsync(timeout);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read call noise reduction state", exception);
            return null;
        }
    }

    /// <summary>
    /// Writes the profile in user mode for local RPC backends (DTS:X Ultra) and through the
    /// privileged task for HKLM-backed backends (Nahimic, HONOR Histen, Awinic) so clicks stay
    /// free of UAC prompts.
    /// </summary>
    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyAsync(AudioProfile profile)
    {
        AppLog.Info($"Audio profile requested: {profile}");
        var dtsEscalation = false;
        if (SpeakerEffectController.ActiveBackend == SpeakerBackendKind.DtsXUltra)
        {
            if (!TryBeginDtsWrite())
            {
                AppLog.Info($"DTS:X Ultra profile write skipped because a previous write is still in progress: {profile}");
                return (HardwareApplyOutcome.Busy, L.T(
                    "Предыдущее изменение звука ещё выполняется.",
                    "The previous audio change is still running.",
                    "上一项音效切换仍在进行中。"));
            }

            SpeakerWriteStatus status;
            try
            {
                status = await StartDtsWriteWithTimeout(profile);
            }
            catch (TimeoutException exception)
            {
                AppLog.Error($"DTS:X Ultra profile write timed out (unconfirmed): {profile}");
                return MapDtsWriteException(exception);
            }
            catch (Exception exception)
            {
                AppLog.Error($"Could not change DTS:X Ultra profile to {profile}", exception);
                return MapDtsWriteException(exception);
            }

            if (status == SpeakerWriteStatus.Applied)
            {
                NotifySpeakerProfileChanged();
                return (HardwareApplyOutcome.Applied, null);
            }
            if (status != SpeakerWriteStatus.NeedsElevation)
                return (HardwareApplyOutcome.Failed, L.T(
                    "Служба DTS:X Ultra не приняла профиль звука.",
                    "DTS:X Ultra did not accept the audio profile.",
                    "DTS:X Ultra 没有接受该音效模式。"));
            dtsEscalation = true;
        }

        if (dtsEscalation)
            return await EscalateDtsProfileAsync(profile);

        var applied = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunAudioProfileTaskAsync(profile),
            "--set-audio-profile",
            profile.ToString());
        if (applied.Outcome == HardwareApplyOutcome.Applied)
            NotifySpeakerProfileChanged();
        return applied;
    }

    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> EscalateDtsProfileAsync(AudioProfile profile)
    {
        var result = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunAudioProfileTaskAsync(profile),
            "--set-audio-profile",
            profile.ToString());
        if (result.Outcome == HardwareApplyOutcome.Applied)
        {
            DtsAudioRpc.RecordConfirmedProfile(profile);
            NotifySpeakerProfileChanged();
        }
        return result;
    }

    internal static async Task ApplyFromMenuAsync(AudioProfile profile)
    {
        AppLog.Info($"Audio profile requested from menu: {profile}");
        var dtsEscalation = false;
        if (SpeakerEffectController.ActiveBackend == SpeakerBackendKind.DtsXUltra)
        {
            if (!TryBeginDtsWrite())
            {
                var busyMessage = L.T(
                    "Предыдущее изменение звука ещё выполняется.",
                    "The previous audio change is still running.",
                    "上一项音效切换仍在进行中。");
                AppLog.Info($"DTS:X Ultra profile write from menu skipped because a previous write is still in progress: {profile}");
                MessageBox.Show(busyMessage, "Honor MagicBook Helper",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SpeakerWriteStatus status;
            try
            {
                status = await StartDtsWriteWithTimeout(profile);
            }
            catch (TimeoutException exception)
            {
                AppLog.Error($"DTS:X Ultra profile write timed out from menu (unconfirmed): {profile}");
                var (_, message) = MapDtsWriteException(exception);
                MessageBox.Show(message ?? string.Empty, "Honor MagicBook Helper",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            catch (Exception exception)
            {
                AppLog.Error($"Could not apply DTS:X Ultra profile from menu: {profile}", exception);
                return;
            }

            if (status == SpeakerWriteStatus.Applied)
            {
                NotifySpeakerProfileChanged();
                return;
            }
            if (status != SpeakerWriteStatus.NeedsElevation)
            {
                AppLog.Error($"Could not apply DTS:X Ultra profile from menu: {profile} (status={status})");
                return;
            }
            dtsEscalation = true;
        }

        if (dtsEscalation)
        {
            await HardwareCommand.ApplyAsync(
                () => PrivilegedHardware.TryRunAudioProfileTaskAsync(profile),
                "--set-audio-profile",
                profile.ToString(),
                L.T("Не удалось применить звуковой профиль.",
                    "Could not apply the audio profile.",
                    "无法应用音效模式。"),
                () =>
                {
                    // The privileged task verified its write, so keep the new value even if
                    // user-mode Read still fails (for example Proc 0 access denied).
                    DtsAudioRpc.RecordConfirmedProfile(profile);
                    NotifySpeakerProfileChanged();
                    _ = Task.Run(DtsAudioRpc.Read);
                });
            return;
        }

        await HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunAudioProfileTaskAsync(profile),
            "--set-audio-profile",
            profile.ToString(),
            L.T("Не удалось применить звуковой профиль.",
                "Could not apply the audio profile.",
                "无法应用音效模式。"),
            NotifySpeakerProfileChanged);
    }

    /// <summary>
    /// Writes the microphone pickup mode in user mode first. Escalates through the privileged
    /// task only when the active backend reports <see cref="MicrophoneWriteStatus.NeedsElevation"/>
    /// (for example <c>E_ACCESSDENIED</c> on Senary <c>IPropertyStore</c>).
    /// </summary>
    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyMicrophoneAsync(MicrophoneScene scene, Action<Task<MicrophoneWriteStatus>>? late = null)
    {
        AppLog.Info($"Microphone pickup scene requested: {scene}");
        if (!TryBeginMicrophoneWrite())
        {
            AppLog.Info($"Microphone scene write skipped because a previous write is still in progress: {scene}");
            return (HardwareApplyOutcome.Busy, L.T(
                "Предыдущее изменение режима микрофона ещё выполняется.",
                "The previous microphone change is still running.",
                "上一项麦克风模式切换仍在进行中。"));
        }

        MicrophoneWriteStatus status;
        try
        {
            var worker = StartMicrophoneWrite(scene);
            try
            {
                status = await worker.WaitAsync(MicrophoneOperationTimeout);
            }
            catch (TimeoutException)
            {
                late?.Invoke(worker);
                throw;
            }
        }
        catch (TimeoutException exception)
        {
            AppLog.Error($"Microphone scene write timed out (unconfirmed): {scene}");
            return MapMicrophoneWriteException(exception);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not change microphone scene to {scene}", exception);
            return MapMicrophoneWriteException(exception);
        }

        if (status == MicrophoneWriteStatus.NeedsElevation)
        {
            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunMicrophoneSceneTaskAsync(scene),
                "--set-microphone-scene",
                scene.ToString());
            if (outcome == HardwareApplyOutcome.Applied)
                MicrophoneSceneController.CommitAppliedWrite(scene);
            return (outcome, error);
        }

        return status == MicrophoneWriteStatus.Applied
            ? (HardwareApplyOutcome.Applied, null)
            : (HardwareApplyOutcome.Failed, L.T(
                "Драйвер не принял режим микрофона.",
                "The driver did not accept the microphone mode.",
                "驱动没有接受麦克风拾音模式。"));
    }

    internal static async Task ApplyMicrophoneFromMenuAsync(MicrophoneScene scene)
    {
        AppLog.Info($"Microphone pickup scene requested from menu: {scene}");
        if (!TryBeginMicrophoneWrite())
        {
            AppLog.Info($"Microphone scene write from menu skipped because a previous write is still in progress: {scene}");
            MessageBox.Show(L.T(
                "Предыдущее изменение режима микрофона ещё выполняется.",
                "The previous microphone change is still running.",
                "上一项麦克风模式切换仍在进行中。"),
                "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        MicrophoneWriteStatus status;
        try
        {
            status = await StartMicrophoneWrite(scene).WaitAsync(MicrophoneOperationTimeout);
        }
        catch (TimeoutException exception)
        {
            AppLog.Error($"Microphone scene write timed out from menu (unconfirmed): {scene}");
            var (_, message) = MapMicrophoneWriteException(exception);
            MessageBox.Show(message ?? string.Empty, "Honor MagicBook Helper",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not switch microphone pickup mode to {scene}", exception);
            return;
        }

        if (status == MicrophoneWriteStatus.NeedsElevation)
        {
            await HardwareCommand.ApplyAsync(
                () => PrivilegedHardware.TryRunMicrophoneSceneTaskAsync(scene),
                "--set-microphone-scene",
                scene.ToString(),
                L.T("Не удалось переключить режим микрофона.",
                    "Could not switch the microphone pickup mode.",
                    "无法切换麦克风拾音模式。"),
                // The privileged child wrote the driver: commit the mode in this process instead
                // of re-reading immediately, which could race a stale in-flight read.
                () => MicrophoneSceneController.CommitAppliedWrite(scene));
        }
        else if (status != MicrophoneWriteStatus.Applied)
        {
            AppLog.Error($"Could not switch microphone pickup mode to {scene} (status={status})");
        }
    }

    /// <summary>
    /// Writes call noise reduction (downlink playback) in pure user mode with a 5 s UI timeout
    /// and single-flight protection so a stalled audio service cannot stack threads.
    /// </summary>
    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyCallNoiseReductionAsync(bool enabled)
    {
        AppLog.Info($"Call noise reduction requested: {enabled}");
        if (!TryBeginCallNoiseWrite())
        {
            AppLog.Info($"Call noise reduction write skipped because a previous write is still in progress: {enabled}");
            return (HardwareApplyOutcome.Busy, CallNoiseBusyMessage());
        }

        return await ApplyCallNoiseReductionOwnedAsync(enabled);
    }

    internal static Task<(bool? Target, HardwareApplyOutcome Outcome, string? Error)> ToggleCallNoiseReductionAsync(
        Func<bool> canApply)
        => ToggleCallNoiseReductionCoreAsync(ReadCallNoiseReductionAsync, canApply, ApplyCallNoiseReductionOwnedAsync);

    internal static async Task<(bool? Target, HardwareApplyOutcome Outcome, string? Error)> ToggleCallNoiseReductionCoreAsync(
        Func<Task<bool?>> readCurrent,
        Func<bool> canApply,
        Func<bool, Task<(HardwareApplyOutcome Outcome, string? Error)>> applyOwned)
    {
        if (!TryBeginCallNoiseWrite())
            return (null, HardwareApplyOutcome.Busy, CallNoiseBusyMessage());

        bool? target = null;
        try
        {
            // Hold the write slot while choosing the target, including against device-change replay.
            var current = await readCurrent();
            if (current is { } enabled && canApply())
                target = !enabled;
        }
        finally
        {
            if (target is null)
                EndCallNoiseWrite();
        }

        if (target is not { } requested)
            return (null, HardwareApplyOutcome.Failed, L.T(
                "Не удалось прочитать текущее состояние шумоподавления звонков.",
                "Could not read the current call noise reduction state.",
                "无法读取当前通话降噪状态。"));

        // The apply worker owns the slot from here until the underlying write exits.
        var (outcome, error) = await applyOwned(requested);
        return (requested, outcome, error);
    }

    private static string CallNoiseBusyMessage() => L.T(
        "Предыдущее изменение шумоподавления ещё выполняется.",
        "The previous call noise reduction change is still running.",
        "上一项通话降噪切换仍在进行中。");

    private static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyCallNoiseReductionOwnedAsync(bool enabled)
    {
        CallNoiseReductionWriteStatus status;
        try
        {
            status = await StartCallNoiseWriteWithTimeout(enabled);
        }
        catch (TimeoutException exception)
        {
            AppLog.Error($"Call noise reduction write timed out (unconfirmed): {enabled}");
            return MapCallNoiseWriteException(exception);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not change call noise reduction to {enabled}", exception);
            return MapCallNoiseWriteException(exception);
        }

        return status switch
        {
            CallNoiseReductionWriteStatus.Applied => (HardwareApplyOutcome.Applied, null),
            CallNoiseReductionWriteStatus.Unsupported => (HardwareApplyOutcome.Failed, L.T(
                "Текущее устройство вывода не поддерживает шумоподавление звонков.",
                "The current output device does not support call noise reduction.",
                "当前输出设备不支持通话降噪。")),
            _ => (HardwareApplyOutcome.Failed, L.T(
                "Драйвер не принял настройку шумоподавления звонков.",
                "The driver did not accept the call noise reduction setting.",
                "驱动没有接受通话降噪设置。"))
        };
    }

    internal static async Task ToggleCallNoiseReductionFromMenuAsync()
    {
        AppLog.Info("Call noise reduction toggle requested from menu");
        var (_, outcome, error) = await ToggleCallNoiseReductionAsync(static () => true);
        if (outcome != HardwareApplyOutcome.Applied)
            MessageBox.Show(error ?? string.Empty, "Honor MagicBook Helper",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// Replays the user's preferred call noise reduction state after a render endpoint change.
    /// Never probes or writes when no user preference has been saved yet. When a preference
    /// exists but the backend is not resolved yet, triggers background probing and defers;
    /// when an interactive write is in flight, defers so <see cref="CallNoiseSyncService"/> can retry.
    /// </summary>
    internal static CallNoiseSyncOutcome SyncCallNoiseForDeviceChange(string reason)
        => SyncCallNoiseForDeviceChangeCore(
            reason,
            () => CallNoiseReductionController.CachedBackend,
            () => HardwareSettings.CallNoiseReductionPreferred,
            () =>
            {
                var status = CallNoiseReductionController.TryStartBackgroundProbe(out var retryAfterMs);
                return (status, retryAfterMs);
            },
            TryBeginCallNoiseWrite,
            target => Volatile.Write(ref _callNoiseInFlightTargetRaw, target ? 1 : 0),
            CallNoiseReductionController.SyncPreferredState,
            EndCallNoiseWrite,
            RaiseCallNoiseWriteCompleted,
            AppLog.Info,
            AppLog.Error);

    internal static CallNoiseSyncOutcome SyncCallNoiseForDeviceChangeCore(
        string reason,
        Func<CallNoiseReductionBackendKind> getBackend,
        Func<bool?> readPreferred,
        Func<(CallNoiseProbeScheduleStatus Status, long RetryAfterMilliseconds)> tryStartBackgroundProbe,
        Func<bool> tryBeginWrite,
        Action<bool> setInFlightTarget,
        Func<bool, CallNoiseReductionWriteStatus?> syncPreferred,
        Action endWrite,
        Action<bool, CallNoiseReductionWriteStatus> raiseCompleted,
        Action<string> logInfo,
        Action<string, Exception> logError)
    {
        if (!tryBeginWrite())
        {
            logInfo($"Call noise reduction device-change sync deferred ({reason}) because a write is already in progress");
            return new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.DeferredBusy);
        }

        CallNoiseReductionWriteStatus? result = null;
        bool target = false;
        // Release the write slot exactly once before calling probe scheduling or completion handlers.
        var lockHeld = true;
        try
        {
            bool? preferred;
            try
            {
                preferred = readPreferred();
            }
            catch (Exception exception)
            {
                logError($"Could not read call noise reduction preference for device-change sync ({reason})", exception);
                return new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.DeferredReadError);
            }

            if (preferred is not { } resolvedTarget)
                return new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.SkippedNoPreference);

            target = resolvedTarget;
            if (getBackend() == CallNoiseReductionBackendKind.None)
            {
                lockHeld = false;
                endWrite();
                logInfo($"Call noise reduction device-change sync deferred ({reason}): backend not resolved yet; requesting probe");
                try
                {
                    var (probeStatus, retryAfterMs) = tryStartBackgroundProbe();
                    return new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.DeferredNoBackend, probeStatus, retryAfterMs);
                }
                catch (Exception exception)
                {
                    logError($"Could not start background call noise reduction probe ({reason})", exception);
                    return new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.DeferredNoBackend, CallNoiseProbeScheduleStatus.Cooldown, 0);
                }
            }

            setInFlightTarget(target);
            try
            {
                result = syncPreferred(target);
            }
            catch (Exception exception)
            {
                result = CallNoiseReductionWriteStatus.Failed;
                logError($"Call noise reduction device-change sync failed ({reason})", exception);
            }
        }
        finally
        {
            if (lockHeld)
            {
                lockHeld = false;
                endWrite();
            }
        }

        if (result is { } status)
            raiseCompleted(target, status);

        return new CallNoiseSyncOutcome(result == CallNoiseReductionWriteStatus.Failed
            ? CallNoiseSyncAttemptResult.DeferredWriteError : CallNoiseSyncAttemptResult.Completed);
    }
}
