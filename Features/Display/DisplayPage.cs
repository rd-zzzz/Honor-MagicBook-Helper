namespace HonorMagicBookHelper;

/// <summary>
/// Display: switching the refresh rate to follow the power source, and the colour mode
/// written to the panel's lookup table.
///
/// The two were separate pages, and the colour page was a second rail entry that could
/// disappear: both describe what the panel outputs, so they share one page now and the
/// colour card is simply not built when the panel measurement or the 3D LUT is missing.
///
/// If the internal display is not identified (several monitors connected or projection is
/// active), the refresh section stays in place but is unavailable, and the reason is written
/// permanently. In the tray menu the same phrase lives in a tooltip, and it can only be seen
/// by hovering the pointer; here it does not have to be looked for.
/// </summary>
internal sealed class DisplayPage : ControlPanelPage
{
    /// <summary>
    /// The colour modes in the order the page lists them, grouped by what they are for.
    /// The enum order mixes gamuts (sRGB, P3) with use cases (cinema, design, games), which
    /// read as a wall of fourteen equally important buttons.
    /// </summary>
    private static readonly (string Ru, string En, string Zh, EyeCareColorSpace[] Spaces)[] ColorGroups =
    [
        ("Родной охват", "Native gamut", "原生色域",
            [EyeCareColorSpace.Native]),
        ("Стандартные пространства", "Standard spaces", "标准色域",
            [EyeCareColorSpace.Srgb, EyeCareColorSpace.P3]),
        ("Кино и видео", "Cinema and video", "影视",
            [EyeCareColorSpace.CinemaD65, EyeCareColorSpace.CinemaDci,
             EyeCareColorSpace.Hdtv, EyeCareColorSpace.Sdtv,
             EyeCareColorSpace.Sdtv9300, EyeCareColorSpace.SdtvPal]),
        ("Дизайн и печать", "Design and print", "设计与印刷",
            [EyeCareColorSpace.GraphicDesign, EyeCareColorSpace.PhotographyPrinting]),
        ("Игры и насыщенность", "Games and vivid", "游戏与鲜艳",
            [EyeCareColorSpace.GamePro, EyeCareColorSpace.MagicP3, EyeCareColorSpace.MagicVivid])
    ];

    private readonly EyeCareService _eyeCare;
    private readonly ExternalBrightnessService _externalBrightness;
    private CheckBox _switch = null!;
    private CheckBox _skipFullScreen = null!;
    private Label _skipFullScreenDesc = null!;
    private Label _titleStatus = null!;
    private Label _modeLabel = null!;
    private Label _notice = null!;
    // Created at the end of building the section, while the handlers above already reference it.
    private Label _status = null!;
    private readonly List<(uint Rate, RadioButton Button)> _batteryRates = [];
    private readonly List<(uint Rate, RadioButton Button)> _acRates = [];
    private Label _savedUnavailable = null!;

    private readonly List<(KeepAwakeDuration Duration, RadioButton Button)> _keepAwakeDurations = [];
    private Label _keepAwakeTitleStatus = null!;
    private CheckBox _keepAwakeSwitch = null!;
    private CheckBox _keepAwakeStopOnUnplug = null!;
    private Label _keepAwakeStatus = null!;

    private Card? _externalSection;
    private string _externalSignature = string.Empty;
    private readonly Dictionary<string, (FlatSlider Slider, Label ValueLabel)> _externalControls = [];
    private CheckBox? _externalSync;
    private Label? _externalStatus;

    private Card? _colorSection;
    private readonly List<(EyeCareColorSpace Space, RadioButton Button)> _colorButtons = [];
    private Label? _colorHdrNotice;
    private Label? _colorStatus;
    private Label? _colorTitleStatus;
    private bool _colorBuiltWithProfile;
    private bool _updating;
    private bool _rateBusy;
    private int _rateGeneration;
    private int _colorGeneration;
    private (RefreshRateController.DisplayMode? Mode, IReadOnlyList<uint> Rates)? _initialDisplayQuery;

    internal DisplayPage(ControlPanelForm owner) : base(owner)
    {
        _eyeCare = owner.EyeCare;
        _externalBrightness = owner.ExternalBrightness;

        BuildHeader(
            L.T("Дисплей и цвет", "Display & colour", "显示与色彩"));

        BuildRefreshRateSection();
        BuildKeepAwakeCard();
        BuildColorSection();
        _externalBrightness.Changed += OnExternalBrightnessChanged;
        Owner.KeepAwake.Changed += OnKeepAwakeChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _externalBrightness.Changed -= OnExternalBrightnessChanged;
            Owner.KeepAwake.Changed -= OnKeepAwakeChanged;
        }
        base.Dispose(disposing);
    }

    private void OnKeepAwakeChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    RefreshKeepAwake();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void BuildKeepAwakeCard()
    {
        var section = CreateSection(
            L.T("Не усыплять", "Keep awake", "保持亮屏"),
            L.T("Не даёт экрану погаснуть и компьютеру уснуть без изменения настроек Windows.",
                "Keeps the screen on and prevents sleep without changing Windows settings.",
                "阻止屏幕熄灭和系统休眠，不改动 Windows 电源设置。"),
            out _keepAwakeTitleStatus,
            PanelIcon.Awake);

        _keepAwakeSwitch = CreateSwitch(
            L.T("Не давать компьютеру уснуть", "Keep display on and prevent sleep", "开启保持亮屏"),
            PanelIcon.Power);
        _keepAwakeSwitch.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            var desired = _keepAwakeSwitch.Checked;
            if (desired)
                Owner.KeepAwake.Start(HardwareSettings.KeepAwakeDuration);
            else
                Owner.KeepAwake.Stop("panel");
            if (Owner.KeepAwake.IsActive == desired)
            {
                SetApplied(_keepAwakeStatus);
            }
            else
            {
                _updating = true;
                try { _keepAwakeSwitch.Checked = Owner.KeepAwake.IsActive; }
                finally { _updating = false; }
                SetStatus(_keepAwakeStatus, L.T(
                    "Не удалось изменить режим «Не усыплять».",
                    "Could not change keep awake state.",
                    "无法切换保持亮屏状态。"), AppTheme.Danger);
            }
        };
        section.Controls.Add(_keepAwakeSwitch);

        section.Controls.Add(CreateRule());

        var durationChoices = new List<RadioButton>();
        foreach (var (duration, ru, en, zh) in new[]
                 {
                     (KeepAwakeDuration.Indefinite, "Без ограничения", "Indefinitely", "不限时"),
                     (KeepAwakeDuration.Minutes30, "30 мин", "30 min", "30 分钟"),
                     (KeepAwakeDuration.Minutes60, "1 час", "1 hour", "1 小时"),
                     (KeepAwakeDuration.Minutes120, "2 часа", "2 hours", "2 小时")
                 })
        {
            var value = duration;
            var button = CreateChoice(L.T(ru, en, zh));
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;

                HardwareSettings.KeepAwakeDuration = value;
                if (Owner.KeepAwake.IsActive)
                    Owner.KeepAwake.Start(value);
                SetApplied(_keepAwakeStatus);
            };
            _keepAwakeDurations.Add((value, button));
            durationChoices.Add(button);
        }
        section.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Длительность", "Duration", "持续时间"), durationChoices));

        section.Controls.Add(CreateRule());

        _keepAwakeStopOnUnplug = CreateSwitch(
            L.T("Выключать при отключении питания", "Stop when unplugged", "拔掉电源时自动关闭"),
            PanelIcon.Plug);
        _keepAwakeStopOnUnplug.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.KeepAwakeStopOnUnplug = _keepAwakeStopOnUnplug.Checked;
            SetApplied(_keepAwakeStatus);
        };
        section.Controls.Add(_keepAwakeStopOnUnplug);

        _keepAwakeStatus = CreateStatusLabel();
        section.Controls.Add(_keepAwakeStatus);
    }

    private void RefreshKeepAwake()
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            _keepAwakeSwitch.Checked = Owner.KeepAwake.IsActive;
            _keepAwakeTitleStatus.Text = Owner.KeepAwake.FormatStatus();
            var selectedDuration = Owner.KeepAwake.IsActive
                ? Owner.KeepAwake.ActiveDuration
                : HardwareSettings.KeepAwakeDuration;
            foreach (var (duration, button) in _keepAwakeDurations)
                button.Checked = duration == selectedDuration;
            _keepAwakeStopOnUnplug.Checked = HardwareSettings.KeepAwakeStopOnUnplug;
        }
        finally
        {
            _updating = wasUpdating;
        }
    }

    private void BuildRefreshRateSection()
    {
        var mode = RefreshRateController.Query();
        var rates = mode is { } current
            ? RefreshRateController.AvailableRates(current)
            : [];
        _initialDisplayQuery = (mode, rates);

        var section = CreateSection(
            L.T("Автоматическое переключение", "Automatic switching", "自动切换刷新率"),
            null,
            out _titleStatus,
            PanelIcon.RefreshRate);

        _notice = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Danger,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
        };
        section.Controls.Add(_notice);

        _switch = CreateSwitch(L.T("Следовать за питанием", "Follow the power source", "随电源自动切换"),
            PanelIcon.Plug);
        _switch.CheckedChanged += async (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.RefreshRateSwitch = _switch.Checked;
            UpdateAutoSwitchOptionsVisibility(_switch.Checked);
            await ApplyRefreshRateAsync(allowMultiDisplay: false);
        };
        section.Controls.Add(_switch);
        section.Controls.Add(CreateSwitchRule());

        _modeLabel = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, Owner.Scale(Metrics.Space6))
        };
        section.Controls.Add(_modeLabel);

        // With no rates there is nothing to put into a row, and an empty group would
        // still occupy its height: the page would show two captions with a blank strip
        // beside them. The notice above already says why the section is unavailable.
        if (rates.Count > 0)
        {
            section.Controls.Add(CreateRateRow(
                L.T("От батареи", "On battery", "使用电池"), PanelIcon.Battery, rates, _batteryRates,
                () => HardwareSettings.ResolveBatteryRefreshRate(rates),
                rate => HardwareSettings.BatteryRefreshRate = rate,
                PowerLineStatus.Offline));

            section.Controls.Add(CreateRateRow(
                L.T("От сети", "On AC power", "接通电源"), PanelIcon.Plug, rates, _acRates,
                () => HardwareSettings.ResolveAcRefreshRate(rates),
                rate => HardwareSettings.AcRefreshRate = rate,
                PowerLineStatus.Online));
        }

        _savedUnavailable = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, Owner.Scale(Metrics.Space2))
        };
        section.Controls.Add(_savedUnavailable);

        // Every boolean on this panel is a switch: the full-screen exception used to be the
        // only check box in the application, and it sat one row below a switch.
        _skipFullScreen = CreateSwitch(
            L.T("Не менять в полноэкранном режиме", "Skip in full screen", "全屏时跳过"),
            PanelIcon.Fullscreen);
        _skipFullScreen.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                HardwareSettings.SkipRefreshRateInFullScreen = _skipFullScreen.Checked;
        };
        section.Controls.Add(_skipFullScreen);
        _skipFullScreenDesc = CreateDescription(L.T(
            "Игры и видео на весь экран сохраняют свою частоту.",
            "Full-screen games and video keep their refresh rate.",
            "全屏游戏或播放视频时保持当前刷新率。"));
        section.Controls.Add(_skipFullScreenDesc);

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        ApplyAvailability(mode, rates);
    }

    private void BuildColorSection()
    {
        _colorBuiltWithProfile = DisplayColorProfile.IsAvailable();
        // Both halves, as the tray menu asks: the tables only reach the screen through the
        // Intel 3D LUT, so on another GPU every button would answer with an error.
        if (!ColorModeController.IsSupported() || !ColorModeController.IsColorSpaceAvailable())
            return;

        var description = ColorModeController.AnyModeUsingEdidFallback()
            ? L.T("Оценка по хроматичности EDID экрана. Результат приблизительный.",
                "Estimated from panel EDID chromaticity. Results are approximate.",
                "基于屏幕 EDID 色度估算，色彩结果仅为近似值。")
            : L.T("Переключает калибровку цвета экрана.",
                "Switches the screen's colour calibration.",
                "切换屏幕的色彩校准。");
        var card = CreateSection(
            L.T("Цветовой режим", "Colour mode", "色彩模式"),
            description,
            out _colorTitleStatus,
            PanelIcon.Palette);
        _colorSection = card;

        // HDR and Windows automatic colour management hand colour conversion to DWM, which
        // can override or double-map the 3D LUT and ICC association. Show only while active.
        _colorHdrNotice = new Label
        {
            Text = L.T(
                "Включены HDR или автоматическое управление цветом. Цветовой режим может работать неточно.",
                "HDR or automatic colour management is on. Colour modes may not display accurately.",
                "HDR 或自动色彩管理已开启，色彩模式可能显示不准确。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Danger,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4)),
            Visible = false
        };
        card.Controls.Add(_colorHdrNotice);

        card.Controls.Add(CreateColorGrid());

        _colorStatus = CreateStatusLabel();
        card.Controls.Add(_colorStatus);
    }

    private void OnExternalBrightnessChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    SyncExternalBrightnessSection();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void SyncExternalBrightnessSection()
    {
        var monitors = _externalBrightness.Monitors;
        if (monitors.Count == 0)
        {
            if (_externalSection is not null)
            {
                RemoveFromStack(_externalSection);
                _externalSection = null;
                _externalControls.Clear();
                _externalSync = null;
                _externalStatus = null;
                _externalSignature = string.Empty;
            }
            return;
        }

        var signature = string.Join("|", monitors.Select(monitor => $"{monitor.Key}:{monitor.SupportsBrightness}"));
        if (_externalSection is null || !string.Equals(signature, _externalSignature, StringComparison.Ordinal))
            RebuildExternalBrightnessSection(monitors, signature);

        UpdateExternalBrightnessValues(monitors);
    }

    private void RebuildExternalBrightnessSection(
        IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> monitors, string signature)
    {
        if (_externalSection is not null)
        {
            RemoveFromStack(_externalSection);
            _externalSection = null;
        }

        _externalControls.Clear();
        _externalSignature = signature;

        var section = CreateSection(
            L.T("Яркость внешних мониторов", "External display brightness", "外接显示器亮度"),
            L.T("Напрямую регулирует яркость внешних мониторов.",
                "Adjusts external monitor brightness directly.",
                "直接调节外接显示器亮度。"),
            PanelIcon.Display);
        _externalSection = section;
        if (_colorSection is not null)
            PlaceBefore(section, _colorSection);

        for (var index = 0; index < monitors.Count; index++)
        {
            if (index > 0)
                section.Controls.Add(CreateSwitchRule());

            var monitor = monitors[index];
            var header = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = false,
                Height = LineHeight(AppTheme.BaseFont),
                BackColor = AppTheme.Card,
                Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, Owner.Scale(Metrics.Space2)),
                Padding = Padding.Empty
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Owner.Scale(Metrics.SliderValueWidth * 2)));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var nameLabel = new FlatLabel
            {
                Text = monitor.DisplayName,
                Font = AppTheme.BaseFont,
                ForeColor = AppTheme.Foreground,
                BackColor = AppTheme.Card,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = Padding.Empty
            };
            var valueLabel = new Label
            {
                Font = AppTheme.LegendFont,
                ForeColor = AppTheme.Muted,
                BackColor = AppTheme.Card,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Margin = Padding.Empty
            };
            header.Controls.Add(nameLabel, 0, 0);
            header.Controls.Add(valueLabel, 1, 0);
            section.Controls.Add(header);

            var slider = new FlatSlider
            {
                Enabled = monitor.SupportsBrightness,
                AccessibleName = monitor.DisplayName,
                Height = Owner.Scale(Metrics.SliderHeight),
                Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
            };
            var key = monitor.Key;
            slider.ValueChanged += (_, _) =>
            {
                if (_updating)
                    return;

                valueLabel.Text = $"{slider.Value} %";
                _externalBrightness.SetMonitorPercent(key, slider.Value);
                if (_externalStatus is not null)
                    SetBusy(_externalStatus, L.T("Применяю…", "Applying…", "正在应用…"));
            };
            section.Controls.Add(slider);
            _externalControls[key] = (slider, valueLabel);
        }

        section.Controls.Add(CreateRule());

        _externalSync = CreateSwitch(
            L.T("Синхронизировать с яркостью экрана", "Sync with display brightness", "随亮度调节联动"),
            PanelIcon.Sun);
        _externalSync.Enabled = monitors.Any(monitor => monitor.SupportsBrightness);
        _externalSync.CheckedChanged += (_, _) =>
        {
            if (_updating || _externalSync is null)
                return;

            _externalBrightness.UpdateSyncSetting(_externalSync.Checked);
            if (_externalStatus is not null)
                SetApplied(_externalStatus);
        };
        section.Controls.Add(_externalSync);
        section.Controls.Add(CreateDescription(L.T(
            "Изменение яркости встроенного экрана меняет внешние мониторы.",
            "Internal panel brightness changes follow onto external displays.",
            "内置屏亮度变化时同步调节外接屏。")));

        _externalStatus = CreateStatusLabel();
        section.Controls.Add(_externalStatus);
    }

    private void UpdateExternalBrightnessValues(IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> monitors)
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            foreach (var monitor in monitors)
            {
                if (!_externalControls.TryGetValue(monitor.Key, out var controls))
                    continue;

                controls.Slider.Enabled = monitor.SupportsBrightness;
                if (monitor.SupportsBrightness)
                {
                    controls.Slider.Value = monitor.Percent;
                    controls.ValueLabel.Text = $"{monitor.Percent} %";
                    controls.ValueLabel.ForeColor = AppTheme.Muted;
                }
                else
                {
                    controls.Slider.Value = 0;
                    controls.ValueLabel.Text = L.T("нет DDC/CI", "no DDC/CI", "不支持 DDC/CI");
                    controls.ValueLabel.ForeColor = AppTheme.Muted;
                }
            }

            if (_externalSync is not null)
            {
                _externalSync.Checked = HardwareSettings.ExternalBrightnessSync;
                _externalSync.Enabled = monitors.Any(monitor => monitor.SupportsBrightness);
            }
        }
        finally
        {
            _updating = wasUpdating;
        }

        if (_externalStatus is not null)
        {
            if (_externalBrightness.LastWriteSucceeded == false)
            {
                SetStatus(_externalStatus, L.T(
                    "Монитор отклонил DDC/CI. Проверьте меню монитора или кабель.",
                    "Monitor rejected DDC/CI. Check the monitor OSD settings or cable.",
                    "显示器未响应 DDC/CI，请检查显示器菜单设置或连接线。"), AppTheme.Danger);
            }
            else if (_externalBrightness.LastWriteSucceeded == true)
            {
                SetApplied(_externalStatus);
            }
        }
    }

    /// <summary>
    /// All colour modes live in one grid, not one table per group: a RadioButton is
    /// unchecked by the group of its own container, so a separate TableLayoutPanel per
    /// caption let one button stay lit in every group at the same time. The captions are
    /// rows of the same table, spanning both columns, so the visible grouping is unchanged
    /// while the whole page holds one radio group.
    /// </summary>
    private TableLayoutPanel CreateColorGrid()
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 0,
            AutoSize = false,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space2)),
            Padding = Padding.Empty
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

        var gap = Owner.Scale(Metrics.ChoiceGap);
        var rowHeight = Owner.Scale(Metrics.RowHeight);
        var captionHeight = LineHeight(AppTheme.LegendBoldFont);
        var groupGap = Owner.Scale(Metrics.Space8);
        var height = 0;
        var rowIndex = 0;
        var firstGroup = true;

        foreach (var (russian, english, chinese, all) in ColorGroups)
        {
            // A mode with neither a factory table nor the panel measurement would write the
            // identity table, so it gets no button; a group left empty gets no caption.
            var spaces = all.Where(ColorModeController.IsModeAvailable).ToArray();
            if (spaces.Length == 0)
                continue;

            var captionRow = captionHeight + (firstGroup ? 0 : Owner.Scale(Metrics.Space6));
            grid.RowCount = rowIndex + 1;
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, captionRow));
            var caption = CreateGroupCaption(L.T(russian, english, chinese));
            caption.Dock = DockStyle.Fill;
            caption.Margin = new Padding(0, firstGroup ? 0 : Owner.Scale(Metrics.Space6), 0, 0);
            grid.Controls.Add(caption, 0, rowIndex);
            grid.SetColumnSpan(caption, 2);
            height += captionRow;
            rowIndex++;
            firstGroup = false;

            var rows = (spaces.Length + 1) / 2;
            for (var row = 0; row < rows; row++)
            {
                var rowGap = row == rows - 1 ? groupGap : gap;
                grid.RowCount = rowIndex + 1;
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight + rowGap));
                height += rowHeight + rowGap;

                for (var column = 0; column < 2; column++)
                {
                    var index = row * 2 + column;
                    if (index >= spaces.Length)
                        break;

                    var space = spaces[index];
                    // No icon: the mode is a name and a measured colour space, and the
                    // palette icons this page used to borrow said nothing about it.
                    var button = CreateChoice(ColorModeController.ModeName(space));
                    button.Dock = DockStyle.Fill;
                    // An odd count leaves one mode alone in the last row. Half an empty
                    // row reads as a missing mode, so it spans both columns instead.
                    var alone = row == rows - 1 && spaces.Length % 2 == 1;
                    button.Margin = new Padding(0, 0, column == 0 && !alone ? gap : 0, rowGap);

                    var value = space;
                    button.CheckedChanged += async (_, _) =>
                    {
                        if (_updating || !button.Checked)
                            return;

                        var generation = ++_colorGeneration;
                        if (_colorStatus is not null)
                            SetBusy(_colorStatus, L.T("Применяется…", "Applying…", "正在应用…"));

                        var outcome = await _eyeCare.SetColorSpaceAsync(value);
                        if (IsDisposed || generation != _colorGeneration)
                            return;

                        if (outcome is not { } appliedOutcome)
                        {
                            // Superseded by another LUT action (e.g. tray menu): sync selection and clear Busy text.
                            var current = HardwareSettings.EyeCareColorSpace;
                            _updating = true;
                            foreach (var (optionSpace, optionButton) in _colorButtons)
                                optionButton.Checked = optionSpace == current;
                            _updating = false;
                            if (_colorTitleStatus is not null)
                                _colorTitleStatus.Text = ColorModeController.ModeName(current);
                            if (_colorStatus is not null)
                                SetStatus(_colorStatus, string.Empty);
                            return;
                        }

                        if (_colorTitleStatus is not null)
                            _colorTitleStatus.Text = ColorModeController.ModeName(HardwareSettings.EyeCareColorSpace);
                        ShowColorOutcome(appliedOutcome);
                    };

                    _colorButtons.Add((space, button));
                    grid.Controls.Add(button, column, rowIndex);
                    if (alone)
                        grid.SetColumnSpan(button, 2);
                }

                rowIndex++;
            }
        }

        grid.Height = height;
        return grid;
    }

    private void ShowColorOutcome(EyeCareOutcome outcome)
    {
        if (_colorStatus is null)
            return;

        if (outcome.Error is { } error)
        {
            SetStatus(_colorStatus, error, AppTheme.Danger);
            return;
        }

        if (outcome.Applied)
            SetApplied(_colorStatus);
        else
            SetStatus(_colorStatus, L.T(
                "Родной режим восстановлен.",
                "Native mode restored.",
                "已恢复原生模式。"));
    }

    /// <summary>
    /// Applies the saved choice and reports what actually happened. The service skips
    /// the switch when the feature is off, a full-screen application is in the way or
    /// the display is not the single internal one - claiming "applied" in those cases
    /// would leave a button that says one thing and a screen that does another.
    /// </summary>
    private async Task ApplyRefreshRateAsync(bool allowMultiDisplay = false)
    {
        var generation = ++_rateGeneration;
        _rateBusy = true;
        SetBusy(_status, L.T("Применяется…", "Applying…", "正在应用…"));
        RefreshRateApplyOutcome outcome;
        try
        {
            outcome = await Owner.ApplyRefreshRateSetting(allowMultiDisplay);
        }
        finally
        {
            if (generation == _rateGeneration)
                _rateBusy = false;
        }
        if (IsDisposed || generation != _rateGeneration)
            return;

        switch (outcome)
        {
            case RefreshRateApplyOutcome.Applied:
            case RefreshRateApplyOutcome.NoChange:
                SetApplied(_status);
                RefreshState();
                break;
            case RefreshRateApplyOutcome.SkippedMultiDisplay:
                SetStatus(_status, L.T(
                    "Сохранено. Автопереключение сработает при работе только со встроенным экраном.",
                    "Saved. Automatic switching will resume when using the built-in screen alone.",
                    "已保存。将在仅使用内置屏幕时自动切换。"));
                break;
            case RefreshRateApplyOutcome.Busy:
                // Keep the user's saved preference instead of reverting it if an earlier
                // switch was still busy; the next power event or retry will pick it up.
                SetStatus(_status, L.T(
                    "Переключение уже выполняется…",
                    "A switch is already in progress…",
                    "正在切换刷新率…"));
                break;
            case RefreshRateApplyOutcome.Failed:
                SetStatus(_status, L.T(
                    "Не удалось переключить частоту, подробности в журнале.",
                    "Could not switch the refresh rate. See the log for details.",
                    "无法切换刷新率，详情见日志。"), AppTheme.Danger);
                break;
            default:
                // DI-D3: never promise "switches on next power event" while auto-switch is off.
                if (!HardwareSettings.RefreshRateSwitch)
                {
                    SetStatus(_status, L.T(
                        "Сохранено. Автопереключение выключено.",
                        "Saved. Automatic switching is off.",
                        "已保存，自动切换已关闭。"));
                }
                else
                {
                    SetStatus(_status, L.T(
                        "Сохранено. Частота изменится при следующем событии питания.",
                        "Saved. The rate will follow on the next power event.",
                        "已保存。将在下次电源变化时切换刷新率。"));
                }
                break;
        }
    }

    private TableLayoutPanel CreateRateRow(
        string caption, PanelIcon icon, IReadOnlyList<uint> rates,
        List<(uint Rate, RadioButton Button)> target, Func<uint> read, Action<uint> save,
        PowerLineStatus rowPowerLine)
    {
        var choices = new List<RadioButton>();
        var compact = rates.Count > 3;
        foreach (var rate in rates)
        {
            var value = rate;
            var button = CreateChoice($"{value} Hz");
            button.CheckedChanged += async (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;
                save(value);
                // CS-12: editing the inactive power source's row only saves the preference.
                if (SystemInformation.PowerStatus.PowerLineStatus != rowPowerLine)
                {
                    SetStatus(_status, L.T(
                        "Сохранено.",
                        "Saved.",
                        "已保存。"));
                    RefreshState();
                    return;
                }
                await ApplyRefreshRateAsync(allowMultiDisplay: true);
            };
            target.Add((value, button));
            choices.Add(button);
        }

        return compact
            ? CreateLabeledChoiceGrid(caption, choices, columns: 3, icon: icon)
            : CreateLabeledChoiceGroup(caption, choices, icon: icon);
    }

    private void UpdateAutoSwitchOptionsVisibility(bool autoSwitchEnabled)
    {
        // Keep the battery/AC rate rows visible because they also apply manual switches
        // immediately; only the auto-switch-only full-screen rule collapses when off.
        _skipFullScreen.Visible = autoSwitchEnabled;
        _skipFullScreenDesc.Visible = autoSwitchEnabled;
        (_skipFullScreen.Parent as Card)?.Arrange();
    }

    private void ApplyAvailability(RefreshRateController.DisplayMode? mode, IReadOnlyList<uint> rates)
    {
        var available = mode is not null && rates.Count > 0;
        _switch.Enabled = available;
        _skipFullScreen.Enabled = available;
        foreach (var (_, button) in _batteryRates)
            button.Enabled = available;
        foreach (var (_, button) in _acRates)
            button.Enabled = available;

        var danger = false;
        if (mode is null)
        {
            danger = true;
            _notice.Text = L.T(
                "Встроенный экран не найден, частота не переключается.",
                "Internal display not found, so the refresh rate is left alone.",
                "未找到内置屏幕，无法切换刷新率。");
        }
        else if (rates.Count == 0)
        {
            danger = true;
            _notice.Text = L.T(
                "Экран не сообщил доступных частот в текущем разрешении.",
                "The display reported no available rates at the current resolution.",
                "屏幕未报告当前分辨率下可用的刷新率。");
        }
        else if (_batteryRates.Count == 0)
        {
            danger = true;
            // The page was built while the display was away, so there are no rows to
            // populate now. Reopening the panel builds them.
            _notice.Text = L.T(
                "Экран снова сообщает частоты. Откройте панель заново, чтобы выбрать.",
                "The display reports its rates again. Reopen the panel to choose one.",
                "屏幕已重新报告刷新率，重新打开面板后即可选择。");
        }
        else if (!RefreshRateController.IsSingleDisplay())
        {
            _notice.Text = L.T(
                "Подключён внешний экран. Автопереключение приостановлено, встроенный экран можно задать вручную.",
                "External display connected. Automatic switching is paused, manual selection still works.",
                "已连接外接屏，自动切换已暂停，仍可手动调整内置屏。");
        }
        else
        {
            _notice.Text = string.Empty;
        }

        _notice.ForeColor = danger ? AppTheme.Danger : AppTheme.Muted;
        _notice.Visible = _notice.Text.Length > 0;
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        RefreshRateController.DisplayMode? mode;
        IReadOnlyList<uint> rates;
        if (_initialDisplayQuery is { } initial)
        {
            _initialDisplayQuery = null;
            mode = initial.Mode;
            rates = initial.Rates;
        }
        else
        {
            mode = RefreshRateController.Query();
            rates = mode is { } current ? RefreshRateController.AvailableRates(current) : [];
        }

        _updating = true;
        _switch.Checked = HardwareSettings.RefreshRateSwitch;
        _skipFullScreen.Checked = HardwareSettings.SkipRefreshRateInFullScreen;
        UpdateAutoSwitchOptionsVisibility(_switch.Checked);

        var battery = HardwareSettings.ResolveBatteryRefreshRate(rates);
        var ac = HardwareSettings.ResolveAcRefreshRate(rates);
        if (!_rateBusy)
        {
            foreach (var (rate, button) in _batteryRates)
                button.Checked = rate == battery;
            foreach (var (rate, button) in _acRates)
                button.Checked = rate == ac;
        }

        var profileAvailable = DisplayColorProfile.IsAvailable();
        if (_colorSection is null ? profileAvailable : profileAvailable != _colorBuiltWithProfile)
        {
            if (_colorSection is not null)
            {
                RemoveFromStack(_colorSection);
                _colorSection = null;
                _colorButtons.Clear();
                _colorHdrNotice = null;
                _colorStatus = null;
                _colorTitleStatus = null;
            }
            BuildColorSection();
        }

        if (_colorButtons.Count > 0)
        {
            var space = HardwareSettings.EyeCareColorSpace;
            foreach (var (value, button) in _colorButtons)
                button.Checked = value == space;
            if (_colorTitleStatus is not null)
                _colorTitleStatus.Text = ColorModeController.ModeName(space);
            if (_colorHdrNotice is not null)
                _colorHdrNotice.Visible = AdvancedColor.IsEnabled();
        }
        _updating = false;

        ApplyAvailability(mode, rates);

        if (mode is { } display)
        {
            _titleStatus.Text = $"{display.Hertz} Hz";
            // The hertz figure is in the title; the line below says which panel it is.
            _modeLabel.Text = string.Format(
                L.T("Встроенный экран {0}×{1}",
                    "Internal display {0}×{1}",
                    "内置屏幕 {0}×{1}"),
                display.Width, display.Height);
            _modeLabel.Visible = true;
        }
        else
        {
            _titleStatus.Text = L.T("экран не найден", "no display", "未找到内置屏幕");
            _modeLabel.Text = string.Empty;
            _modeLabel.Visible = false;
        }

        var ratesChanged = _batteryRates.Count > 0 && rates.Count > 0
            && !_batteryRates.Select(pair => pair.Rate).SequenceEqual(rates);
        if (ratesChanged)
        {
            // DI-D1: disable stale rate buttons when the panel's mode list changed while open.
            foreach (var (_, button) in _batteryRates)
                button.Enabled = false;
            foreach (var (_, button) in _acRates)
                button.Enabled = false;
            _savedUnavailable.Text = L.T(
                "Список частот экрана изменился. Закройте и снова откройте панель.",
                "Available display rates changed. Close and reopen the panel.",
                "屏幕可用刷新率已变化，请关闭并重新打开面板。");
            _savedUnavailable.Visible = true;
            return;
        }

        var missing = new List<string>();
        if (battery != 0 && _batteryRates.Count > 0 && HardwareSettings.HasStoredBatteryRefreshRate
            && _batteryRates.All(pair => pair.Rate != battery))
            missing.Add($"{L.T("от батареи", "on battery", "电池供电")} {battery} Hz");
        if (ac != 0 && _acRates.Count > 0 && HardwareSettings.HasStoredAcRefreshRate
            && _acRates.All(pair => pair.Rate != ac))
            missing.Add($"{L.T("от сети", "on AC", "接通电源")} {ac} Hz");
        _savedUnavailable.Text = missing.Count == 0
            ? string.Empty
            : string.Format(
                L.T("Сохранённое значение сейчас недоступно: {0}.",
                    "The saved value is currently unavailable: {0}.",
                    "保存值当前不可用：{0}。"),
                string.Join(", ", missing));
        // An empty label still takes its line and its margins: without this the card
        // keeps a gap of about forty points between the rate rows and the switch below.
        _savedUnavailable.Visible = _savedUnavailable.Text.Length > 0;

        RefreshKeepAwake();
        SyncExternalBrightnessSection();
        _ = _externalBrightness.RefreshAsync();
    }
}