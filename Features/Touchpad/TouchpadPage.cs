namespace HonorMagicBookHelper;

/// <summary>
/// Touchpad and touchscreen. Haptics and gestures live in the touchpad firmware,
/// the touchscreen is a separate device in the tree, which is why the sections are shown
/// only on machines that actually have the corresponding hardware.
/// </summary>
internal sealed class TouchpadPage : ControlPanelPage
{
    private readonly List<(TouchpadHapticsLevel Level, RadioButton Button)> _hapticsButtons = [];
    // The sections are built by methods, so the fields are not readonly; each one is
    // assigned once, and only if the hardware is supported.
    private Label _hapticsDefault = null!;
    private Label _hapticsStatus = null!;
    private CheckBox? _brightnessGesture;
    private CheckBox? _volumeGesture;
    private Label? _brightnessGestureNote;
    private Label? _volumeGestureNote;
    private Label? _gestureStatus;
    private CheckBox? _touchscreen;
    private Label? _touchscreenNote;
    private Label? _touchscreenStatus;
    private bool _updating;
    private bool _busy;

    internal TouchpadPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Тачпад и сенсорный экран", "Touchpad & touchscreen", "触控板 / 触控屏"),
            L.T("Виброотклик, жесты на краях тачпада и выключатель сенсорного экрана.",
                "Haptic feedback, touchpad edge gestures and the touchscreen switch.",
                "调整振动强度、边缘手势，以及触摸屏开关。"));

        var hasTouchpad = TouchpadHapticsController.IsSupported();
        if (hasTouchpad)
        {
            BuildHapticsSection();
            BuildGestureSection();
        }

        if (TouchscreenController.IsSupported())
            BuildTouchscreenSection();

        if (!hasTouchpad && _touchscreen is null)
        {
            AddToStack(new Label
            {
                Text = L.T(
                    "Этот компьютер не предоставляет настроек тачпада или сенсорного экрана.",
                    "This computer exposes no touchpad or touchscreen settings.",
                    "本机不提供触控板或触控屏设置。"),
                Font = AppTheme.BaseFont,
                ForeColor = AppTheme.Muted,
                AutoSize = true
            });
        }

        RefreshState();
    }

    /// <summary>Border colour of the selected strength: warmer the stronger it is.</summary>
    private static Color? TintFor(TouchpadHapticsLevel level) => level switch
    {
        TouchpadHapticsLevel.Low => AppTheme.Info,
        TouchpadHapticsLevel.Medium => AppTheme.Accent,
        _ => AppTheme.Caution
    };

    private void BuildHapticsSection()
    {
        var section = CreateSection(
            L.T("Сила виброотклика", "Haptic strength", "振动强度"),
            L.T("Насколько сильно тачпад отвечает на нажатие.",
                "How strongly the touchpad responds to a press.",
                "压感触控板的振动反馈强度。"),
            Glyphs.Sliders);

        var choices = new List<RadioButton>();
        foreach (var (level, ru, en, zh) in new[]
                 {
                     (TouchpadHapticsLevel.Low, "Низкая", "Low", "低"),
                     (TouchpadHapticsLevel.Medium, "Средняя", "Medium", "中"),
                     (TouchpadHapticsLevel.High, "Высокая", "High", "高")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), TintFor(level));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyHapticsAsync(level);
            };
            _hapticsButtons.Add((level, button));
            choices.Add(button);
        }
        section.Controls.Add(CreateChoiceGroup(choices));

        _hapticsDefault = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, 0)
        };
        section.Controls.Add(_hapticsDefault);

        _hapticsStatus = CreateStatusLabel();
        section.Controls.Add(_hapticsStatus);
    }

    private void BuildGestureSection()
    {
        var section = CreateSection(
            L.T("Жесты на краях", "Edge gestures", "边缘手势"),
            L.T("Вертикальное движение одним пальцем вдоль края тачпада.",
                "A one-finger vertical swipe along the touchpad edge.",
                "单指沿触控板边缘垂直滑动。"));

        (_brightnessGesture, _brightnessGestureNote) = AddGesture(
            section,
            L.T("Левый край: яркость", "Left edge: brightness", "左侧边缘：亮度"),
            TouchpadEdgeGesture.Brightness);
        (_volumeGesture, _volumeGestureNote) = AddGesture(
            section,
            L.T("Правый край: громкость", "Right edge: volume", "右侧边缘：音量"),
            TouchpadEdgeGesture.Volume);

        _gestureStatus = CreateStatusLabel();
        section.Controls.Add(_gestureStatus);
    }

    private (CheckBox CheckBox, Label Note) AddGesture(
        FlowLayoutPanel section, string text, TouchpadEdgeGesture gesture)
    {
        var check = CreateSwitch(text);
        check.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyGestureAsync(gesture, check.Checked);
        };
        section.Controls.Add(check);

        var note = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(4))
        };
        section.Controls.Add(note);
        return (check, note);
    }

    private void BuildTouchscreenSection()
    {
        var section = CreateSection(
            L.T("Сенсорный экран", "Touchscreen", "触摸屏"),
            L.T("Отключает контроллер сенсорного экрана - так же, как это делает диспетчер устройств.",
                "Turns the touchscreen controller off the way Device Manager does.",
                "关闭触摸屏控制器，与设备管理器中的禁用操作相同。"),
            Glyphs.Laptop);

        _touchscreen = CreateSwitch(L.T("Сенсорный экран включён", "Touchscreen is on", "触摸屏开启"));
        _touchscreen.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyTouchscreenAsync(!_touchscreen.Checked);
        };
        section.Controls.Add(_touchscreen);

        _touchscreenNote = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, 0)
        };
        section.Controls.Add(_touchscreenNote);

        _touchscreenStatus = CreateStatusLabel();
        section.Controls.Add(_touchscreenStatus);
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        _updating = true;

        var haptics = HardwareSettings.TouchpadHaptics;
        foreach (var (level, button) in _hapticsButtons)
            button.Checked = haptics == level;
        _hapticsDefault.Text = haptics is null
            ? L.T("Значение прошивки по умолчанию.", "Firmware default.", "固件默认。")
            : string.Empty;

        SynchronizeGesture(TouchpadEdgeGesture.Brightness, _brightnessGesture, _brightnessGestureNote);
        SynchronizeGesture(TouchpadEdgeGesture.Volume, _volumeGesture, _volumeGestureNote);

        if (_touchscreen is not null)
        {
            var enabled = TouchscreenController.IsEnabled();
            if (enabled is null)
            {
                _touchscreen.Checked = false;
                _touchscreen.Enabled = false;
                if (_touchscreenNote is not null)
                    _touchscreenNote.Text = L.T("Состояние неизвестно.", "State is unknown.", "状态未知。");
            }
            else
            {
                _touchscreen.Enabled = true;
                _touchscreen.Checked = enabled.Value;
                if (_touchscreenNote is not null)
                    _touchscreenNote.Text = string.Empty;
            }
        }

        _updating = false;
    }

    private static void SynchronizeGesture(
        TouchpadEdgeGesture gesture, CheckBox? checkBox, Label? note)
    {
        if (checkBox is null)
            return;

        var stored = HardwareSettings.GetTouchpadEdgeGesture(gesture);
        checkBox.Checked = stored ?? true;
        if (note is not null)
            note.Text = stored is null
                ? L.T("Включено прошивкой по умолчанию.", "On by firmware default.", "固件默认开启。")
                : string.Empty;
    }

    private async Task ApplyHapticsAsync(TouchpadHapticsLevel level)
    {
        if (_busy)
            return;

        var previous = HardwareSettings.TouchpadHaptics;
        _busy = true;
        SetBusy(_hapticsStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        try
        {
            await Task.Run(() => TouchpadHapticsController.SetLevel(level));
            if (IsDisposed)
                return;
            HardwareSettings.TouchpadHaptics = level;
            SetApplied(_hapticsStatus);
            RefreshState();
        }
        catch (Exception exception)
        {
            if (IsDisposed)
                return;
            SetStatus(_hapticsStatus,
                L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + exception.Message,
                AppTheme.Warning);
            _updating = true;
            foreach (var (value, button) in _hapticsButtons)
                button.Checked = previous == value;
            _updating = false;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ApplyGestureAsync(TouchpadEdgeGesture gesture, bool enabled)
    {
        if (_busy)
            return;

        _busy = true;
        if (_gestureStatus is not null)
            SetBusy(_gestureStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        try
        {
            await Task.Run(() => TouchpadGesturesController.Apply(gesture, enabled));
            if (IsDisposed)
                return;
            if (_gestureStatus is not null)
                SetApplied(_gestureStatus);
            RefreshState();
        }
        catch (Exception exception)
        {
            if (IsDisposed)
                return;
            if (_gestureStatus is not null)
                SetStatus(_gestureStatus,
                    L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + exception.Message,
                    AppTheme.Warning);
            // Return the switch to the saved value: the firmware did not accept it.
            _updating = true;
            if (gesture == TouchpadEdgeGesture.Brightness && _brightnessGesture is not null)
                _brightnessGesture.Checked = HardwareSettings.GetTouchpadEdgeGesture(gesture) ?? true;
            if (gesture == TouchpadEdgeGesture.Volume && _volumeGesture is not null)
                _volumeGesture.Checked = HardwareSettings.GetTouchpadEdgeGesture(gesture) ?? true;
            _updating = false;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ApplyTouchscreenAsync(bool off)
    {
        if (_busy)
            return;

        _busy = true;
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
                outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);
        RefreshState();
    }
}
