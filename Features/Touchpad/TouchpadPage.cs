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
    private Label _feelDefault = null!;
    private Label _feelStatus = null!;
    private CheckBox? _brightnessGesture;
    private CheckBox? _volumeGesture;
    private CheckBox? _controlCenterGesture;
    private CheckBox? _windowCornerGesture;
    private Label _gestureDefault = null!;
    private Label? _gestureStatus;
    private CheckBox? _touchscreen;
    private Label? _touchscreenNote;
    private Label? _touchscreenStatus;
    private bool _updating;
    private bool _busy;
    private int _touchscreenGeneration;

    internal TouchpadPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Сенсорный ввод", "Touch", "触控"));

        var hasTouchpad = TouchpadHapticsController.IsSupported();
        var hasTouchscreen = TouchscreenController.IsSupported();

        if (hasTouchpad)
        {
            // One card, two groups: press feedback and the edge gestures belong to the
            // same device and to the same register block, so a rule separates them
            // instead of a second border.
            var card = CreateCard();
            BuildFeelSection(card);
            card.Controls.Add(CreateRule());
            BuildGestureSection(card);
        }

        // A different device with its own controller and its own on/off switch: it gets
        // its own card, not a third group under the touchpad's gestures.
        if (hasTouchscreen)
            BuildTouchscreenSection();

        if (!hasTouchpad && !hasTouchscreen)
        {
            AddToStack(new Label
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
        // The card holds both feel and gestures, so the section header names the device
        // symmetrically with the Touchscreen card below.
        AddSectionHeader(card,
            L.T("Тачпад", "Touchpad", "触控板"),
            null,
            out _, PanelIcon.Touchpad);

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

    private void BuildGestureSection(Card card)
    {
        card.Controls.Add(CreateGroupCaption(
            L.T("Жесты и углы", "Edge & corner gestures", "边缘与角落手势")));

        _brightnessGesture = AddGesture(
            card,
            L.T("Левый край меняет яркость", "Left edge adjusts brightness", "左侧边缘调亮度"),
            PanelIcon.Sun,
            TouchpadEdgeGesture.Brightness);
        card.Controls.Add(CreateSwitchRule());
        _volumeGesture = AddGesture(
            card,
            L.T("Правый край меняет громкость", "Right edge adjusts volume", "右侧边缘调音量"),
            PanelIcon.Speaker,
            TouchpadEdgeGesture.Volume);
        card.Controls.Add(CreateSwitchRule());
        _controlCenterGesture = AddGesture(
            card,
            L.T("Правый край открывает панель", "Right edge opens the panel", "右侧边缘打开面板"),
            PanelIcon.ControlCenter,
            TouchpadEdgeGesture.ControlCenter);
        card.Controls.Add(CreateSwitchRule());
        _windowCornerGesture = AddGesture(
            card,
            L.T("Углы закрывают или сворачивают", "Corners close or minimize", "角落关闭或最小化"),
            PanelIcon.WindowCorner,
            TouchpadEdgeGesture.WindowCorners);

        _gestureDefault = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, 0)
        };
        card.Controls.Add(_gestureDefault);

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
            L.T("При выключении действует так же, как отключение в диспетчере устройств.",
                "Turning it off is the same as disabling the touchscreen in Device Manager.",
                "关闭后相当于在设备管理器中禁用触摸屏。"),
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
        if (IsDisposed || _busy)
            return;

        _updating = true;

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
        var gestureDefault = false;
        gestureDefault |= SynchronizeGesture(TouchpadEdgeGesture.Brightness, _brightnessGesture);
        gestureDefault |= SynchronizeGesture(TouchpadEdgeGesture.Volume, _volumeGesture);
        gestureDefault |= SynchronizeGesture(TouchpadEdgeGesture.ControlCenter, _controlCenterGesture);
        gestureDefault |= SynchronizeGesture(TouchpadEdgeGesture.WindowCorners, _windowCornerGesture);
        if (_gestureDefault is not null)
        {
            _gestureDefault.Text = gestureDefault
                ? L.T("Жесты, которые вы не меняли, остаются включёнными.",
                    "Gestures you have not changed stay on.",
                    "未改动的手势保持开启。")
                : string.Empty;
            _gestureDefault.Visible = _gestureDefault.Text.Length > 0;
        }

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

        if (IsDisposed || generation != _touchscreenGeneration || _touchscreen is null || _busy)
            return;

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
            await Task.Run(() => TouchpadPressureController.SetLevel(level));
            HardwareSettings.TouchpadPressure = level;
            applied = true;
            if (IsDisposed)
                return;
            SetApplied(_feelStatus);
        }
        catch (Exception exception)
        {
            if (IsDisposed)
                return;
            SetStatus(_feelStatus,
                L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + exception.Message,
                AppTheme.Danger);
            RestorePressureButtons(previous);
        }
        finally
        {
            _busy = false;
            if (applied && !IsDisposed)
                RefreshState();
        }
    }

    private async Task ApplyHapticsAsync(TouchpadHapticsLevel level)
    {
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
            await Task.Run(() => TouchpadHapticsController.SetLevel(level));
            HardwareSettings.TouchpadHaptics = level;
            applied = true;
            if (IsDisposed)
                return;
            SetApplied(_feelStatus);
        }
        catch (Exception exception)
        {
            if (IsDisposed)
                return;
            SetStatus(_feelStatus,
                L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + exception.Message,
                AppTheme.Danger);
            RestoreHapticsButtons(previous);
        }
        finally
        {
            _busy = false;
            if (applied && !IsDisposed)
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
            await Task.Run(() => TouchpadGesturesController.Apply(gesture, enabled));
            applied = true;
            if (IsDisposed)
                return;
            if (_gestureStatus is not null)
                SetApplied(_gestureStatus);
        }
        catch (Exception exception)
        {
            if (IsDisposed)
                return;
            if (_gestureStatus is not null)
                SetStatus(_gestureStatus,
                    L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + exception.Message,
                    AppTheme.Danger);
            // Return the switch to the saved value: the firmware did not accept it.
            RestoreGestureSwitch(gesture);
        }
        finally
        {
            _busy = false;
            if (applied && !IsDisposed)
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
        var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunTouchscreenTaskAsync(off),
            "--set-touchscreen-off",
            off.ToString());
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
            SetStatus(_touchscreenStatus, DescribeOutcome(outcome, error),
                outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        RefreshState();
    }
}
