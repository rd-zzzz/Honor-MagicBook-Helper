namespace HonorMagicBookHelper;

/// <summary>
/// Overview: four status strips, each leading to its own page. The values
/// come from the same <see cref="DeviceState"/> as the tray tooltip, so
/// there can be no discrepancy between the window and the icon.
/// </summary>
internal sealed class OverviewPage : ControlPanelPage
{
    private const int BatteryPageIndex = 1;
    private const int KeyboardPageIndex = 2;
    private const int DisplayPageIndex = 4;
    private const int PerformancePageIndex = 5;

    private readonly Label _batteryValue;
    private readonly Label _batterySub;
    private readonly Label _backlightValue;
    private readonly Label _backlightSub;
    private readonly Label _displayValue;
    private readonly Label _displaySub;
    private readonly Label _performanceValue;
    private readonly Label _performanceSub;
    private readonly int _captionTop;
    private readonly int _valueTop;
    private readonly int _subTop;
    private readonly int _subHeight;

    internal OverviewPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Обзор", "Overview", "概览"),
            L.T("Состояние одним взглядом. Нажмите на любую полосу, чтобы открыть настройку.",
                "State at a glance. Click any strip to open its settings.",
                "一眼看清当前状态；点击任意一段进入对应设置。"));

        // Row heights are computed from the actual fonts: at 225 % the caption
        // takes 36 points, and the hard-coded design value of 92 points would cut everything off.
        var legend = AppTheme.LegendFont.Height;
        _captionTop = Owner.Scale(6);
        _valueTop = _captionTop + legend + Owner.Scale(2);
        _subTop = _valueTop + AppTheme.ValueFont.Height + Owner.Scale(2);
        _subHeight = legend * 2 + Owner.Scale(4);

        var strip = new TableLayoutPanel
        {
            ColumnCount = 4,
            RowCount = 1,
            Height = _subTop + _subHeight + Owner.Scale(8),
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(18))
        };
        for (var index = 0; index < 4; index++)
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        (_batteryValue, _batterySub) = AddSegment(strip, 0,
            L.T("Батарея", "Battery", "电池"), () => Owner.SelectPage(BatteryPageIndex));
        (_backlightValue, _backlightSub) = AddSegment(strip, 1,
            L.T("Подсветка", "Backlight", "键盘背光"), () => Owner.SelectPage(KeyboardPageIndex));
        (_displayValue, _displaySub) = AddSegment(strip, 2,
            L.T("Частота обновления", "Refresh rate", "刷新率"), () => Owner.SelectPage(DisplayPageIndex));
        (_performanceValue, _performanceSub) = AddSegment(strip, 3,
            L.T("Режим", "Mode", "性能模式"), () => Owner.SelectPage(PerformancePageIndex));

        AddToStack(strip);
        AddToStack(new Label
        {
            Text = L.T(
                "Датчики обновляются, пока указатель наведён на значок в трее.",
                "Sensors refresh while the pointer rests on the tray icon.",
                "传感器只在指针悬停于托盘图标时刷新。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = true,
            Margin = new Padding(0, Owner.Scale(4), 0, 0)
        });

        RefreshState();
    }

    private (Label Value, Label Sub) AddSegment(
        TableLayoutPanel strip, int column, string caption, Action navigate)
    {
        // Manual layout instead of a nested table: three rows with known
        // heights are easier to keep in a fixed 92-point strip, while a table
        // in AutoSize mode would clip the main value.
        var cell = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Background,
            Margin = Padding.Empty,
            Cursor = Cursors.Hand
        };

        var captionLabel = new Label
        {
            Text = caption,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = true,
            Location = new Point(Owner.Scale(14), _captionTop)
        };
        var valueLabel = new FadingLabel
        {
            Text = "—",
            Font = AppTheme.ValueFont,
            ForeColor = AppTheme.Foreground,
            AutoSize = true,
            Location = new Point(Owner.Scale(14), _valueTop)
        };
        var subLabel = new FadingLabel
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = false,
            Height = _subHeight,
            Location = new Point(Owner.Scale(14), _subTop),
            AutoEllipsis = true
        };

        cell.Controls.Add(captionLabel);
        cell.Controls.Add(valueLabel);
        cell.Controls.Add(subLabel);
        cell.Resize += (_, _) =>
            subLabel.Width = Math.Max(Owner.Scale(40), cell.ClientSize.Width - Owner.Scale(24));

        // The whole strip is one button: highlighting on hover and press
        // shows this before the click. Previously the cursor was the only hint.
        var normal = AppTheme.Background;
        var hovered = AppTheme.Surface;
        var pressed = AppTheme.Pressed(AppTheme.Surface);
        void Tint(Color color)
        {
            cell.BackColor = color;
            captionLabel.BackColor = color;
            valueLabel.BackColor = color;
            subLabel.BackColor = color;
        }
        Tint(normal);

        if (column > 0)
        {
            // The separator is drawn rather than occupying a column: four equal
            // strips are easier to keep as percentages.
            cell.Paint += (_, paint) =>
            {
                using var pen = new Pen(AppTheme.Separator);
                paint.Graphics.DrawLine(pen, 0, Owner.Scale(8), 0, cell.Height - Owner.Scale(8));
            };
        }

        foreach (Control target in new Control[] { cell, captionLabel, valueLabel, subLabel })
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

        strip.Controls.Add(cell, column, 0);
        return (valueLabel, subLabel);
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        var power = SystemInformation.PowerStatus;
        var percent = power.BatteryLifePercent >= 0
            ? $"{Math.Round(power.BatteryLifePercent * 100)}%"
            : "—";

        _batteryValue.Text = percent;
        _batterySub.Text = $"{PowerWord(power)} · {ModeName(state.BatteryMode)}";

        _backlightValue.Text = BacklightName(state.Backlight);
        _backlightSub.Text = TimeoutName(HardwareSettings.KeyboardBacklightTimeout);

        if (RefreshRateController.Query() is { } display)
        {
            // The refresh rate is the main value, the resolution goes into the caption:
            // the string «3120×2080 @ 120 Hz» does not fit into a quarter of the window.
            _displayValue.Text = $"{display.Hertz} Hz";
            _displaySub.Text = $"{display.Width}×{display.Height} · " + (power.PowerLineStatus == PowerLineStatus.Online
                ? L.T("от сети", "on AC power", "接通电源")
                : L.T("от батареи", "on battery", "使用电池"));
        }
        else
        {
            _displayValue.Text = "—";
            _displaySub.Text = L.T("встроенный экран не найден", "no internal display", "未找到内置屏幕");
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
    }
}
