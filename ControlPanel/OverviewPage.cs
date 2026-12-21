namespace HonorMagicBookHelper;

using System.Globalization;

/// <summary>
/// What the title row of the state card has to say about a strip of dashes. Three
/// different situations end in the same empty cells and need three different sentences:
/// a read that is under way, a machine whose background task was never bound - the dashes
/// are missing rights, not a fault - and a read that failed with the task in place.
/// </summary>
internal enum SensorHint
{
    /// <summary>The firmware snapshot is fresh; the cells carry values.</summary>
    Values,
    /// <summary>The privileged read the tray was asked for has not answered yet.</summary>
    Reading,
    /// <summary>No snapshot and no background task to read one: the fix is the settings page.</summary>
    NotAuthorized,
    /// <summary>No snapshot, and the task is bound: the read itself failed or timed out.</summary>
    Stale
}

/// <summary>
/// Overview: a strip of live sensor values and four tiles, each leading to its own page.
/// The values come from the same <see cref="DeviceState"/> as the tray tooltip, so
/// there can be no discrepancy between the window and the icon. The operating-system
/// values (load, memory, free space, network) come from <see cref="SystemSensors"/>, which
/// is sampled while this page is on screen and not at all while it is not.
///
/// The tiles are a 2×2 grid rather than four columns in a row. A quarter of the window
/// is too narrow for a value with a caption and a meter: the sub-line wrapped into two
/// lines and the tile grew taller than it was wide. Two columns leave room for the
/// caption, the value, one line of context and the meter that shows where the value
/// sits on its scale.
/// </summary>
internal sealed class OverviewPage : ControlPanelPage
{
    // Once a second: it is the interval at which a load or a network figure reads as live,
    // and it costs two system calls, one drive query and one enumeration of the adapters.
    private const int SystemSampleIntervalMilliseconds = 1_000;

    // The tray drops a poll that comes sooner than five seconds after the previous one, so
    // asking more often would only add requests that are refused.
    private const int SensorRefreshRequestIntervalMilliseconds = 5_000;

    private readonly Label _batteryValue;
    private readonly Label _batterySub;
    private readonly TileMeter _batteryMeter;
    private readonly Label _backlightValue;
    private readonly Label _backlightSub;
    private readonly TileMeter _backlightMeter;
    private readonly Label _displayValue;
    private readonly Label _displaySub;
    private readonly TileMeter _displayMeter;
    private readonly Label _performanceValue;
    private readonly Label _performanceSub;
    private readonly TileMeter _performanceMeter;

    // Not readonly: the strip is built by BuildSensorCard, and a readonly field cannot be
    // assigned from a method the constructor calls.
    private Label _cpuValue = null!;
    private Label _fanValue = null!;
    private Label _batterySensorValue = null!;
    private Label _memoryValue = null!;
    private Label _diskValue = null!;
    private Label _networkValue = null!;
    private Label _sensorStale = null!;
    private FlatActionButton _sensorBindLink = null!;
    // Machines without the Intel RAPL domains have no package power to show: the processor
    // cell then carries temperature and load only, instead of a third reading that is
    // always a dash.
    private bool _hasProcessorPower;
    private readonly System.Windows.Forms.Timer _systemTimer = new() { Interval = SystemSampleIntervalMilliseconds };
    // The last firmware snapshot: the strip mixes it with the fresh system values, so it
    // has to be kept between ticks.
    private DeviceState _state;

    // Set between the request for a privileged read and the tray's answer: the strip says
    // that it is reading instead of saying that nothing was refreshed.
    private bool _sensorRefreshPending;
    private long _lastSensorRefreshRequest = -SensorRefreshRequestIntervalMilliseconds;

    // Whether the privileged task is bound to this file: null while the question has not
    // been answered. The answer only decides which sentence the title row carries, so it is
    // asked for while there is no snapshot and never on the interface thread.
    private bool? _taskBound;
    private bool _taskCheckRunning;
    // The link and the status share the title row, so which one is up has to be remembered:
    // Control.Visible answers false for a control whose page is hidden.
    private bool _bindHintShown;

    private readonly int _iconSize;
    private readonly int _captionTop;
    private readonly int _captionHeight;
    private readonly int _valueTop;
    private readonly int _subTop;
    private readonly int _subHeight;
    private readonly int _meterTop;
    private readonly int _meterHeight;
    private readonly int _cellHeight;

    internal OverviewPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Обзор", "Overview", "概览"));

        // Row heights are computed from the actual fonts: at 225 % the caption
        // takes 36 points, and a hard-coded design value would cut everything off.
        var legend = AppTheme.LegendFont.Height;
        _iconSize = Owner.Scale(Metrics.IconTile);
        // The icon shares the caption line and is taller than the caption text, so the
        // line is as high as the icon: otherwise the icon would reach into the value below.
        _captionHeight = Math.Max(legend, _iconSize);
        _captionTop = Owner.Scale(Metrics.TilePaddingTop);
        _valueTop = _captionTop + _captionHeight + Owner.Scale(Metrics.Space2);
        _subTop = _valueTop + AppTheme.ValueFont.Height + Owner.Scale(Metrics.Space2);
        _subHeight = legend + Owner.Scale(Metrics.Space2);
        _meterTop = _subTop + _subHeight + Owner.Scale(Metrics.TileMeterGap);
        _meterHeight = Owner.Scale(Metrics.TileMeterHeight);
        _cellHeight = _meterTop + _meterHeight + Owner.Scale(Metrics.TilePaddingBottom);

        BuildSensorCard();

        // The strip mixes the firmware snapshot with the operating-system values, which
        // change every second. The timer runs only while this page is actually on screen:
        // a tray application should not keep a one-second loop alive for a window nobody
        // is looking at.
        _systemTimer.Tick += (_, _) =>
        {
            if (Owner.IsSliding || Owner.WindowState == FormWindowState.Minimized)
            {
                _systemTimer.Stop();
                return;
            }

            try
            {
                SystemSensors.Refresh();
                UpdateSensorValues();
            }
            catch (Exception exception)
            {
                // A reading that fails must not reach the interface thread handler: the timer
                // fires every second, and a card would appear once per half minute for as long
                // as the failure lasts. The run stops instead and starts again the next time
                // the page is shown or the panel finishes sliding in.
                AppLog.Error("Updating the system sensor strip failed", exception);
                _systemTimer.Stop();
            }
        };

        Owner.Resize += OnOwnerResize;

        var card = CreateSection(
            L.T("Быстрый доступ", "Quick access", "快捷入口"),
            null,
            out _,
            PanelIcon.Overview);
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 2,
            Height = _cellHeight * 2,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

        (_batteryValue, _batterySub, _batteryMeter) = AddTile(grid, 0, 0,
            L.T("Батарея", "Battery", "电池"), PanelIcon.Battery, TileMeter.MeterKind.Range,
            () => Owner.SelectPage(PanelPageKind.Power));
        (_backlightValue, _backlightSub, _backlightMeter) = AddTile(grid, 1, 0,
            L.T("Подсветка", "Backlight", "键盘背光"), PanelIcon.Backlight, TileMeter.MeterKind.Segments,
            () => Owner.SelectPage(PanelPageKind.Keyboard));
        (_displayValue, _displaySub, _displayMeter) = AddTile(grid, 0, 1,
            L.T("Частота обновления", "Refresh rate", "刷新率"), PanelIcon.Display, TileMeter.MeterKind.Segments,
            () => Owner.SelectPage(PanelPageKind.Display));
        (_performanceValue, _performanceSub, _performanceMeter) = AddTile(grid, 1, 1,
            L.T("Режим", "Mode", "性能模式"), PanelIcon.Bolt, TileMeter.MeterKind.Segments,
            () => Owner.SelectPage(PanelPageKind.Power));

        card.Controls.Add(grid);
        FitChildren(card);

        Owner.SlideCompleted += (_, _) => UpdateSystemSampling();
        RefreshState();
    }

    /// <summary>
    /// The live values that no setting on the panel can show: they are read from the
    /// sensors the tray already polls and from the operating system, so the strip costs
    /// no extra work. It used to be one line of small text at the right edge of the
    /// performance page header, where it was read by nobody who was not already on that
    /// page.
    ///
    /// Two rows of three, one subject per cell: the processor with its temperature, load and
    /// package power, the fans, the battery with its temperature and power, then memory, the
    /// system drive and the network. Four columns left about 90 points of text per cell and
    /// cut off a pair of four-digit fan speeds and two network rates; three leave 120. The
    /// load sits next to the temperature because the pair is what makes either number
    /// meaningful - "62 °C" alone does not say whether the fan is spinning because of a load
    /// or despite there being none - and the watts sit in the same cell for the same reason:
    /// a temperature without the power behind it says nothing about the machine.
    /// </summary>
    private void BuildSensorCard()
    {
        // The two cards get their own captions: an untitled pair read as one long panel,
        // and the lower card is a set of shortcuts rather than more state.
        var card = CreateSection(
            L.T("Состояние", "State", "系统状态"),
            null,
            out _sensorStale,
            out _sensorBindLink,
            PanelIcon.Activity);
        // The dashes in the cells have a second possible reason: without the background
        // task every privileged read is refused, and "sensors not refreshed" then describes
        // a fault that is not there. The link says where to fix it and stops being shown
        // as soon as the task is bound.
        _sensorBindLink.Text = SensorsNotAuthorized;
        _sensorBindLink.AccessibleName = SensorsNotAuthorized;
        _sensorBindLink.Click += (_, _) => Owner.OpenBackgroundAccess();
        var rowHeight = AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space2) + AppTheme.BaseFont.Height;

        _hasProcessorPower = PowerSensors.ProcessorAvailable();
        var columns = 3;
        var strip = new TableLayoutPanel
        {
            ColumnCount = columns,
            RowCount = 3,
            // Two rows of cells with a hairline between them: without the line the two ran
            // together as one block of six values.
            Height = rowHeight * 2 + Owner.Scale(Metrics.Space12),
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        for (var column = 0; column < columns; column++)
            strip.ColumnStyles.Add(new ColumnStyle(
                SizeType.Percent,
                column switch
                {
                    0 => Metrics.SensorColumnFirst,
                    1 => Metrics.SensorColumnSecond,
                    _ => Metrics.SensorColumnThird
                }));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        strip.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        strip.Controls.Add(new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Separator,
            Margin = Padding.Empty
        }, 0, 1);
        strip.SetColumnSpan(strip.GetControlFromPosition(0, 1)!, columns);

        _cpuValue = AddSensor(strip, 0, 0, L.T("Процессор", "CPU", "处理器"), PanelIcon.Thermometer);
        _fanValue = AddSensor(strip, 1, 0, L.T("Вентиляторы", "Fans", "风扇"), PanelIcon.Fan);
        _batterySensorValue = AddSensor(strip, 2, 0, L.T("Батарея", "Battery", "电池"), PanelIcon.Battery);

        _memoryValue = AddSensor(strip, 0, 2, L.T("Память", "Memory", "内存"), PanelIcon.Memory);
        // The drive is named rather than described: "free space" alone does not say where,
        // and the system volume is the only one the application has an opinion about.
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var drive = systemRoot.TrimEnd('\\').TrimEnd(':');
        _diskValue = AddSensor(
            strip, 1, 2,
            L.T($"{drive}: свободно", $"{drive}: free", $"{drive}盘可用空间"),
            PanelIcon.Disk);
        _networkValue = AddSensor(strip, 2, 2, L.T("Сеть", "Network", "网络"), PanelIcon.Network);

        card.Controls.Add(strip);
        FitChildren(card);
    }

    private Label AddSensor(TableLayoutPanel strip, int column, int row, string caption, PanelIcon icon)
    {
        var iconSize = Owner.Scale(Metrics.IconInline);
        var cell = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        var iconView = new PanelIconView(icon)
        {
            Size = new Size(iconSize, iconSize),
            Location = new Point(0, Math.Max(0, (cell.Height - iconSize) / 2)),
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        var left = Owner.Scale(Metrics.CardTextLeft);
        var captionLabel = new Label
        {
            Text = caption,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = AppTheme.LegendFont.Height,
            Location = new Point(left, 0),
            AutoEllipsis = true,
            Margin = Padding.Empty
        };
        // A plain label, not a FadingLabel: the strip is repainted once a second, and the
        // fade starts by painting the text in the background colour. At a five-second
        // sensor poll that was a soft highlight; at one second per value it is a flicker.
        var valueLabel = new Label
        {
            Text = "—",
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = AppTheme.BaseFont.Height,
            Location = new Point(left, AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space2)),
            AutoEllipsis = true,
            Margin = Padding.Empty
        };
        cell.Controls.Add(iconView);
        cell.Controls.Add(captionLabel);
        cell.Controls.Add(valueLabel);
        var rightPad = column < strip.ColumnCount - 1 ? Owner.Scale(Metrics.Space8) : 0;
        cell.Resize += (_, _) =>
        {
            iconView.Location = new Point(0, Math.Max(0, (cell.ClientSize.Height - iconSize) / 2));
            var width = Math.Max(Owner.Scale(Metrics.MinLabelWidth), cell.ClientSize.Width - left - rightPad);
            captionLabel.Width = width;
            valueLabel.Width = width;
        };

        strip.Controls.Add(cell, column, row);
        return valueLabel;
    }

    private (Label Value, Label Sub, TileMeter Meter) AddTile(
        TableLayoutPanel grid, int column, int row, string caption, PanelIcon icon,
        TileMeter.MeterKind kind, Action navigate)
    {
        // Manual layout instead of a nested table: rows with known heights are easier to
        // keep in a fixed tile, while a table in AutoSize mode would clip the main value.
        var cell = new OverviewTile
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            Activate = navigate,
            AccessibleName = caption
        };

        var parts = new List<Control> { cell };

        // The icon shares the caption line: the value below keeps the full width of the tile.
        // Column 0 stays flush with the card's left edge and stops before the centre hairline;
        // column 1 starts after the same inset so adjacent tile meters never visually fuse.
        var leftInset = column > 0 ? Owner.Scale(Metrics.TileColumnInset) : 0;
        var rightInset = column == 0 ? Owner.Scale(Metrics.TileColumnInset) : 0;
        var textLeft = leftInset + Owner.Scale(Metrics.CardTextLeft);
        var iconView = new PanelIconView(icon)
        {
            Size = new Size(_iconSize, _iconSize),
            Location = new Point(leftInset, _captionTop + Math.Max(0, (_captionHeight - _iconSize) / 2)),
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        cell.Controls.Add(iconView);
        parts.Add(iconView);

        var captionLabel = new Label
        {
            Text = caption,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = true,
            Location = new Point(textLeft, _captionTop)
        };
        var valueLabel = new FadingLabel
        {
            Text = "—",
            Font = AppTheme.ValueFont,
            ForeColor = AppTheme.Foreground,
            AutoSize = true,
            Location = new Point(textLeft, _valueTop)
        };
        var subLabel = new FadingLabel
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = false,
            Height = _subHeight,
            Location = new Point(textLeft, _subTop),
            AutoEllipsis = true
        };
        // Aligned with the tile's own icon edge while stopping clear of the centre divider.
        var meter = new TileMeter(kind)
        {
            Height = _meterHeight,
            Location = new Point(leftInset, _meterTop),
            Margin = Padding.Empty
        };

        // The chevron is the only sign that the whole tile is a button, and it costs
        // nothing until the pointer is over it.
        var chevron = new PanelIconView(PanelIcon.Chevron)
        {
            Size = new Size(_iconSize, _iconSize),
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            Visible = false
        };
        cell.Controls.Add(chevron);
        parts.Add(chevron);

        cell.Controls.Add(captionLabel);
        cell.Controls.Add(valueLabel);
        cell.Controls.Add(subLabel);
        cell.Controls.Add(meter);
        parts.Add(captionLabel);
        parts.Add(valueLabel);
        parts.Add(subLabel);
        parts.Add(meter);

        cell.Resize += (_, _) =>
        {
            var contentRight = Math.Max(textLeft, cell.ClientSize.Width - rightInset);
            subLabel.Width = Math.Max(Owner.Scale(Metrics.MinLabelWidth), contentRight - textLeft);
            meter.Width = Math.Max(0, contentRight - leftInset);
            chevron.SetBounds(
                Math.Max(textLeft, contentRight - _iconSize),
                _captionTop + Math.Max(0, (_captionHeight - _iconSize) / 2),
                _iconSize,
                _iconSize);
        };

        // The whole tile is one button: highlighting on hover and press
        // shows this before the click. Previously the cursor was the only hint.
        var normal = AppTheme.Card;
        var hovered = AppTheme.Surface;
        var pressed = AppTheme.Pressed(AppTheme.Surface);
        void Tint(Color color)
        {
            foreach (var part in parts)
                part.BackColor = color;
            chevron.Visible = color != normal;
        }
        Tint(normal);

        // The separators are drawn rather than occupying a column: two equal columns
        // are easier to keep as percentages. They run from edge to edge of the tile, as the
        // hairline in the sensor card does across the whole strip.
        cell.Paint += (_, paint) =>
        {
            using var pen = new Pen(AppTheme.Separator);
            if (column > 0)
                paint.Graphics.DrawLine(pen, 0, 0, 0, cell.Height);
            if (row > 0)
                paint.Graphics.DrawLine(pen, 0, 0, cell.Width, 0);
        };

        foreach (Control target in parts)
        {
            target.Cursor = Cursors.Hand;
            target.Click += (_, _) => navigate();
            target.MouseEnter += (_, _) => Tint(hovered);
            target.MouseLeave += (_, _) => Tint(normal);
            target.MouseDown += (_, eventArgs) =>
            {
                if (eventArgs.Button == MouseButtons.Left)
                    Tint(pressed);
            };
            target.MouseUp += (_, _) => Tint(hovered);
        }

        // The pointer and the keyboard share the same "this is a button" cue: the chevron
        // appears on focus as well, and the focus frame is drawn by OverviewTile itself.
        cell.GotFocus += (_, _) => Tint(hovered);
        cell.LostFocus += (_, _) => Tint(normal);

        grid.Controls.Add(cell, column, row);
        return (valueLabel, subLabel, meter);
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        _state = state;
        var power = SystemInformation.PowerStatus;
        var hasBatteryPercent =
            (power.BatteryChargeStatus & (BatteryChargeStatus.NoSystemBattery | BatteryChargeStatus.Unknown)) == 0
            && power.BatteryLifePercent is >= 0 and <= 1f;
        var percent = hasBatteryPercent
            ? (int)Math.Round(power.BatteryLifePercent * 100)
            : (int?)null;
        var percentText = percent is { } value ? $"{value}%" : "—";

        _batteryValue.Text = percentText;
        var batteryModeText = HardwareSettings.OneTimeFullChargeRestoreMode.HasValue
            ? L.T("Разовый 100%", "100% once", "临时充满")
            : ModeName(state.BatteryMode);
        _batterySub.Text = $"{PowerWord(power)} · {batteryModeText}";
        var range = state.ChargeStart.HasValue && state.ChargeEnd.HasValue
            ? (Start: state.ChargeStart.Value, End: state.ChargeEnd.Value)
            : DeviceState.NominalRange(state.BatteryMode) ?? (0, 100);
        _batteryMeter.SetRange(range.Start, range.End, percent);

        _backlightValue.Text = BacklightName(state.Backlight);
        _backlightSub.Text = TimeoutName(HardwareSettings.KeyboardBacklightTimeout);
        _backlightMeter.SetSegments(3, state.Backlight switch
        {
            KeyboardBacklightLevel.Off => 0,
            KeyboardBacklightLevel.Low => 1,
            KeyboardBacklightLevel.High => 2,
            _ => null
        });

        if (RefreshRateController.Query() is { } display)
        {
            var rates = RefreshRateController.AvailableRates(display);
            // The refresh rate is the main value, the resolution goes into the caption:
            // the string «3120×2080 @ 120 Hz» does not fit into half of the window.
            _displayValue.Text = $"{display.Hertz} Hz";
            var suffix = RefreshRateController.IsSingleDisplay()
                ? (power.PowerLineStatus == PowerLineStatus.Online
                    ? L.T("от сети", "on AC power", "接通电源")
                    : L.T("от батареи", "on battery", "使用电池"))
                : L.T("несколько экранов", "multi-display", "多屏显示");
            _displaySub.Text = $"{display.Width}×{display.Height} · {suffix}";

            var segments = Math.Max(2, rates.Count);
            var activeIndex = -1;
            for (var index = 0; index < rates.Count; index++)
            {
                if (rates[index] == display.Hertz)
                {
                    activeIndex = index;
                    break;
                }
            }
            _displayMeter.SetSegments(segments, activeIndex >= 0 ? activeIndex : null);
        }
        else
        {
            _displayValue.Text = "—";
            _displaySub.Text = L.T("встроенный экран не найден", "no internal display", "未找到内置屏幕");
            _displayMeter.SetSegments(2, null);
        }

        if (state.HunterModeActive)
        {
            _performanceValue.Text = "HUNTER";
            _performanceSub.Text = L.T(
                "управляется HONOR PC Manager",
                "controlled by HONOR PC Manager",
                "由电脑管家控制");
        }
        else
        {
            _performanceValue.Text = state.PerformanceModeActive
                ? L.T("производительный", "performance", "高性能")
                : L.T("умный", "smart", "智能");
            _performanceSub.Text = state.PerformanceModeActive
                ? L.T("Fn+P выключает", "Fn+P turns it off", "Fn+P 可关闭")
                : L.T("Fn+P включает", "Fn+P turns it on", "Fn+P 可开启");
        }
        // HUNTER is not one of the two segments the switch offers: the meter shows "not
        // selectable here" rather than lighting the performance segment as if the panel
        // had turned it on.
        _performanceMeter.SetSegments(2,
            state.HunterModeActive ? null : state.PerformanceModeActive ? 1 : 0);

        // Opening or switching to the page is also what starts the one-second sampling;
        // the first sample only establishes the CPU and network baselines.
        UpdateSystemSampling();
        // Which sentence the title row carries depends on whether a background task exists
        // to read the sensors at all, so the question is asked as soon as the answer can
        // differ - with values on screen it changes nothing.
        if (!state.HasHardwareState)
            RequestTaskBindingCheck();
        UpdateSensorValues();
    }

    /// <summary>
    /// Starts or stops the one-second sampling with the page's visibility. <c>Visible</c>
    /// is the effective visibility here, which is exactly the question: the page is only
    /// on screen while the panel is open and this page is the selected one.
    /// </summary>
    private void UpdateSystemSampling()
    {
        if (IsDisposed)
        {
            _systemTimer.Stop();
            return;
        }

        // While the panel is moving, a one-second timer and the repaint it causes are frames
        // the slide cannot afford; SlideCompleted below starts it once the panel is in place.
        if (!Visible || !Owner.Visible || Owner.IsSliding || Owner.WindowState == FormWindowState.Minimized)
        {
            _systemTimer.Stop();
            return;
        }

        if (_systemTimer.Enabled)
            return;

        try
        {
            SystemSensors.Refresh();
        }
        catch (Exception exception)
        {
            // Same rule as in the tick above: the first sample of a run must not throw out of
            // a visibility handler either, and without it there is nothing to show.
            AppLog.Error("Sampling the system sensors failed", exception);
            return;
        }

        _systemTimer.Start();
    }

    protected override void OnVisibleChanged(EventArgs eventArgs)
    {
        base.OnVisibleChanged(eventArgs);
        UpdateSystemSampling();
        if (Visible)
            RequestSensorRefreshIfStale();
    }

    /// <summary>
    /// Asks the tray for a privileged read when the snapshot behind the strip is too old.
    /// The tray polls the sensors when the application starts and while the pointer rests
    /// on its icon; a panel opened from a function key or from the touchpad gesture never
    /// touches that icon, so without this the strip would show "not refreshed" and wait
    /// for a coincidence.
    /// </summary>
    private void RequestSensorRefreshIfStale()
    {
        if (_state.HasHardwareState || _sensorRefreshPending || IsDisposed)
            return;

        var now = Environment.TickCount64;
        if (now - _lastSensorRefreshRequest < SensorRefreshRequestIntervalMilliseconds)
            return;

        _lastSensorRefreshRequest = now;
        _sensorRefreshPending = true;
        // Painted before the request, not after it: the task answers in a second or two,
        // and the strip must not say "not refreshed" while the read is already under way.
        UpdateSensorValues();
        Owner.RequestSensorRefresh();
    }

    /// <summary>
    /// The tray's read has finished. A failed or skipped one only clears the waiting
    /// state - there is no fresh snapshot to paint either way. Page switching is what asks
    /// again: a retry from here would hammer the privileged task while it keeps failing.
    /// </summary>
    internal void OnSensorsFinished(bool succeeded)
    {
        if (!_sensorRefreshPending && !succeeded)
            return;

        _sensorRefreshPending = false;
        RefreshState();
    }

    /// <summary>
    /// The background task has just been bound on the settings page. The dashes were caused
    /// by missing rights, so the read is asked for now instead of waiting for the next page
    /// switch, and the title row stops offering a binding that already exists.
    /// </summary>
    internal void OnBackgroundTaskBound()
    {
        _taskBound = true;
        _sensorRefreshPending = true;
        _lastSensorRefreshRequest = Environment.TickCount64;
        UpdateSensorValues();
        Owner.RequestSensorRefresh();
    }

    /// <summary>
    /// Paints the values from the two snapshots: the firmware one (CPU and battery
    /// temperature, fans) and the operating-system one (load, power, memory, free space,
    /// network). A stale firmware snapshot only blanks the firmware part of a cell - the
    /// system values keep updating, because they do not depend on the privileged task at all.
    /// </summary>
    private void UpdateSensorValues()
    {
        var system = SystemSensors.Current;

        // The firmware readings are null when the snapshot is stale and each cell writes its
        // own dash for them; the system readings beside them stay live.
        _cpuValue.Text = FormatProcessor(
            _state.CpuTemperature,
            system.CpuLoadPercent,
            _hasProcessorPower ? system.CpuPackageWatts : null);
        _fanValue.Text = FormatFans(_state.Fan1Rpm, _state.Fan2Rpm);
        // The sign is the whole meaning here: the same number is a drain on battery and a
        // charge on AC, and the cell has no room for the sentence that would say so.
        _batterySensorValue.Text = FormatBattery(_state.BatteryTemperature, system.BatteryPowerWatts);

        var hint = ResolveSensorHint(_state.HasHardwareState, _sensorRefreshPending, _taskBound);
        if (hint == SensorHint.Values)
            _sensorRefreshPending = false;

        // The reason is written once, in the title row: cells full of dashes and no
        // sentence read as if the machine had no sensors. "Not authorized" is the one
        // reason a person can act on, so it takes the place with a link.
        ShowBindHint(hint == SensorHint.NotAuthorized);
        if (hint != SensorHint.NotAuthorized)
        {
            var text = hint switch
            {
                SensorHint.Values => string.Empty,
                SensorHint.Reading => SensorsRefreshing,
                _ => SensorsStale
            };
            if (_sensorStale.Text != text)
            {
                // Reading is not a fault, so it stays in the muted colour the warning would
                // contradict. The colour goes in first: the title status fades in from the
                // background, and the fade starts with whatever colour the label has.
                _sensorStale.ForeColor = hint == SensorHint.Reading ? AppTheme.Muted : AppTheme.Danger;
                _sensorStale.Text = text;
            }
        }

        _memoryValue.Text = system is { MemoryUsedBytes: { } used, MemoryTotalBytes: { } total }
            ? $"{Gigabytes(used, "0.0")} / {Gigabytes(total, "0")} " + ByteUnit
            : "—";
        _diskValue.Text = system.DiskFreeBytes is { } free ? $"{Gigabytes(free, "0")} " + ByteUnit : "—";
        _networkValue.Text = FormatNetwork(system.NetworkDownBytesPerSecond, system.NetworkUpBytesPerSecond);
    }

    /// <summary>
    /// Picks the sentence for the title row. The order is the meaning: a snapshot with
    /// values overrides everything, a read under way outranks the missing binding it would
    /// hide, and "not authorized" is only said when the check actually answered no - an
    /// unanswered or failed check must not accuse the installation of anything.
    /// </summary>
    internal static SensorHint ResolveSensorHint(bool hasSnapshot, bool reading, bool? taskBound)
        => hasSnapshot ? SensorHint.Values
            : reading ? SensorHint.Reading
            : taskBound == false ? SensorHint.NotAuthorized
            : SensorHint.Stale;

    private void ShowBindHint(bool show)
    {
        if (_bindHintShown == show)
            return;

        _bindHintShown = show;
        _sensorBindLink.Visible = show;
        _sensorStale.Visible = !show;
    }

    /// <summary>
    /// Asks, off the interface thread, whether the privileged task is bound to this file.
    /// The inspection opens the task scheduler and compares paths, which is far too slow to
    /// run between two repaints of a page that samples once a second.
    /// </summary>
    private void RequestTaskBindingCheck()
    {
        if (_taskCheckRunning || IsDisposed)
            return;

        _taskCheckRunning = true;
        _ = CheckTaskBindingAsync();
    }

    private async Task CheckTaskBindingAsync()
    {
        var bound = true;
        try
        {
            bound = await Task.Run(PrivilegedHardware.AreTasksAvailable);
        }
        catch (Exception exception)
        {
            // A failed inspection is not a missing task: claiming "not authorized" there
            // would send people to a binding they may already have.
            AppLog.Error("Checking the privileged background task failed", exception);
        }
        finally
        {
            _taskCheckRunning = false;
        }

        if (IsDisposed)
            return;

        _taskBound = bound;
        UpdateSensorValues();
    }

    /// <summary>
    /// Temperature, load and package power share the processor cell: any one of them alone
    /// says little - the same 62 °C is idle next to a stopped fan and busy next to a
    /// spinning one, and the watts are what the temperature is made of. The power is left
    /// out rather than written as a dash on machines without the RAPL counters and on the
    /// first sample, which only establishes their baseline.
    /// </summary>
    private static string FormatProcessor(int? temperature, int? load, double? watts)
        => (temperature is { } value ? $"{value} °C" : "—")
            + " · "
            + (load is { } percent ? $"{percent}%" : "—")
            + (watts is { } power ? " · " + FormatPower(power, withSign: false) : string.Empty);

    private static string FormatBattery(int? temperature, double? watts)
        => (temperature is { } value ? $"{value} °C" : "—")
            + " · "
            + FormatPower(watts, withSign: true);

    /// <summary>
    /// One decimal of watts. The battery keeps its sign: "+12,3 Вт" while charging and
    /// "-9,9 Вт" while discharging is the only thing that tells the two apart inside one
    /// cell, and it is the same convention the tooltip uses. Zero is written without a sign
    /// because the charge limit holds the battery at its threshold and no current flows -
    /// a bare "+0,0" was read as a broken reading (issue #14).
    /// </summary>
    private static string FormatPower(double? watts, bool withSign)
    {
        if (watts is not { } value)
            return "—";

        var unit = L.T(" Вт", " W", " 瓦");
        if (Math.Abs(value) < 0.05)
            return "0" + unit;

        var number = value.ToString("0.0", CultureInfo.CurrentCulture);
        if (!withSign)
            return number + unit;

        // The sign is added here, so the number is formatted without its own: a negative
        // value already carries one, and prefixing another printed "--6.8".
        return (value > 0 ? "+" : "-") + Math.Abs(value).ToString("0.0", CultureInfo.CurrentCulture) + unit;
    }

    private string FormatFans(int? first, int? second)
    {
        var unit = L.T("об/мин", "RPM", "转/分");
        return first is { } left && second is { } right
            ? $"{left} / {right} {unit}"
            : (first ?? second) is { } fan
                ? $"{fan} {unit}"
                : "—";
    }

    private static string ByteUnit => L.T("ГБ", "GB", "GB");

    private static string Gigabytes(long bytes, string format)
        => (bytes / 1024d / 1024d / 1024d).ToString(format, CultureInfo.CurrentCulture);

    /// <summary>
    /// Both directions in one cell. The arrows are the only thing that tells them apart, and
    /// the unit is written once when both share it: "↓12,3 ↑1,2 МБ/с" is the same two
    /// numbers as "↓12,3 МБ/с ↑1,2 МБ/с" without the second unit.
    /// </summary>
    private static string FormatNetwork(long? down, long? up)
    {
        if (down is not { } downBytes || up is not { } upBytes)
            return "—";

        var downMegabytes = IsMegabytes(downBytes);
        var upMegabytes = IsMegabytes(upBytes);
        return downMegabytes == upMegabytes
            ? $"↓{RateValue(downBytes, downMegabytes)} ↑{RateValue(upBytes, upMegabytes)}{RateUnit(downMegabytes)}"
            : $"↓{RateValue(downBytes, downMegabytes)}{RateUnit(downMegabytes)}"
                + $" ↑{RateValue(upBytes, upMegabytes)}{RateUnit(upMegabytes)}";
    }

    /// <summary>Megabytes per second from one up, kilobytes below it: "0,4 МБ/с" reads worse than "410 КБ/с".</summary>
    private static bool IsMegabytes(long bytesPerSecond) => bytesPerSecond / (1024d * 1024d) >= 1;

    private static string RateValue(long bytesPerSecond, bool megabytes)
        => megabytes
            ? (bytesPerSecond / (1024d * 1024d)).ToString("0.0", CultureInfo.CurrentCulture)
            : (bytesPerSecond / 1024d).ToString("0", CultureInfo.CurrentCulture);

    private static string RateUnit(bool megabytes)
        => megabytes ? L.T(" МБ/с", " MB/s", " MB/s") : L.T(" КБ/с", " KB/s", " KB/s");

    private void OnOwnerResize(object? sender, EventArgs eventArgs)
        => UpdateSystemSampling();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Owner.Resize -= OnOwnerResize;
            _systemTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
