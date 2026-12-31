namespace HonorMagicBookHelper;

/// <summary>
/// Touchpad and touchscreen. Haptics and gestures live in the touchpad firmware,
/// the touchscreen is a separate device in the tree, which is why the sections are shown
/// only on machines that actually have the corresponding hardware.
/// </summary>
internal sealed class TouchpadPage : ControlPanelPage
{
    private readonly List<(TouchpadPressureSensitivity Level, RadioButton Button)> _pressureButtons = [];
    private readonly List<(TouchpadHapticsLevel Level, RadioButton Button)> _hapticsButtons = [];
    // The sections are built by methods, so the fields are not readonly; each one is
    // assigned once, and only if the hardware is supported.
    private bool _hasFeelSection;
    private Label? _feelDefault;
    private Label? _feelStatus;
    private Label? _empty;
    private Card? _touchpadCard;
    private readonly List<Control> _gestureControls = [];
    private TouchpadEdgeGesture[] _builtGestures = [];
    private CheckBox? _brightnessGesture;
    private CheckBox? _volumeGesture;
    private CheckBox? _controlCenterGesture;
    private CheckBox? _windowCornerGesture;
    private Label? _gestureStatus;
    private CheckBox? _touchscreen;
    private Label? _touchscreenNote;
    private Label? _touchscreenStatus;
    private bool _updating;
    private bool _busy;
    private bool _refreshPending;
    private int _touchscreenGeneration;

    internal TouchpadPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Сенсорный ввод", "Touch", "触控"));

        var hasTouchpad = TouchpadVendorLink.IsSupported();
        var hasTouchscreen = TouchscreenController.IsSupported();

        if (hasTouchpad)
            BuildTouchpadCard();

        // A different device with its own controller and its own on/off switch: it gets
        // its own card, not a third group under the touchpad's gestures.
        if (hasTouchscreen)
            BuildTouchscreenSection();

        if (!hasTouchpad && !hasTouchscreen)
        {
            AddToStack(_empty = new Label
            {
                Text = L.T(
                    "Этот компьютер не предоставляет настроек тачпада или сенсорного экрана.",
                    "This computer exposes no touchpad or touchscreen settings.",
                    "本机没有可调节的触控板或触摸屏。"),
                Font = AppTheme.BaseFont,
                ForeColor = AppTheme.Muted,
                AutoSize = true
            });
        }
    }

    private void BuildTouchpadCard()
    {
        // One card, two groups: press feedback and the edge gestures belong to the
        // same device and to the same register block, so a rule separates them
        // instead of a second border.
        var card = CreateCard();
        _touchpadCard = card;
        AddSectionHeader(card,
            L.T("Тачпад", "Touchpad", "触控板"),
            null,
            out _, PanelIcon.Touchpad);
        _hasFeelSection = TouchpadVendorLink.SupportsForcePadFeel;
        if (_hasFeelSection)
            BuildFeelSection(card);
        RebuildGestureSection();
    }

    /// <summary>
    /// Tone of the selected strength. The tint says "this level", not "this is wrong": the
    /// two ends keep the muted and the accent border, and the middle one keeps the steel
    /// blue so a strong setting never reads as a warning.
    /// </summary>
    private static Tone TintForHaptics(TouchpadHapticsLevel level) => level switch
    {
        TouchpadHapticsLevel.Low => Tone.Info,
        TouchpadHapticsLevel.Medium => Tone.Accent,
        _ => Tone.Accent
    };

    /// <summary>Press sensitivity has only two levels; low is neutral, high is the firmer one.</summary>
    private static Tone TintForPressure(TouchpadPressureSensitivity level) => level switch
    {
        TouchpadPressureSensitivity.Low => Tone.Info,
        _ => Tone.Accent
    };

    private void BuildFeelSection(Card card)
    {
        var pressureChoices = new List<RadioButton>();
        foreach (var (level, ru, en, zh) in new[]
                 {
                     (TouchpadPressureSensitivity.Low, "Низкая", "Low", "低"),
                     (TouchpadPressureSensitivity.High, "Высокая", "High", "高")
                 })
        {
            // No icon on the options: the caption of the row already carries the pressure
            // icon, and the same one on both buttons said nothing the text did not.
            var button = CreateChoice(L.T(ru, en, zh), TintForPressure(level));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyPressureAsync(level);
            };
            _pressureButtons.Add((level, button));
            pressureChoices.Add(button);
        }
        card.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Чувствительность нажатия", "Press sensitivity", "按压灵敏度"),
            pressureChoices, icon: PanelIcon.Pressure));

        var hapticsChoices = new List<RadioButton>();
        foreach (var (level, ru, en, zh) in new[]
                 {
                     (TouchpadHapticsLevel.Low, "Низкая", "Low", "低"),
                     (TouchpadHapticsLevel.Medium, "Средняя", "Medium", "中"),
                     (TouchpadHapticsLevel.High, "Высокая", "High", "高")
                 })
        {
            // Text-only choices match the pressure row directly above; the row caption already
            // carries the haptics icon.
            var button = CreateChoice(L.T(ru, en, zh), TintForHaptics(level));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyHapticsAsync(level);
            };
            _hapticsButtons.Add((level, button));
            hapticsChoices.Add(button);
        }
        card.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Сила вибрации", "Vibration strength", "振动强度"),
            hapticsChoices, icon: PanelIcon.Haptics));

        _feelDefault = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, 0)
        };
        card.Controls.Add(_feelDefault);

        _feelStatus = CreateStatusLabel();
        card.Controls.Add(_feelStatus);
    }

    private static TouchpadEdgeGesture[] SupportedGestures()
        => TouchpadGesturesController.All
            .Where(TouchpadVendorLink.IsGestureSupported)
            .ToArray();

    /// <summary>
    /// Builds the gesture group from the capabilities currently known, and rebuilds it when
    /// that set changes. The bitmap arrives on the touchpad reader thread after the reader
    /// has started, which can be after this page was built: the switches are created again
    /// once it is there, so a gesture the firmware does not support never stays on screen.
    /// </summary>
    private void RebuildGestureSection()
    {
        var supported = SupportedGestures();
        if (supported.SequenceEqual(_builtGestures) && (_gestureControls.Count > 0) == (supported.Length > 0))
            return;
        if (_touchpadCard is null)
            return;

        foreach (var control in _gestureControls)
        {
            _touchpadCard.Controls.Remove(control);
            control.Dispose();
        }
        _gestureControls.Clear();
        _brightnessGesture = null;
        _volumeGesture = null;
        _controlCenterGesture = null;
        _windowCornerGesture = null;
        _gestureStatus = null;

        if (supported.Length > 0)
        {
            var existing = _touchpadCard.Controls.Cast<Control>().ToHashSet();
            if (_hasFeelSection)
                _touchpadCard.Controls.Add(CreateRule());
            BuildGestureSection(_touchpadCard, supported);
            _gestureControls.AddRange(
                _touchpadCard.Controls.Cast<Control>().Where(control => !existing.Contains(control)));
        }

        _builtGestures = supported;
    }

    private void BuildGestureSection(Card card, TouchpadEdgeGesture[] supported)
    {
        card.Controls.Add(CreateGroupCaption(
            L.T("Жесты и углы", "Edge & corner gestures", "边缘与角落手势")));

        var supportedSet = supported.ToHashSet();
        var entries = new (TouchpadEdgeGesture Gesture, string Text, PanelIcon Icon, Action<CheckBox> Assign)[]
        {
            (TouchpadEdgeGesture.Brightness,
                L.T("Левый край меняет яркость", "Left edge adjusts brightness", "左侧边缘调亮度"),
                PanelIcon.Sun, check => _brightnessGesture = check),
            (TouchpadEdgeGesture.Volume,
                L.T("Правый край меняет громкость", "Right edge adjusts volume", "右侧边缘调音量"),
                PanelIcon.Speaker, check => _volumeGesture = check),
            (TouchpadEdgeGesture.ControlCenter,
                L.T("Правый край открывает панель", "Right edge opens the panel", "右侧边缘打开面板"),
                PanelIcon.ControlCenter, check => _controlCenterGesture = check),
            (TouchpadEdgeGesture.WindowCorners,
                L.T("Углы закрывают или сворачивают", "Corners close or minimize", "角落关闭或最小化"),
                PanelIcon.WindowCorner, check => _windowCornerGesture = check)
        };

        var added = 0;
        foreach (var (gesture, text, icon, assign) in entries)
        {
            if (!supportedSet.Contains(gesture))
                continue;
            if (added > 0)
                card.Controls.Add(CreateSwitchRule());
            assign(AddGesture(card, text, icon, gesture));
            added++;
        }

        _gestureStatus = CreateStatusLabel();
        card.Controls.Add(_gestureStatus);
    }

    private CheckBox AddGesture(
        Card card, string text, PanelIcon icon, TouchpadEdgeGesture gesture)
    {
        var check = CreateSwitch(text, icon);
        check.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyGestureAsync(gesture, check.Checked);
        };
        card.Controls.Add(check);
        return check;
    }

    private void BuildTouchscreenSection()
    {
        var card = CreateSection(
            L.T("Сенсорный экран", "Touchscreen", "触摸屏"),
            L.T("При выключении сенсорный экран перестаёт отвечать.",
                "Turning it off stops touchscreen input.",
                "关闭后触摸屏停止响应。"),
            PanelIcon.Touchscreen);

        _touchscreen = CreateSwitch(
            L.T("Включить сенсорный экран", "Enable touchscreen", "启用触摸屏"), PanelIcon.Power);
        _touchscreen.Enabled = false;
        _touchscreen.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyTouchscreenAsync(!_touchscreen.Checked);
        };
        card.Controls.Add(_touchscreen);

        _touchscreenNote = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, 0),
            Visible = false
        };
        card.Controls.Add(_touchscreenNote);

        _touchscreenStatus = CreateStatusLabel();
        card.Controls.Add(_touchscreenStatus);
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        if (_busy)
        {
            // Remember that a refresh (for example a late 0E F0 00 capability reply) arrived
            // mid-operation so it still runs even if the in-flight write fails.
            _refreshPending = true;
            return;
        }

        _refreshPending = false;
        if (_touchpadCard is null && TouchpadVendorLink.IsSupported())
        {
            if (_empty is not null)
            {
                RemoveFromStack(_empty);
                _empty.Dispose();
                _empty = null;
            }
            BuildTouchpadCard();
        }
        _updating = true;

        if (_hasFeelSection)
        {
            var pressure = HardwareSettings.TouchpadPressure;
            foreach (var (level, button) in _pressureButtons)
                button.Checked = pressure == level;

            var haptics = HardwareSettings.TouchpadHaptics;
            foreach (var (level, button) in _hapticsButtons)
                button.Checked = haptics == level;
            if (_feelDefault is not null)
            {
                _feelDefault.Text = pressure is null || haptics is null
                    ? L.T("Невыбранное значение остаётся заводским.",
                        "An unselected value keeps the factory setting.",
                        "未选的项保持出厂设置。")
                    : string.Empty;
                _feelDefault.Visible = _feelDefault.Text.Length > 0;
            }
        }
        RebuildGestureSection();
        SynchronizeGesture(TouchpadEdgeGesture.Brightness, _brightnessGesture);
        SynchronizeGesture(TouchpadEdgeGesture.Volume, _volumeGesture);
        SynchronizeGesture(TouchpadEdgeGesture.ControlCenter, _controlCenterGesture);
        SynchronizeGesture(TouchpadEdgeGesture.WindowCorners, _windowCornerGesture);

        if (_touchscreen is not null)
            _ = RefreshTouchscreenAsync();

        _updating = false;
    }

    private async Task RefreshTouchscreenAsync()
    {
        var generation = ++_touchscreenGeneration;
        bool? enabled;
        try
        {
            enabled = await Task.Run(TouchscreenController.IsEnabled);
        }
        catch (Exception exception)
        {
            AppLog.Error("Background touchscreen query failed", exception);
            enabled = null;
        }

        if (IsDisposed || generation != _touchscreenGeneration || _touchscreen is null)
            return;
        if (_busy)
        {
            _refreshPending = true;
            return;
        }

        _updating = true;
        try
        {
            if (enabled is null)
            {
                _touchscreen.Checked = false;
                _touchscreen.Enabled = false;
                if (_touchscreenNote is not null)
                {
                    _touchscreenNote.Text = L.T("Состояние неизвестно.", "State is unknown.", "状态未知。");
                    _touchscreenNote.Visible = true;
                }
            }
            else
            {
                _touchscreen.Enabled = true;
                _touchscreen.Checked = enabled.Value;
                if (_touchscreenNote is not null)
                {
                    _touchscreenNote.Text = string.Empty;
                    _touchscreenNote.Visible = false;
                }
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private static bool SynchronizeGesture(TouchpadEdgeGesture gesture, CheckBox? checkBox)
    {
        if (checkBox is null)
            return false;

        var stored = HardwareSettings.GetTouchpadEdgeGesture(gesture);
        checkBox.Checked = stored ?? true;
        return stored is null;
    }

    private async Task ApplyPressureAsync(TouchpadPressureSensitivity level)
    {
        if (!_hasFeelSection || _feelStatus is null)
            return;
        if (_busy)
        {
            RestorePressureButtons(HardwareSettings.TouchpadPressure);
            return;
        }

        var previous = HardwareSettings.TouchpadPressure;
        _busy = true;
        SetBusy(_feelStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var applied = false;
        try
        {
            var (outcome, error) = await TouchpadApplyService.ApplyPressureAsync(level);
            if (IsDisposed)
                return;
            if (outcome == HardwareApplyOutcome.Applied)
            {
                applied = error is null;
                if (error is null)
                    SetApplied(_feelStatus);
                else
                    SetStatus(_feelStatus, error, AppTheme.Danger);
            }
            else if (outcome == HardwareApplyOutcome.Busy)
            {
                RestorePressureButtons(previous);
                SetStatus(_feelStatus, DescribeOutcome(HardwareApplyOutcome.Busy, error), null);
            }
            else
            {
                SetStatus(_feelStatus,
                    L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + error,
                    AppTheme.Danger);
                RestorePressureButtons(previous);
            }
        }
        finally
        {
            _busy = false;
            if (!IsDisposed && (applied || _refreshPending))
                RefreshState();
        }
    }

    private async Task ApplyHapticsAsync(TouchpadHapticsLevel level)
    {
        if (!_hasFeelSection || _feelStatus is null)
            return;
        if (_busy)
        {
            RestoreHapticsButtons(HardwareSettings.TouchpadHaptics);
            return;
        }

        var previous = HardwareSettings.TouchpadHaptics;
        _busy = true;
        SetBusy(_feelStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var applied = false;
        try
        {
            var (outcome, error) = await TouchpadApplyService.ApplyHapticsAsync(level);
            if (IsDisposed)
                return;
            if (outcome == HardwareApplyOutcome.Applied)
            {
                applied = error is null;
                if (error is null)
                    SetApplied(_feelStatus);
                else
                    SetStatus(_feelStatus, error, AppTheme.Danger);
            }
            else if (outcome == HardwareApplyOutcome.Busy)
            {
                RestoreHapticsButtons(previous);
                SetStatus(_feelStatus, DescribeOutcome(HardwareApplyOutcome.Busy, error), null);
            }
            else
            {
                SetStatus(_feelStatus,
                    L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + error,
                    AppTheme.Danger);
                RestoreHapticsButtons(previous);
            }
        }
        finally
        {
            _busy = false;
            if (!IsDisposed && (applied || _refreshPending))
                RefreshState();
        }
    }

    private void RestorePressureButtons(TouchpadPressureSensitivity? previous)
    {
        _updating = true;
        foreach (var (value, button) in _pressureButtons)
            button.Checked = previous == value;
        _updating = false;
    }

    private void RestoreHapticsButtons(TouchpadHapticsLevel? previous)
    {
        _updating = true;
        foreach (var (value, button) in _hapticsButtons)
            button.Checked = previous == value;
        _updating = false;
    }

    private async Task ApplyGestureAsync(TouchpadEdgeGesture gesture, bool enabled)
    {
        if (_busy)
        {
            RestoreGestureSwitch(gesture);
            return;
        }

        _busy = true;
        if (_gestureStatus is not null)
            SetBusy(_gestureStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var applied = false;
        try
        {
            var (outcome, error) = await TouchpadApplyService.ApplyGestureAsync(gesture, enabled);
            if (IsDisposed)
                return;
            if (outcome == HardwareApplyOutcome.Applied)
            {
                applied = error is null;
                if (_gestureStatus is not null)
                {
                    if (error is null)
                        SetApplied(_gestureStatus);
                    else
                        SetStatus(_gestureStatus, error, AppTheme.Danger);
                }
            }
            else if (outcome == HardwareApplyOutcome.Busy)
            {
                RestoreGestureSwitch(gesture);
                if (_gestureStatus is not null)
                    SetStatus(_gestureStatus, DescribeOutcome(HardwareApplyOutcome.Busy, error), null);
            }
            else
            {
                if (_gestureStatus is not null)
                    SetStatus(_gestureStatus,
                        L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + error,
                        AppTheme.Danger);
                // Return the switch to the saved value: the firmware did not accept it.
                RestoreGestureSwitch(gesture);
            }
        }
        finally
        {
            _busy = false;
            if (!IsDisposed && (applied || _refreshPending))
                RefreshState();
        }
    }

    private void RestoreGestureSwitch(TouchpadEdgeGesture gesture)
    {
        var checkBox = gesture switch
        {
            TouchpadEdgeGesture.Brightness => _brightnessGesture,
            TouchpadEdgeGesture.Volume => _volumeGesture,
            TouchpadEdgeGesture.ControlCenter => _controlCenterGesture,
            TouchpadEdgeGesture.WindowCorners => _windowCornerGesture,
            _ => null
        };
        if (checkBox is null)
            return;

        _updating = true;
        checkBox.Checked = HardwareSettings.GetTouchpadEdgeGesture(gesture) ?? true;
        _updating = false;
    }

    private async Task ApplyTouchscreenAsync(bool off)
    {
        if (_busy)
        {
            if (_touchscreen is not null)
            {
                _updating = true;
                // Checked means enabled, so off equals the state before this click toggled it.
                _touchscreen.Checked = off;
                _updating = false;
            }
            return;
        }

        _busy = true;
        _touchscreenGeneration++;
        if (_touchscreenStatus is not null)
            SetBusy(_touchscreenStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var (outcome, error) = await TouchpadApplyService.ApplyTouchscreenOffAsync(off);
        _busy = false;

        if (IsDisposed)
            return;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            if (_touchscreenStatus is not null)
                SetApplied(_touchscreenStatus);
            RefreshState();
            return;
        }

        if (_touchscreenStatus is not null)
        {
            if (outcome == HardwareApplyOutcome.Busy)
                SetStatus(_touchscreenStatus, DescribeOutcome(HardwareApplyOutcome.Busy, error), null);
            else
                SetStatus(_touchscreenStatus, DescribeOutcome(outcome, error),
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        }
        RefreshState();
    }
}
