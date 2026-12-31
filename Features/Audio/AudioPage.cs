namespace HonorMagicBookHelper;

/// <summary>
/// The two halves of PC Manager's smart audio page that can be reproduced here: the speaker
/// presets and the microphone pickup modes. Both are settings the driver already understands -
/// the window writes them, reads them back, and shows what the driver reports rather than
/// claiming an effect it cannot measure.
///
/// Each card is built only when its store exists, so a machine with one of them still gets a
/// usable page and a machine with neither never sees the page at all.
/// </summary>
internal sealed class AudioPage : ControlPanelPage
{
    private readonly List<(AudioProfile Profile, RadioButton Button)> _profiles = [];
    private readonly List<(MicrophoneScene Scene, RadioButton Button)> _scenes = [];
    private CheckBox? _callNoiseSwitch;
    private Label? _speakerStatus;
    private Label? _microphoneStatus;
    private Label? _callNoiseStatus;
    private bool _updating;
    private bool _busy;
    private bool _microphoneBusy;
    private bool _callNoiseBusy;
    private bool _callNoiseReadFailed;
    private bool _callNoiseHasActionError;
    private bool _callNoiseReadRetryArmed;
    private int _speakerRefreshGeneration;
    private int _microphoneRefreshGeneration;
    private int _callNoiseRefreshGeneration;
    private int _speakerGeneration;
    private int _microphoneGeneration;
    private int _callNoiseGeneration;
    private AudioProfile? _pendingDtsProfile;
    private AudioProfile? _pendingDtsNeedsElevationProfile;
    private int _pendingDtsGeneration;
    private bool? _pendingCallNoiseTarget;
    private int _pendingCallNoiseGeneration;

    internal bool HasSpeakerCard => _profiles.Count > 0;

    internal bool HasMicrophoneCard => _scenes.Count > 0;

    internal bool HasCallNoiseCard => _callNoiseSwitch is not null;

    internal AudioPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Звук", "Audio", "音频"));

        if (SpeakerEffectController.IsAvailable)
            BuildSpeakerCard();

        if (MicrophoneSceneController.IsAvailableCached)
            BuildMicrophoneCard();

        if (CallNoiseReductionController.IsAvailableCached)
            BuildCallNoiseCard();

        AudioController.DtsWriteCompleted += OnDtsWriteCompleted;
        AudioController.CallNoiseWriteCompleted += OnCallNoiseWriteCompleted;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            AudioController.DtsWriteCompleted -= OnDtsWriteCompleted;
            AudioController.CallNoiseWriteCompleted -= OnCallNoiseWriteCompleted;
        }
        base.Dispose(disposing);
    }

    private void OnDtsWriteCompleted(AudioProfile profile, SpeakerWriteStatus status)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || _pendingDtsProfile != profile || _pendingDtsGeneration != _speakerGeneration)
                    return;

                if (status == SpeakerWriteStatus.NeedsElevation)
                {
                    if (_busy)
                    {
                        _pendingDtsNeedsElevationProfile = profile;
                        return;
                    }
                    _pendingDtsProfile = null;
                    _ = CompleteLateDtsNeedsElevationAsync(profile);
                    return;
                }
                _pendingDtsProfile = null;
                if (_speakerStatus is { } statusLabel)
                {
                    if (status == SpeakerWriteStatus.Applied)
                        SetApplied(statusLabel);
                    else if (status == SpeakerWriteStatus.NeedsElevation)
                        SetStatus(statusLabel, DescribeOutcome(HardwareApplyOutcome.Failed, L.T(
                            "Для применения профиля DTS:X Ultra требуются права администратора.",
                            "Administrator rights are required to apply the DTS:X Ultra profile.",
                            "应用该 DTS:X Ultra 音效模式需要管理员权限。")), AppTheme.Danger);
                    else
                        SetStatus(statusLabel, DescribeOutcome(HardwareApplyOutcome.Failed, L.T(
                            "Служба DTS:X Ultra не приняла профиль звука.",
                            "DTS:X Ultra did not accept the audio profile.",
                            "DTS:X Ultra 没有接受该音效模式。")), AppTheme.Danger);
                }

                _ = RefreshSpeakerAsync();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void BuildSpeakerCard()
    {
        var isNahimic = SpeakerEffectController.ActiveBackend == SpeakerBackendKind.Nahimic;
        var card = CreateSection(
            L.T("Воспроизведение", "Speaker playback", "扬声器播放效果"),
            isNahimic
                ? L.T("«Динамический» подстраивается под звук. Некоторым плеерам нужен перезапуск воспроизведения.",
                    "Dynamic adapts to audio. Some players need playback restarted to take effect.",
                    "「动态」随内容自动调整，部分播放器需重新开始播放生效。")
                : L.T("Некоторым плеерам нужен перезапуск воспроизведения.",
                    "Some players need playback restarted to take effect.",
                    "部分播放器需重新开始播放生效。"),
            PanelIcon.Speaker);

        var choices = new List<RadioButton>();
        foreach (var profile in SpeakerEffectController.Profiles)
        {
            var value = profile;
            // No per-option icon: the profile is a name, and the icons this page used to
            // borrow (display, bolt, gear) described a different page's subject.
            var button = CreateChoice(SpeakerEffectController.Name(value));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyProfileAsync(value);
            };

            _profiles.Add((value, button));
            choices.Add(button);
        }

        card.Controls.Add(CreateChoiceGrid(choices));

        _speakerStatus = CreateStatusLabel();
        card.Controls.Add(_speakerStatus);
    }

    private void BuildMicrophoneCard()
    {
        var card = CreateSection(
            L.T("Микрофон", "Microphone", "麦克风拾音"),
            null,
            PanelIcon.Microphone);

        var buttons = new List<RadioButton>();
        foreach (var scene in new[] { MicrophoneScene.Single, MicrophoneScene.Group, MicrophoneScene.Ambient })
        {
            var value = scene;
            var button = CreateChoice(MicrophoneSceneController.Name(value));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyMicrophoneAsync(value);
            };

            _scenes.Add((scene, button));
            buttons.Add(button);
        }

        card.Controls.Add(CreateChoiceGroup(buttons));

        _microphoneStatus = CreateStatusLabel();
        card.Controls.Add(_microphoneStatus);
    }

    private void BuildCallNoiseCard()
    {
        var card = CreateSection(
            L.T("Шумоподавление звонков", "Call noise reduction", "通话降噪"),
            L.T("Уменьшает фоновый шум голоса собеседника во время звонков.",
                "Reduces background noise from the other caller during calls.",
                "降低通话时对方传来的背景噪声。"),
            PanelIcon.Speaker);

        var toggle = CreateSwitch(
            L.T("Включить шумоподавление звонков", "Enable call noise reduction", "启用通话降噪"),
            PanelIcon.Power);
        toggle.Checked = AudioController.CachedCallNoiseReduction == true;
        toggle.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyCallNoiseAsync(toggle.Checked);
        };
        card.Controls.Add(toggle);
        _callNoiseSwitch = toggle;

        _callNoiseStatus = CreateStatusLabel();
        card.Controls.Add(_callNoiseStatus);
    }

    private void OnCallNoiseWriteCompleted(bool target, CallNoiseReductionWriteStatus status)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || _pendingCallNoiseTarget != target || _pendingCallNoiseGeneration != _callNoiseGeneration)
                    return;

                _pendingCallNoiseTarget = null;
                if (_callNoiseStatus is { } statusLabel)
                {
                    if (status == CallNoiseReductionWriteStatus.Applied)
                    {
                        _callNoiseHasActionError = false;
                        _callNoiseReadFailed = false;
                        SetApplied(statusLabel);
                    }
                    else if (status == CallNoiseReductionWriteStatus.Unsupported)
                    {
                        _callNoiseHasActionError = true;
                        SetStatus(statusLabel, DescribeOutcome(HardwareApplyOutcome.Failed, L.T(
                            "Текущее устройство вывода не поддерживает шумоподавление звонков.",
                            "The current output device does not support call noise reduction.",
                            "当前输出设备不支持通话降噪。")), AppTheme.Danger);
                    }
                    else
                    {
                        _callNoiseHasActionError = true;
                        SetStatus(statusLabel, DescribeOutcome(HardwareApplyOutcome.Failed, L.T(
                            "Драйвер не принял настройку шумоподавления звонков.",
                            "The driver did not accept the call noise reduction setting.",
                            "驱动没有接受通话降噪设置。")), AppTheme.Danger);
                    }
                }

                if (status != CallNoiseReductionWriteStatus.Applied)
                    SetCallNoiseSwitchSilently(!target);

                _ = RefreshCallNoiseAsync();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        // DI-A1: read speaker, microphone, and call noise reduction independently so a hung
        // backend RPC cannot stall updates to the other cards.
        if (_profiles.Count > 0)
            _ = RefreshSpeakerAsync();
        if (_scenes.Count > 0)
            _ = RefreshMicrophoneAsync();
        if (_callNoiseSwitch is not null)
            _ = RefreshCallNoiseAsync();
    }

    private async Task RefreshSpeakerAsync()
    {
        var generation = ++_speakerRefreshGeneration;
        AudioProfile? profile;
        try
        {
            profile = await Task.Run(() => AudioController.Current);
        }
        catch (Exception exception)
        {
            AppLog.Error("Background speaker audio state read failed", exception);
            return;
        }

        if (IsDisposed || generation != _speakerRefreshGeneration || _busy)
            return;

        _updating = true;
        try
        {
            foreach (var (value, button) in _profiles)
                button.Checked = profile == value;
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task RefreshMicrophoneAsync()
    {
        var generation = ++_microphoneRefreshGeneration;
        MicrophoneScene? scene;
        try
        {
            scene = await AudioController.ReadMicrophoneAsync();
        }
        catch (Exception exception)
        {
            AppLog.Error("Background microphone audio state read failed", exception);
            return;
        }

        if (IsDisposed || generation != _microphoneRefreshGeneration || _microphoneBusy)
            return;

        _updating = true;
        try
        {
            foreach (var (value, button) in _scenes)
                button.Checked = scene == value;
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task RefreshCallNoiseAsync()
    {
        var generation = ++_callNoiseRefreshGeneration;
        bool? enabled;
        try
        {
            enabled = await AudioController.ReadCallNoiseReductionAsync();
        }
        catch (Exception exception)
        {
            AppLog.Error("Background call noise reduction state read failed", exception);
            return;
        }

        if (IsDisposed || generation != _callNoiseRefreshGeneration || _callNoiseBusy || _callNoiseSwitch is null)
            return;

        if (enabled is not { } value)
        {
            if (_callNoiseStatus is { } statusLabel && !_callNoiseHasActionError)
            {
                _callNoiseReadFailed = true;
                SetStatus(statusLabel, L.T(
                    "Не удалось прочитать состояние.",
                    "Could not read current state.",
                    "无法读取当前状态。"));
            }
            if (!_callNoiseReadRetryArmed && !_callNoiseBusy)
            {
                _callNoiseReadRetryArmed = true;
                _ = RetryCallNoiseReadAsync();
            }
            return;
        }
        _callNoiseReadRetryArmed = false;

        if (_callNoiseReadFailed && _callNoiseStatus is { } clearedLabel)
        {
            _callNoiseReadFailed = false;
            SetStatus(clearedLabel, null);
        }

        SetCallNoiseSwitchSilently(value);
    }

    private async Task RetryCallNoiseReadAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (!IsDisposed && !_callNoiseBusy)
            await RefreshCallNoiseAsync();
        else
            _callNoiseReadRetryArmed = false;
    }

    private void SetCallNoiseSwitchSilently(bool value)
    {
        if (_callNoiseSwitch is null || _callNoiseSwitch.Checked == value)
            return;

        _updating = true;
        try
        {
            _callNoiseSwitch.Checked = value;
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task ApplyCallNoiseAsync(bool enabled)
    {
        if (_callNoiseBusy)
        {
            RefreshState();
            return;
        }

        _callNoiseBusy = true;
        var generation = ++_callNoiseGeneration;
        var previousPending = _pendingCallNoiseTarget;
        _pendingCallNoiseTarget = enabled;
        _pendingCallNoiseGeneration = generation;
        _callNoiseHasActionError = false;
        _callNoiseReadFailed = false;

        if (_callNoiseStatus is not null)
            SetBusy(_callNoiseStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        if (_callNoiseSwitch is not null)
            _callNoiseSwitch.Enabled = false;

        HardwareApplyOutcome outcome = HardwareApplyOutcome.Failed;
        string? error = null;
        try
        {
            (outcome, error) = await AudioController.ApplyCallNoiseReductionAsync(enabled);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unexpected call noise reduction error for {enabled}", exception);
            error = L.T(
                "Драйвер не принял настройку шумоподавления звонков.",
                "The driver did not accept the call noise reduction setting.",
                "驱动没有接受通话降噪设置。");
        }
        finally
        {
            _callNoiseBusy = false;
        }

        if (IsDisposed || generation != _callNoiseGeneration)
            return;

        if (_callNoiseSwitch is not null)
            _callNoiseSwitch.Enabled = true;

        if (_callNoiseStatus is not null)
        {
            if (outcome == HardwareApplyOutcome.Applied)
            {
                if (_pendingCallNoiseGeneration == generation)
                    _pendingCallNoiseTarget = null;
                _callNoiseHasActionError = false;
                SetApplied(_callNoiseStatus);
            }
            else
            {
                if (outcome == HardwareApplyOutcome.Busy)
                {
                    var inFlight = AudioController.InFlightCallNoiseTarget;
                    if (inFlight == enabled)
                    {
                        _pendingCallNoiseTarget = enabled;
                        _pendingCallNoiseGeneration = generation;
                    }
                    else if (previousPending is { } prior && (inFlight is null || inFlight == prior))
                    {
                        _pendingCallNoiseTarget = prior;
                        _pendingCallNoiseGeneration = generation;
                    }
                    else if (inFlight is { } activeTarget)
                    {
                        _pendingCallNoiseTarget = activeTarget;
                        _pendingCallNoiseGeneration = generation;
                    }
                    else if (_pendingCallNoiseTarget is null)
                    {
                        // Completion already rendered the final status. Otherwise keep
                        // the pre-registered target for the queued completion callback.
                        RefreshState();
                        return;
                    }
                }
                else if (_pendingCallNoiseGeneration == generation)
                {
                    _pendingCallNoiseTarget = null;
                }

                _callNoiseHasActionError = outcome != HardwareApplyOutcome.Declined;
                SetStatus(_callNoiseStatus, DescribeOutcome(outcome, error),
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
            }
        }

        // Revert on definitive non-Applied outcomes (never on unconfirmed Busy/timeout) so a
        // subsequent failed live read cannot leave the switch contradicting the error message.
        if (outcome is HardwareApplyOutcome.Failed or HardwareApplyOutcome.Declined)
            SetCallNoiseSwitchSilently(!enabled);

        RefreshState();
    }

    private async Task ApplyMicrophoneAsync(MicrophoneScene scene)
    {
        if (_microphoneBusy)
        {
            RefreshState();
            return;
        }

        _microphoneBusy = true;
        var generation = ++_microphoneGeneration;
        if (_microphoneStatus is not null)
            SetBusy(_microphoneStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        foreach (var (_, button) in _scenes)
            button.Enabled = false;

        HardwareApplyOutcome outcome = HardwareApplyOutcome.Failed;
        string? error = null;
        try
        {
            Task<MicrophoneWriteStatus>? pending = null;
            (outcome, error) = await AudioController.ApplyMicrophoneAsync(scene, worker => pending = worker);
            if (pending is not null)
                _ = CompleteLateMicrophoneAsync(pending, scene, generation);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unexpected microphone scene error for {scene}", exception);
            error = L.T(
                "Драйвер не принял режим микрофона.",
                "The driver did not accept the microphone mode.",
                "驱动没有接受麦克风拾音模式。");
        }
        finally
        {
            _microphoneBusy = false;
        }

        if (IsDisposed || generation != _microphoneGeneration)
            return;

        foreach (var (_, button) in _scenes)
            button.Enabled = true;

        if (_microphoneStatus is not null)
        {
            if (outcome == HardwareApplyOutcome.Applied)
                SetApplied(_microphoneStatus);
            else
                SetStatus(_microphoneStatus, DescribeOutcome(outcome, error),
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        }

        RefreshState();
    }

    private async Task CompleteLateMicrophoneAsync(
        Task<MicrophoneWriteStatus> worker, MicrophoneScene scene, int generation)
    {
        MicrophoneWriteStatus result;
        try
        {
            result = await worker;
        }
        catch (Exception exception)
        {
            AppLog.Error("Late microphone write failed", exception);
            result = MicrophoneWriteStatus.Failed;
        }
        if (IsDisposed || generation != _microphoneGeneration)
            return;
        if (result == MicrophoneWriteStatus.NeedsElevation)
        {
            if (!_microphoneBusy)
                await ApplyMicrophoneAsync(scene);
            return;
        }
        if (_microphoneBusy)
            return;

        var outcome = result == MicrophoneWriteStatus.Applied
            ? HardwareApplyOutcome.Applied
            : HardwareApplyOutcome.Failed;
        var error = outcome == HardwareApplyOutcome.Applied ? null : L.T(
            "Не удалось изменить режим микрофона.",
            "Could not change the microphone mode.", "无法更改麦克风模式。");
        if (_microphoneStatus is not null)
        {
            if (outcome == HardwareApplyOutcome.Applied)
                SetApplied(_microphoneStatus);
            else
                SetStatus(_microphoneStatus, DescribeOutcome(outcome, error), AppTheme.Danger);
        }
        RefreshState();
    }

    private async Task CompleteLateDtsNeedsElevationAsync(AudioProfile profile)
    {
        if (IsDisposed || _busy)
            return;
        _busy = true;
        try
        {
            var (outcome, error) = await AudioController.EscalateDtsProfileAsync(profile);
            if (IsDisposed)
                return;
            if (_speakerStatus is { } status)
            {
                if (outcome == HardwareApplyOutcome.Applied)
                    SetApplied(status);
                else
                    SetStatus(status, DescribeOutcome(outcome, error),
                        outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
            }
            _ = RefreshSpeakerAsync();
        }
        catch (Exception exception)
        {
            AppLog.Error("Late DTS escalation failed", exception);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ApplyProfileAsync(AudioProfile profile)
    {
        if (_busy)
        {
            RefreshState();
            return;
        }

        _busy = true;
        var generation = ++_speakerGeneration;
        var previousPendingProfile = _pendingDtsProfile;
        var isDts = SpeakerEffectController.ActiveBackend == SpeakerBackendKind.DtsXUltra;
        if (isDts)
        {
            // Set before awaiting so a native completion arriving right after WaitAsync(5s)
            // times out cannot beat the continuation and miss reconciliation.
            _pendingDtsProfile = profile;
            _pendingDtsGeneration = generation;
        }
        else
        {
            _pendingDtsProfile = null;
        }
        var status = _speakerStatus;
        if (status is not null)
            SetBusy(status, L.T("Применяется…", "Applying…", "正在应用…"));
        foreach (var (_, button) in _profiles)
            button.Enabled = false;

        HardwareApplyOutcome outcome = HardwareApplyOutcome.Failed;
        string? error = null;
        var escalatedAfterTimeout = false;
        try
        {
            (outcome, error) = await AudioController.ApplyAsync(profile);
            var lateElevation = _pendingDtsNeedsElevationProfile == profile;
            _pendingDtsNeedsElevationProfile = null;
            if (outcome == HardwareApplyOutcome.Busy && isDts && lateElevation)
            {
                var escalated = await AudioController.EscalateDtsProfileAsync(profile);
                outcome = escalated.Outcome;
                error = escalated.Error;
                escalatedAfterTimeout = true;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unexpected audio profile error for {profile}", exception);
            error = L.T(
                "Не удалось применить звуковой профиль.",
                "Could not apply the audio profile.",
                "无法应用音效模式。");
        }
        finally
        {
            _busy = false;
        }

        if (IsDisposed || generation != _speakerGeneration)
            return;

        foreach (var (_, button) in _profiles)
            button.Enabled = true;

        if (status is not null)
        {
            if (outcome == HardwareApplyOutcome.Applied)
            {
                if (_pendingDtsGeneration == generation)
                    _pendingDtsProfile = null;
                SetApplied(status);
            }
            else
            {
                if (escalatedAfterTimeout && _pendingDtsGeneration == generation)
                    _pendingDtsProfile = null;
                if (outcome == HardwareApplyOutcome.Busy && isDts && !escalatedAfterTimeout)
                {
                    // Only track this profile if it is the write actually in flight; an immediate
                    // Busy rejection must not overwrite reconciliation for an earlier timed-out write.
                    var inFlight = AudioController.InFlightDtsProfile;
                    if (inFlight == profile)
                    {
                        _pendingDtsProfile = profile;
                        _pendingDtsGeneration = generation;
                    }
                    else if (previousPendingProfile is { } prior && (inFlight is null || inFlight == prior))
                    {
                        _pendingDtsProfile = prior;
                        _pendingDtsGeneration = generation;
                    }
                    else if (inFlight is { } activeProfile)
                    {
                        _pendingDtsProfile = activeProfile;
                        _pendingDtsGeneration = generation;
                    }
                    else if (_pendingDtsProfile is null)
                    {
                        // Completion already rendered the final status. Otherwise keep
                        // the pre-registered target for the queued completion callback.
                        RefreshState();
                        return;
                    }
                }
                else if (_pendingDtsGeneration == generation)
                {
                    _pendingDtsProfile = null;
                }

                SetStatus(status, DescribeOutcome(outcome, error),
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
            }
        }

        RefreshState();
    }
}
