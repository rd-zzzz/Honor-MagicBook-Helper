namespace HonorMagicBookHelper;

/// <summary>
/// Overview: a strip of live sensor values and four tiles, each leading to its own page.
/// The values come from the same <see cref="DeviceState"/> as the tray tooltip, so
/// there can be no discrepancy between the window and the icon.
///
/// The tiles are a 2×2 grid rather than four columns in a row. A quarter of the window
/// is too narrow for a value with a caption and a meter: the sub-line wrapped into two
/// lines and the tile grew taller than it was wide. Two columns leave room for the
/// caption, the value, one line of context and the meter that shows where the value
/// sits on its scale.
/// </summary>
internal sealed class OverviewPage : ControlPanelPage
{
    private const int BatteryPageIndex = 1;
    private const int KeyboardPageIndex = 2;
    private const int DisplayPageIndex = 4;
    private const int PerformancePageIndex = 5;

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

    private readonly Label _cpuValue;
    private readonly Label _fanValue;
    private readonly Label _batteryTempValue;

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
            L.T("Обзор", "Overview", "概览"),
            L.T("Текущее состояние и быстрый переход к настройкам.",
                "Current state and a quick way into each setting.",
                "当前状态与常用设置的快捷入口。"));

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

        BuildSensorCard(out _cpuValue, out _fanValue, out _batteryTempValue);

        var card = CreateCard();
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
            () => Owner.SelectPage(BatteryPageIndex));
        (_backlightValue, _backlightSub, _backlightMeter) = AddTile(grid, 1, 0,
            L.T("Подсветка", "Backlight", "键盘背光"), PanelIcon.Backlight, TileMeter.MeterKind.Segments,
            () => Owner.SelectPage(KeyboardPageIndex));
        (_displayValue, _displaySub, _displayMeter) = AddTile(grid, 0, 1,
            L.T("Частота обновления", "Refresh rate", "刷新率"), PanelIcon.Display, TileMeter.MeterKind.Segments,
            () => Owner.SelectPage(DisplayPageIndex));
        (_performanceValue, _performanceSub, _performanceMeter) = AddTile(grid, 1, 1,
            L.T("Режим", "Mode", "性能模式"), PanelIcon.Bolt, TileMeter.MeterKind.Segments,
            () => Owner.SelectPage(PerformancePageIndex));

        card.Controls.Add(grid);
        FitChildren(card);

        RefreshState();
    }

    /// <summary>
    /// The live values that no setting on the panel can show: they are read from the
    /// sensors the tray already polls, so the strip costs no extra work. It used to be
    /// one line of small text at the right edge of the performance page header, where
    /// it was read by nobody who was not already on that page.
    /// </summary>
    private void BuildSensorCard(out Label cpu, out Label fan, out Label battery)
    {
        var card = CreateCard();
        var strip = new TableLayoutPanel
        {
            ColumnCount = 3,
            RowCount = 1,
            Height = AppTheme.LegendFont.Height + AppTheme.BaseFont.Height + Owner.Scale(Metrics.Space6),
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        for (var index = 0; index < 3; index++)
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        cpu = AddSensor(strip, 0, L.T("Процессор", "CPU", "处理器"), PanelIcon.Thermometer);
        fan = AddSensor(strip, 1, L.T("Вентиляторы", "Fans", "风扇"), PanelIcon.Fan);
        battery = AddSensor(strip, 2, L.T("Батарея", "Battery", "电池温度"), PanelIcon.Thermometer);

        card.Controls.Add(strip);
        FitChildren(card);
    }

    private Label AddSensor(TableLayoutPanel strip, int column, string caption, PanelIcon icon)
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
        var left = iconSize + Owner.Scale(Metrics.SensorGap);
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
        var valueLabel = new FadingLabel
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
        cell.Resize += (_, _) =>
        {
            iconView.Location = new Point(0, Math.Max(0, (cell.ClientSize.Height - iconSize) / 2));
            var width = Math.Max(Owner.Scale(Metrics.MinLabelWidth), cell.ClientSize.Width - left - Owner.Scale(Metrics.Space8));
            captionLabel.Width = width;
            valueLabel.Width = width;
        };

        strip.Controls.Add(cell, column, 0);
        return valueLabel;
    }

    private (Label Value, Label Sub, TileMeter Meter) AddTile(
        TableLayoutPanel grid, int column, int row, string caption, PanelIcon icon,
        TileMeter.MeterKind kind, Action navigate)
    {
        // Manual layout instead of a nested table: rows with known heights are easier to
        // keep in a fixed tile, while a table in AutoSize mode would clip the main value.
        var left = Owner.Scale(Metrics.TilePaddingX);
        var cell = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            Cursor = Cursors.Hand
        };

        var parts = new List<Control> { cell };

        // The icon shares the caption line: the value below keeps the full width of the tile.
        var captionLeft = left;
        var iconView = new PanelIconView(icon)
        {
            Size = new Size(_iconSize, _iconSize),
            Location = new Point(left, _captionTop + Math.Max(0, (_captionHeight - _iconSize) / 2)),
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        cell.Controls.Add(iconView);
        parts.Add(iconView);
        captionLeft += _iconSize + Owner.Scale(Metrics.Space6);

        var captionLabel = new Label
        {
            Text = caption,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = true,
            Location = new Point(captionLeft, _captionTop)
        };
        var valueLabel = new FadingLabel
        {
            Text = "—",
            Font = AppTheme.ValueFont,
            ForeColor = AppTheme.Foreground,
            AutoSize = true,
            Location = new Point(left, _valueTop)
        };
        var subLabel = new FadingLabel
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = false,
            Height = _subHeight,
            Location = new Point(left, _subTop),
            AutoEllipsis = true
        };
        var meter = new TileMeter(kind)
        {
            Height = _meterHeight,
            Location = new Point(left, _meterTop),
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
            var width = Math.Max(Owner.Scale(Metrics.MinLabelWidth), cell.ClientSize.Width - left - Owner.Scale(Metrics.TileSeparatorInset));
            subLabel.Width = width;
            meter.Width = width;
            chevron.SetBounds(
                Math.Max(left, cell.ClientSize.Width - _iconSize - Owner.Scale(Metrics.TileSeparatorInset)),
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
        // are easier to keep as percentages.
        cell.Paint += (_, paint) =>
        {
            using var pen = new Pen(AppTheme.Separator);
            if (column > 0)
                paint.Graphics.DrawLine(pen, 0, Owner.Scale(Metrics.TileSeparatorInset), 0, cell.Height - Owner.Scale(Metrics.TileSeparatorInset));
            if (row > 0)
                paint.Graphics.DrawLine(pen, Owner.Scale(Metrics.TileSeparatorInset), 0, cell.Width - Owner.Scale(Metrics.TileSeparatorInset), 0);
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

        grid.Controls.Add(cell, column, row);
        return (valueLabel, subLabel, meter);
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        var power = SystemInformation.PowerStatus;
        var percent = power.BatteryLifePercent >= 0
            ? (int)Math.Round(power.BatteryLifePercent * 100)
            : (int?)null;
        var percentText = percent is { } value ? $"{value}%" : "—";

        _batteryValue.Text = percentText;
        _batterySub.Text = $"{PowerWord(power)} · {ModeName(state.BatteryMode)}";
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
            // The refresh rate is the main value, the resolution goes into the caption:
            // the string «3120×2080 @ 120 Hz» does not fit into half of the window.
            _displayValue.Text = $"{display.Hertz} Hz";
            _displaySub.Text = $"{display.Width}×{display.Height} · " + (power.PowerLineStatus == PowerLineStatus.Online
                ? L.T("от сети", "on AC power", "接通电源")
                : L.T("от батареи", "on battery", "使用电池"));
            // The two segments are the pair the automatic switching works with: which of
            // the two saved rates is in force right now. It answers the question the
            // number alone cannot - "is this the battery rate or the AC rate?".
            _displayMeter.SetSegments(2, power.PowerLineStatus == PowerLineStatus.Online ? 1 : 0);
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
                "HUNTER 时：由电脑管家控制");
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
        _performanceMeter.SetSegments(2, state.PerformanceModeActive || state.HunterModeActive ? 1 : 0);

        RefreshSensors(state);
    }

    private void RefreshSensors(DeviceState state)
    {
        if (!state.HasHardwareState)
        {
            _cpuValue.Text = SensorsStale;
            _fanValue.Text = "—";
            _batteryTempValue.Text = "—";
            return;
        }

        _cpuValue.Text = state.CpuTemperature is { } cpu ? $"{cpu} °C" : "—";
        _batteryTempValue.Text = state.BatteryTemperature is { } battery ? $"{battery} °C" : "—";
        _fanValue.Text = state.Fan1Rpm is { } first && state.Fan2Rpm is { } second
            ? $"{first} / {second} " + L.T("об/мин", "RPM", "转/分")
            : (state.Fan1Rpm ?? state.Fan2Rpm) is { } fan
                ? fan.ToString() + " " + L.T("об/мин", "RPM", "转/分")
                : "—";
    }
}
