namespace HonorMagicBookHelper;

/// <summary>
/// Common foundation for the control panel pages: header, vertical flow of
/// sections and the shared elements (toggle buttons, status line).
///
/// Sections are stacked in a FlowLayoutPanel from top to bottom. Each section's
/// width is fitted to the page width when the window is resized; the height grows
/// on its own, so content can be taller than the window without manual calculations.
/// </summary>
internal abstract class ControlPanelPage : Panel
{
    private readonly FlowLayoutPanel _stack;

    protected ControlPanelPage(ControlPanelForm owner)
    {
        Owner = owner;
        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = AppTheme.Background;
        ForeColor = AppTheme.Foreground;
        Font = AppTheme.BaseFont;
        Padding = new Padding(Owner.Scale(Metrics.PagePaddingX), Owner.Scale(Metrics.PagePaddingY), Owner.Scale(Metrics.PagePaddingX), Owner.Scale(Metrics.PagePaddingY));

        _stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = AppTheme.Background,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        Controls.Add(_stack);
        _stack.SizeChanged += (_, _) => ResizeSections();
    }

    internal ControlPanelForm Owner { get; }

    /// <summary>Re-reads the state without touching the per-action status lines.</summary>
    internal abstract void RefreshState();

    /// <summary>
    /// The page title and, under it, one line saying what the page is for.
    ///
    /// The subtitle used to restate what the cards below already said, and it was
    /// dropped for that reason. It is back because eight pages with nothing but a bare
    /// title read as a list of labels: the line is now the one sentence a page cannot
    /// put anywhere else, and it stays short enough to be read at a glance.
    /// </summary>
    protected void BuildHeader(string title, string? subtitle = null)
    {
        var titleHeight = AppTheme.TitleFont.Height;
        var subtitleHeight = subtitle is null ? 0 : AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space4);
        var header = new Panel
        {
            Height = titleHeight + subtitleHeight + Owner.Scale(Metrics.Space2),
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.HeaderGap))
        };
        header.Controls.Add(new Label
        {
            Text = title,
            Font = AppTheme.TitleFont,
            AutoSize = true,
            ForeColor = AppTheme.Foreground,
            Location = Point.Empty,
            Margin = Padding.Empty
        });

        if (subtitle is not null)
        {
            var subtitleLabel = new Label
            {
                Text = subtitle,
                Font = AppTheme.LegendFont,
                ForeColor = AppTheme.Muted,
                BackColor = AppTheme.Background,
                AutoSize = false,
                Height = AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space4),
                Location = new Point(0, titleHeight),
                AutoEllipsis = true,
                Margin = Padding.Empty
            };
            header.Controls.Add(subtitleLabel);
            header.Resize += (_, _) =>
                subtitleLabel.Width = Math.Max(Owner.Scale(Metrics.MinDescriptionWidth), header.ClientSize.Width - Owner.Scale(Metrics.Space4));
        }

        AddToStack(header);
    }

    protected FlowLayoutPanel CreateSection(string title, string? description = null, PanelIcon? icon = null)
        => CreateSection(title, description, out _, icon);

    /// <summary>
    /// A card without a title row, for content that explains itself - the overview strips.
    /// It shares the border, padding and background with a section, so the two cannot drift apart.
    /// </summary>
    protected FlowLayoutPanel CreateCard()
    {
        var card = CreateCardContainer();
        AddToStack(card);
        FitChildren(card);
        return card;
    }

    private FlowLayoutPanel CreateCardContainer()
    {
        // Flat card: a background slightly lighter than the page and a one-pixel border.
        // No rounded corners and no shadows - the same language as G-Helper.
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.SectionGap)),
            Padding = new Padding(Owner.Scale(Metrics.CardPaddingX), Owner.Scale(Metrics.CardPaddingY), Owner.Scale(Metrics.CardPaddingX), Owner.Scale(Metrics.CardPaddingY))
        };
        card.Paint += (_, paint) =>
        {
            using var pen = new Pen(AppTheme.CardBorder);
            paint.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        // Children created with the page background must blend with the card's
        // background inside the card, otherwise dark rectangles appear around the captions.
        card.ControlAdded += (_, added) =>
        {
            if (added.Control is { } child)
                MatchCardBackground(child);
        };
        card.SizeChanged += (_, _) => FitChildren(card);
        return card;
    }

    /// <summary>
    /// A section card. A live value (charge, frequency, temperature) can stand
    /// to the right of the title: in G-Helper this is the main sign
    /// that the window shows state, not only settings.
    ///
    /// <paramref name="icon"/> is drawn in front of the title; it is a vector, so it does
    /// not depend on an icon font being installed.
    /// </summary>
    protected FlowLayoutPanel CreateSection(string title, string? description, out Label status, PanelIcon? icon = null)
    {
        var section = CreateCardContainer();
        AddToStack(section);
        AddSectionHeader(section, title, description, out status, icon);
        // The section width is known only after AddToStack: until then
        // the description's MaximumSize stays at its design-time value, and long text overflowed
        // past the right edge on a single line.
        FitChildren(section);
        return section;
    }

    /// <summary>
    /// Appends a titled group to a card that already exists. Pages with several groups
    /// of settings keep them in one card, separated by a rule: in a window this small a
    /// border, a padding and a second title row cost more height than the grouping is worth.
    /// </summary>
    protected void AddSectionHeader(
        FlowLayoutPanel card, string title, string? description, out Label status, PanelIcon? icon = null)
    {
        // The title and the value stand on one line: the caption on the left, the value
        // at the right edge. The layout is manual, not table-based: the AutoSize column
        // of TableLayoutPanel did not re-measure after the value text changed,
        // and "Weak · 1 min" was clipped at the card edge.
        var headerHeight = Math.Max(AppTheme.BoldFont.Height, AppTheme.LegendFont.Height) + Owner.Scale(Metrics.Space2);
        var header = new Panel
        {
            AutoSize = false,
            Height = headerHeight,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
        };

        PanelIconView? iconView = null;
        if (icon is { } headerIcon)
        {
            iconView = new PanelIconView(headerIcon)
            {
                AutoSize = false,
                Size = new Size(Owner.Scale(Metrics.IconInline), Owner.Scale(Metrics.IconInline)),
                ForeColor = AppTheme.Muted,
                BackColor = AppTheme.Card,
                Margin = Padding.Empty
            };
            header.Controls.Add(iconView);
        }

        var titleLabel = new Label
        {
            Text = title,
            Font = AppTheme.BoldFont,
            AutoSize = true,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        header.Controls.Add(titleLabel);

        // The value fades in when it changes: it is refreshed by a sensor poll the
        // person did not ask for, and a hard swap is easy to miss.
        var statusLabel = new FadingLabel
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            AutoSize = false,
            Height = AppTheme.LegendFont.Height,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            TextAlign = ContentAlignment.MiddleRight,
            AutoEllipsis = true,
            Margin = Padding.Empty
        };
        header.Controls.Add(statusLabel);
        status = statusLabel;

        void LayoutHeader()
        {
            var gap = Owner.Scale(Metrics.Space12);
            var left = 0;
            if (iconView is not null)
            {
                iconView.SetBounds(0, Math.Max(0, (header.Height - iconView.Height) / 2), iconView.Width, iconView.Height);
                left = iconView.Width + Owner.Scale(Metrics.IconGap);
            }

            titleLabel.Location = new Point(left, Math.Max(0, (header.Height - titleLabel.Height) / 2));
            var available = Math.Max(Owner.Scale(Metrics.MinLabelWidth), header.Width - titleLabel.Right - gap);
            var preferred = TextRenderer.MeasureText(statusLabel.Text, statusLabel.Font).Width;
            var width = Math.Min(preferred, available);
            statusLabel.SetBounds(
                header.Width - width,
                Math.Max(0, (header.Height - statusLabel.Height) / 2),
                width,
                statusLabel.Height);
        }

        header.Resize += (_, _) => LayoutHeader();
        statusLabel.TextChanged += (_, _) => LayoutHeader();
        LayoutHeader();

        card.Controls.Add(header);
        if (description is not null)
            card.Controls.Add(CreateDescription(description));
        FitChildren(card);
    }

    private static void MatchCardBackground(Control control)
    {
        if (control.BackColor == AppTheme.Background)
            control.BackColor = AppTheme.Card;
        foreach (Control child in control.Controls)
            MatchCardBackground(child);
    }

    /// <summary>
    /// The action status line: a fixed height so that the appearance of text
    /// does not shift the elements below it.
    /// </summary>
    protected Label CreateStatusLabel() => new StatusLine
    {
        AutoSize = false,
        Height = LineHeight(AppTheme.LegendFont),
        ForeColor = AppTheme.Muted,
        BackColor = AppTheme.Background,
        Font = AppTheme.LegendFont,
        Visible = false,
        Margin = new Padding(0, Owner.Scale(Metrics.Space1), 0, 0)
    };

    protected static void SetStatus(Label label, string? text, Color? color = null)
    {
        if (label is StatusLine line)
        {
            line.Show(text, color);
            return;
        }

        // An empty status line takes no space: in flat cards
        // a permanent empty gap at the end would look like a hole. The appearance of text
        // pushes the card down without covering anything - below it is empty.
        label.Text = text ?? string.Empty;
        label.Visible = !string.IsNullOrEmpty(label.Text);
        label.ForeColor = color ?? AppTheme.Muted;
    }

    /// <summary>
    /// A command is on its way: the privileged task may need several seconds to
    /// start, so the line says that something is still happening.
    /// </summary>
    protected static void SetBusy(Label label, string text)
    {
        if (label is StatusLine line)
            line.ShowBusy(text);
        else
            SetStatus(label, text);
    }

    /// <summary>
    /// The one outcome that may disappear on its own: it has been read by the time
    /// the controls refresh, and a permanent "Applied" under every section is noise.
    /// </summary>
    protected static void SetApplied(Label label)
    {
        var text = L.T("Применено", "Applied", "已应用");
        if (label is StatusLine line)
            line.ShowTransient(text, AppTheme.Accent);
        else
            SetStatus(label, text, AppTheme.Accent);
    }

    /// <summary>The height of one line of text in the given font plus a small margin.</summary>
    protected int LineHeight(Font font) => font.Height + Owner.Scale(Metrics.Space4);

    protected Label CreateDescription(string text) => new()
    {
        Text = text,
        Font = AppTheme.LegendFont,
        // The height is computed from the actual wrapping in FitChildren: GDI
        // measures the line with WordBreak, and Chinese text wraps by characters,
        // not by spaces. Label's MaximumSize is not enough for this.
        AutoSize = false,
        Height = AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space4),
        ForeColor = AppTheme.Muted,
        BackColor = AppTheme.Background,
        Tag = DescriptionTag,
        Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space6))
    };

    protected static FlowLayoutPanel CreateRow() => new()
    {
        FlowDirection = FlowDirection.LeftToRight,
        WrapContents = true,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = AppTheme.Card,
        Margin = new Padding(0, 0, 0, 0),
        Padding = Padding.Empty
    };

    /// <summary>
    /// A toggle button: a native RadioButton, but custom-painted -
    /// the selected state is shown by a muted border and a faint gradient.
    /// The behavior (Tab, space, screen reader, disabled state) stays system-provided.
    /// The size comes from the group it is added to: see <see cref="CreateChoiceGroup"/>.
    /// </summary>
    protected RadioButton CreateChoice(string text, Color? tint = null, string? subText = null, PanelIcon? icon = null)
    {
        var button = new FlatChoiceButton
        {
            AutoSize = false,
            Size = new Size(Owner.Scale(Metrics.ChoiceDefaultWidth), Owner.Scale(Metrics.RowHeight)),
            Text = text,
            SubText = subText,
            TintColor = tint,
            Icon = icon,
            Margin = Padding.Empty
        };
        return button;
    }

    /// <summary>
    /// A row of choices that fills the card: every option gets an equal share of the width.
    /// Fixed-width buttons used to wrap into 3+1 as soon as the window was narrower than the
    /// design size or the display scale went up, and they left the right half of the card empty.
    /// The buttons stay in one container, so they remain one radio group.
    /// </summary>
    protected TableLayoutPanel CreateChoiceGroup(IReadOnlyList<RadioButton> buttons, int height = 36, int maxButtonWidth = 168)
    {
        var gap = Owner.Scale(Metrics.ChoiceGap);
        var group = new TableLayoutPanel
        {
            ColumnCount = buttons.Count,
            RowCount = 1,
            AutoSize = false,
            Height = Owner.Scale(height),
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space8)),
            Padding = Padding.Empty
        };
        group.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        for (var index = 0; index < buttons.Count; index++)
        {
            group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / buttons.Count));
            var button = buttons[index];
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(0, 0, index == buttons.Count - 1 ? 0 : gap, 0);
            group.Controls.Add(button, index, 0);
        }

        // On a maximized window the same percentages would stretch every option to a
        // third of the screen; the cap keeps them at a readable size. The height must be
        // int.MaxValue rather than 0: 0 is taken as a real maximum and collapses the group.
        group.MaximumSize = new Size(
            Owner.Scale(maxButtonWidth) * buttons.Count + gap * (buttons.Count - 1), int.MaxValue);
        return group;
    }

    /// <summary>
    /// The same group behind a caption, for rows that belong to a scale: the caption keeps a
    /// fixed column so that several rows line up, the options share the rest. The optional
    /// icon stands in front of the caption, which is what tells two such rows apart when
    /// their captions are both a single word.
    ///
    /// The default column is wide enough for the longest caption the panel has (the
    /// touchpad rows), so that rows on different pages line up with each other as well.
    /// A narrower per-page value made the same kind of row start at two different x
    /// positions depending on which page it was on.
    /// </summary>
    protected TableLayoutPanel CreateLabeledChoiceGroup(
        string caption, IReadOnlyList<RadioButton> buttons, int labelWidth = 132, int height = 36, PanelIcon? icon = null)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = false,
            Height = Owner.Scale(height),
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space8)),
            Padding = Padding.Empty
        };
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Owner.Scale(labelWidth)));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var iconSize = Owner.Scale(Metrics.IconInline);
        var captionHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            Padding = new Padding(icon is null ? 0 : iconSize + Owner.Scale(Metrics.IconGap), 0, 0, 0)
        };
        captionHost.Controls.Add(new Label
        {
            Text = caption,
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = Padding.Empty
        });
        if (icon is { } captionIcon)
            captionHost.Controls.Add(new PanelIconView(captionIcon)
            {
                Size = new Size(iconSize, iconSize),
                Location = new Point(0, Math.Max(0, (Owner.Scale(height) - iconSize) / 2)),
                ForeColor = AppTheme.Muted,
                BackColor = AppTheme.Card,
                Margin = Padding.Empty
            });
        row.Controls.Add(captionHost, 0, 0);

        var group = CreateChoiceGroup(buttons, height, maxButtonWidth: 120);
        group.Dock = DockStyle.Fill;
        group.Margin = Padding.Empty;
        row.Controls.Add(group, 1, 0);
        return row;
    }

    protected Button CreateActionButton(
        string text, int width = 180, int height = 36, Color? tint = null, PanelIcon? icon = null)
    {
        var button = new FlatActionButton
        {
            Text = text,
            AutoSize = false,
            Size = new Size(Owner.Scale(width), Owner.Scale(height)),
            TintColor = tint,
            Icon = icon,
            Margin = new Padding(0, 0, Owner.Scale(Metrics.ActionButtonGap), 0)
        };
        return button;
    }

    /// <summary>
    /// An on/off setting: a switch rather than a check box, see <see cref="FlatSwitch"/>.
    /// The row spans the card, so the track ends at the right edge; the width set here is
    /// only what the label needs before the first layout pass.
    /// </summary>
    protected CheckBox CreateSwitch(string text, PanelIcon? icon = null)
    {
        var control = new FlatSwitch
        {
            Text = text,
            Icon = icon,
            AutoSize = false,
            Height = Math.Max(LineHeight(AppTheme.BaseFont), Owner.Scale(Metrics.SwitchRowHeight)),
            Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, Owner.Scale(Metrics.Space2))
        };
        control.Width = control.GetPreferredSize(Size.Empty).Width;
        return control;
    }

    protected CheckBox CreateCheckBox(string text, PanelIcon? icon = null)
    {
        var check = new FlatCheckBox
        {
            Text = text,
            Icon = icon,
            AutoSize = false,
            Height = LineHeight(AppTheme.BaseFont),
            Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, Owner.Scale(Metrics.Space2))
        };
        check.Width = check.GetPreferredSize(Size.Empty).Width;
        return check;
    }

    /// <summary>A subtle divider line inside the page.</summary>
    protected Panel CreateRule() => new()
    {
        Height = 1,
        BackColor = AppTheme.Separator,
        Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, Owner.Scale(Metrics.Space6))
    };

    /// <summary>
    /// A hairline between two rows of the same group. <see cref="CreateRule"/> separates
    /// groups and carries the margin of a section break; this one is the lighter line
    /// that keeps a column of switches from reading as one block, so its margins are
    /// the row spacing rather than a gap.
    /// </summary>
    protected Panel CreateSwitchRule() => new()
    {
        Height = 1,
        BackColor = AppTheme.Separator,
        Margin = new Padding(0, Owner.Scale(Metrics.Space1), 0, Owner.Scale(Metrics.Space3))
    };

    /// <summary>A conclusion line with a coloured bar; see <see cref="InfoRow"/>.</summary>
    protected InfoRow CreateInfoRow(Color barColor) => new()
    {
        BarColor = barColor,
        Margin = new Padding(0, Owner.Scale(Metrics.Space4), 0, Owner.Scale(Metrics.Space4))
    };

    protected void AddToStack(Control control)
    {
        var target = Math.Max(Owner.Scale(Metrics.MinStackWidth), _stack.ClientSize.Width - control.Margin.Horizontal);
        FitStackChild(control, target);
        _stack.Controls.Add(control);
        ResizeSections();
    }

    /// <summary>
    /// FlowLayoutPanel's AutoSize chooses the width from the content by itself, so
    /// writing only Width is not enough: a card with short text would shrink.
    /// MinimumSize and MaximumSize with the same width pin it, leaving
    /// the height automatic.
    /// </summary>
    private static void FitStackChild(Control control, int width)
    {
        if (control is FlowLayoutPanel { WrapContents: false } container)
        {
            var bounds = new Size(width, 0);
            if (container.MinimumSize != bounds)
            {
                container.MinimumSize = bounds;
                container.MaximumSize = bounds;
            }
        }

        if (control.Width != width)
            control.Width = width;
    }

    private void ResizeSections()
    {
        var width = _stack.ClientSize.Width;
        if (width <= 0)
            return;

        foreach (Control control in _stack.Controls)
            FitStackChild(control, Math.Max(Owner.Scale(Metrics.MinStackWidth), width - control.Margin.Horizontal));
    }

    /// <summary>
    /// Stretches the container's children to its width and recomputes the height
    /// of the descriptions from the actual wrapping.
    /// </summary>
    protected void FitChildren(Control container)
    {
        // The width is computed without the card's inner padding: ClientSize
        // includes it, and the children drifted into the padding, pressed against the border.
        var width = container.ClientSize.Width - container.Padding.Horizontal;
        if (width <= 0)
            return;

        foreach (Control child in container.Controls)
        {
            if (child is Label label && ReferenceEquals(label.Tag, DescriptionTag))
            {
                var target = Math.Max(Owner.Scale(Metrics.MinDescriptionWidth), width - label.Margin.Horizontal);
                label.Width = target;
                var measured = TextRenderer.MeasureText(
                    label.Text, label.Font, new Size(target, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left);
                var height = measured.Height + Owner.Scale(Metrics.Space2);
                if (label.Height != height)
                    label.Height = height;
                continue;
            }

            // Buttons, check boxes and numeric fields have a size of their own:
            // stretching them to the card width would make the whole row clickable.
            // FlatSwitch is the exception among the check boxes: its row spans the card
            // so that the track can sit at the right edge.
            if (child is not FlatSwitch && child is ButtonBase or NumericUpDown)
                continue;

            var widthTarget = Math.Max(Owner.Scale(Metrics.MinChildWidth), width - child.Margin.Horizontal);
            if (child.Width != widthTarget)
                child.Width = widthTarget;
        }
    }

    private static readonly object DescriptionTag = new();

    // ---- Captions shared by several pages ------------------------------------

    protected static string ModeName(BatteryProtectionMode? mode) => mode switch
    {
        BatteryProtectionMode.Disabled => L.T("Отключено", "Off", "关闭"),
        BatteryProtectionMode.Home => L.T("Дом", "Home", "居家"),
        BatteryProtectionMode.Office => L.T("Офис", "Office", "办公"),
        BatteryProtectionMode.Travel => L.T("Путешествия", "Travel", "出行"),
        _ => L.T("неизвестно", "unknown", "未读取到")
    };

    protected static string BacklightName(KeyboardBacklightLevel? level) => level switch
    {
        KeyboardBacklightLevel.Off => L.T("выкл.", "off", "关"),
        KeyboardBacklightLevel.Low => L.T("слабая", "weak", "弱"),
        KeyboardBacklightLevel.High => L.T("сильная", "strong", "强"),
        _ => "—"
    };

    protected static string TimeoutName(ushort seconds) => seconds switch
    {
        0 => L.T("не выключать", "never", "常亮"),
        15 => L.T("15 секунд", "15 seconds", "15 秒"),
        30 => L.T("30 секунд", "30 seconds", "30 秒"),
        60 => L.T("1 минута", "1 minute", "1 分钟"),
        300 => L.T("5 минут", "5 minutes", "5 分钟"),
        _ => $"{seconds} " + L.T("секунд", "seconds", "秒")
    };

    /// <summary>The power word: the same in the overview and on the battery page.</summary>
    protected static string PowerWord(PowerStatus status)
    {
        if (status.BatteryChargeStatus.HasFlag(BatteryChargeStatus.Charging))
            return L.T("заряжается", "charging", "充电中");
        if (status.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery))
            return L.T("нет батареи", "no battery", "无电池");
        return status.PowerLineStatus == PowerLineStatus.Online
            ? L.T("от сети", "on AC power", "已接通电源")
            : L.T("разряд", "on battery", "放电");
    }

    /// <summary>
    /// Temperature and RPM in a single line for the right edge of the header.
    /// null - there is no snapshot or it is stale: past values must not be
    /// substituted here, the window would then show data of unknown age.
    /// </summary>
    protected static string? SensorSummary(DeviceState state)
    {
        if (!state.HasHardwareState)
            return null;

        var parts = new List<string>(2);
        if (state.CpuTemperature is { } cpu)
            parts.Add($"CPU {cpu} °C");
        if (state.Fan1Rpm is { } first && state.Fan2Rpm is { } second)
        {
            parts.Add(L.T("вентиляторы ", "fans ", "风扇 ")
                + $"{first}/{second}"
                + L.T(" об/мин", " RPM", " 转/分"));
        }
        else if ((state.Fan1Rpm ?? state.Fan2Rpm) is { } fan)
        {
            parts.Add(L.T("вентилятор ", "fan ", "风扇 ")
                + fan.ToString()
                + L.T(" об/мин", " RPM", " 转/分"));
        }
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>The marker shown instead of a value when the sensors have not been polled for a long time.</summary>
    protected static string SensorsStale => L.T(
        "датчики не обновлялись",
        "sensors not refreshed",
        "传感器未刷新");

    /// <summary>The single outcome text for the section's status line.</summary>
    protected static string DescribeOutcome(HardwareApplyOutcome outcome, string? error) => outcome switch
    {
        HardwareApplyOutcome.Declined => L.T(
            "Отменено (нужны права администратора).",
            "Cancelled (administrator rights are required).",
            "已取消（需要管理员权限）。"),
        HardwareApplyOutcome.Busy => error ?? L.T(
            "Другая настройка ещё применяется.",
            "Another setting is still being applied.",
            "另一项设置正在应用。"),
        _ => L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + (error ?? string.Empty)
    };
}
