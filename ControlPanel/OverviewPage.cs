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
    private readonly int _captionHeight;
    private readonly int _iconSize;
    private readonly int _valueTop;
    private readonly int _subTop;
    private readonly int _subHeight;

    internal OverviewPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(L.T("Обзор", "Overview", "概览"));

        // Row heights are computed from the actual fonts: at 225 % the caption
        // takes 36 points, and the hard-coded design value of 92 points would cut everything off.
        var legend = AppTheme.LegendFont.Height;
        _iconSize = Owner.Scale(16);
        // The icon shares the caption line and is taller than the caption text, so the
        // line is as high as the icon: otherwise the icon would reach into the value below.
        _captionHeight = Math.Max(legend, _iconSize);
        _captionTop = Owner.Scale(6);
        _valueTop = _captionTop + _captionHeight + Owner.Scale(2);
        _subTop = _valueTop + AppTheme.ValueFont.Height + Owner.Scale(2);
        _subHeight = legend * 2 + Owner.Scale(4);

        var card = CreateCard();
        // The hint moved out of the page header: the title alone is enough there,
        // and a line right above the strips points at the interaction itself.
        card.Controls.Add(new Label
        {
            Text = L.T("Нажмите на любую полосу, чтобы открыть настройку.",
                "Click any strip to open its settings.",
                "点击任意一段进入对应的设置。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = AppTheme.LegendFont.Height,
            Margin = new Padding(0, 0, 0, Owner.Scale(6))
        });
        var strip = new TableLayoutPanel
        {
            ColumnCount = 4,
            RowCount = 1,
            Height = _subTop + _subHeight + Owner.Scale(8),
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        for (var index = 0; index < 4; index++)
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        (_batteryValue, _batterySub) = AddSegment(strip, 0,
            L.T("Батарея", "Battery", "电池"), PanelIcon.Battery, () => Owner.SelectPage(BatteryPageIndex));
        (_backlightValue, _backlightSub) = AddSegment(strip, 1,
            L.T("Подсветка", "Backlight", "键盘背光"), PanelIcon.Backlight, () => Owner.SelectPage(KeyboardPageIndex));
        (_displayValue, _displaySub) = AddSegment(strip, 2,
            L.T("Частота обновления", "Refresh rate", "刷新率"), PanelIcon.Display, () => Owner.SelectPage(DisplayPageIndex));
        (_performanceValue, _performanceSub) = AddSegment(strip, 3,
            L.T("Режим", "Mode", "性能模式"), PanelIcon.Bolt, () => Owner.SelectPage(PerformancePageIndex));

        card.Controls.Add(strip);
        FitChildren(card);

        RefreshState();
    }

    private (Label Value, Label Sub) AddSegment(
        TableLayoutPanel strip, int column, string caption, PanelIcon icon, Action navigate)
    {
        // Manual layout instead of a nested table: three rows with known
        // heights are easier to keep in a fixed strip, while a table
        // in AutoSize mode would clip the main value.
        var left = Owner.Scale(14);
        var cell = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            Cursor = Cursors.Hand
        };

        var parts = new List<Control> { cell };

        // The icon shares the caption line: the value below keeps the full width of the strip.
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
        captionLeft += _iconSize + Owner.Scale(6);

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

        // The chevron is the only sign that the whole strip is a button, and it costs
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
        parts.Add(captionLabel);
        parts.Add(valueLabel);
        parts.Add(subLabel);
        cell.Resize += (_, _) =>
        {
            subLabel.Width = Math.Max(Owner.Scale(40), cell.ClientSize.Width - left - Owner.Scale(10));
            chevron.SetBounds(
                Math.Max(left, cell.ClientSize.Width - _iconSize - Owner.Scale(10)),
                _captionTop + Math.Max(0, (_captionHeight - _iconSize) / 2),
                _iconSize,
                _iconSize);
        };

        // The whole strip is one button: highlighting on hover and press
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
