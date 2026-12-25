namespace HonorMagicBookHelper;

/// <summary>
/// Common foundation for the control panel pages: header, vertical flow of
/// sections and the shared elements (toggle buttons, status line).
///
/// Sections are stacked by a <see cref="VerticalStack"/> from top to bottom. Each
/// section is as wide as the page, the stack takes its height from them, and content
/// taller than the window scrolls instead of being cut off.
/// </summary>
internal abstract class ControlPanelPage : Panel
{
    private readonly VerticalStack _stack;

    protected ControlPanelPage(ControlPanelForm owner)
    {
        Owner = owner;
        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = AppTheme.Background;
        ForeColor = AppTheme.Foreground;
        Font = AppTheme.BaseFont;
        // The right gutter is held free while the page does not scroll: the scroll bar, when
        // it appears, takes exactly this width from the client area, and the padding gives it
        // back, so the cards do not change width when a page starts or stops scrolling.
        Padding = new Padding(
            Owner.Scale(Metrics.PagePaddingX),
            Owner.Scale(Metrics.PagePaddingY),
            Owner.Scale(Metrics.PagePaddingX) + Owner.Scale(Metrics.ScrollBarGutter),
            Owner.Scale(Metrics.PagePaddingY));

        _stack = new VerticalStack
        {
            Dock = DockStyle.Top,
            BackColor = AppTheme.Background,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            MinimumChildWidth = Metrics.MinStackWidth
        };
        Controls.Add(_stack);
        if (!Owner.IsDocked)
            Owner.AttachFloatingDrag(this);
    }

    internal ControlPanelForm Owner { get; }

    private bool _adjustingGutter;

    /// <summary>
    /// Keeps the content width constant whether the page scrolls or not: while the scroll
    /// bar is hidden its width is part of the padding, and when it appears the padding gives
    /// that width back. Without this, switching between a short and a long page moved the
    /// right edge of every card by the width of the bar.
    /// </summary>
    protected override void OnLayout(LayoutEventArgs eventArgs)
    {
        base.OnLayout(eventArgs);
        AdjustScrollBarGutter();
    }

    protected override void OnHandleCreated(EventArgs eventArgs)
    {
        base.OnHandleCreated(eventArgs);
        AdjustScrollBarGutter();
    }

    private void AdjustScrollBarGutter()
    {
        if (_adjustingGutter)
            return;

        var target = VerticalScroll.Visible
            ? Padding.Left
            : Padding.Left + Owner.Scale(Metrics.ScrollBarGutter);
        if (Padding.Right == target)
            return;

        _adjustingGutter = true;
        try
        {
            Padding = new Padding(Padding.Left, Padding.Top, target, Padding.Bottom);
        }
        finally
        {
            _adjustingGutter = false;
        }
    }

    /// <summary>Re-reads the state without touching the per-action status lines.</summary>
    internal abstract void RefreshState();

    /// <summary>
    /// The page title and, when a caller passes one, a line under it.
    ///
    /// The subtitle was dropped in 2.18.2: it restated what the cards below already said,
    /// and every page opening with that sentence read as a list of labels. No page passes
    /// one today; the parameter stays so a page can explain itself where the title cannot.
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

        if (!Owner.IsDocked)
            Owner.AttachFloatingDrag(header, allowTopResize: false);

        AddToStack(header);
    }

    protected Card CreateSection(string title, string? description = null, PanelIcon? icon = null)
        => CreateSection(title, description, out _, icon);

    /// <summary>
    /// A card without a title row, for content that explains itself - the overview tiles.
    /// It shares the border, padding and background with a section, so the two cannot drift apart.
    /// </summary>
    protected Card CreateCard()
    {
        var card = CreateCardContainer();
        AddToStack(card);
        FitChildren(card);
        return card;
    }

    /// <summary>
    /// The card of the control panel. The surface, the border, the inset and the rule for
    /// fitting children live in <see cref="Card"/>, which the driver window uses as well;
    /// this only supplies the panel's own padding.
    /// </summary>
    private Card CreateCardContainer()
    {
        var card = new Card(Owner.Scale(Metrics.CardPaddingX), Owner.Scale(Metrics.CardPaddingY));
        card.Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.SectionGap));
        return card;
    }

    /// <summary>
    /// A section card. A live value (charge, frequency, temperature) can stand
    /// to the right of the title so the window shows live state, not only settings.
    ///
    /// <paramref name="icon"/> is drawn in front of the title; it is a vector, so it does
    /// not depend on an icon font being installed.
    /// </summary>
    protected Card CreateSection(string title, string? description, out Label status, PanelIcon? icon = null)
        => CreateSection(title, description, out status, out _, icon);

    /// <summary>
    /// The same card with a link in its title row. A status line reports what a control
    /// cannot show; a link is for the one case where the status is also something to do -
    /// the overview card offers to bind the background task when that is the reason its
    /// readings are missing. The link and the status share one place, so a caller shows one
    /// of them at a time.
    /// </summary>
    protected Card CreateSection(
        string title, string? description, out Label status, out FlatActionButton link, PanelIcon? icon = null)
    {
        var section = CreateCardContainer();
        AddToStack(section);
        AddSectionHeader(section, title, description, out status, out link, icon);
        // The section width is known only after AddToStack: until then
        // the description's MaximumSize stays at its design-time value, and long text overflowed
        // past the right edge on a single line.
        FitChildren(section);
        return section;
    }

    /// <summary>
    /// The title row of a card that was created elsewhere: the icon, the title and a live
    /// value at the right. A card made by <see cref="CreateSection"/> gets one from there;
    /// this is for a card that holds several groups of settings and takes its title from
    /// the first of them. Such a card separates the groups by a rule rather than by a
    /// second border, a padding and a second title row, all of which cost height in a
    /// window this small. The groups below the title are labelled by
    /// <see cref="CreateGroupCaption"/>.
    /// </summary>
    protected void AddSectionHeader(
        Card card, string title, string? description, out Label status, PanelIcon? icon = null)
        => AddSectionHeader(card, title, description, out status, out _, icon);

    private void AddSectionHeader(
        Card card, string title, string? description, out Label status, out FlatActionButton link, PanelIcon? icon)
    {
        // The title and the value stand on one line: the caption on the left, the value
        // at the right edge. The layout is manual, not table-based: the AutoSize column
        // of TableLayoutPanel did not re-measure after the value text changed,
        // and "Weak · 1 min" was clipped at the card edge.
        var headerHeight = Math.Max(AppTheme.SectionFont.Height, AppTheme.LegendFont.Height) + Owner.Scale(Metrics.Space2);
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
            Font = AppTheme.SectionFont,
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

        // Created for every header and hidden until asked for: an invisible child gets no
        // window handle, so a card that never shows it costs one object and nothing else.
        var linkButton = new FlatActionButton
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            Variant = ActionButtonVariant.Link,
            AutoSize = false,
            Height = AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space2),
            BackColor = AppTheme.Card,
            // Left, not right: the width is the measured text, and a clipped one has to
            // lose its end to the ellipsis rather than both ends.
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = Padding.Empty,
            Visible = false,
            Margin = Padding.Empty
        };
        header.Controls.Add(linkButton);
        link = linkButton;

        void LayoutHeader()
        {
            var gap = Owner.Scale(Metrics.Space12);
            var left = 0;
            if (iconView is not null)
            {
                iconView.SetBounds(0, Math.Max(0, (header.Height - iconView.Height) / 2), iconView.Width, iconView.Height);
                left = Owner.Scale(Metrics.CardTextLeft);
            }

            titleLabel.Location = new Point(left, Math.Max(0, (header.Height - titleLabel.Height) / 2));
            var available = Math.Max(Owner.Scale(Metrics.MinLabelWidth), header.Width - titleLabel.Right - gap);
            LayoutRight(statusLabel, available);
            LayoutRight(linkButton, available);
        }

        void LayoutRight(Control control, int available)
        {
            var preferred = TextRenderer.MeasureText(control.Text, control.Font).Width;
            var width = Math.Min(preferred, available);
            control.SetBounds(
                header.Width - width,
                Math.Max(0, (header.Height - control.Height) / 2),
                width,
                control.Height);
        }

        header.Resize += (_, _) => LayoutHeader();
        statusLabel.TextChanged += (_, _) => LayoutHeader();
        linkButton.TextChanged += (_, _) => LayoutHeader();
        LayoutHeader();

        card.Controls.Add(header);
        if (description is not null)
            card.Controls.Add(CreateDescription(description));
        FitChildren(card);
    }

    /// <summary>
    /// A section card whose primary action sits on the right side of the header (alongside
    /// the title and optional description) instead of taking a separate row below the card.
    /// </summary>
    protected Card CreateSectionWithAction(
        string title, string? description, Button action, PanelIcon? icon = null, int bottomMargin = 0)
        => CreateSectionWithAction(title, description, action, out _, icon, bottomMargin);

    protected Card CreateSectionWithAction(
        string title, string? description, Button action, out Label? descriptionLabel, PanelIcon? icon = null, int bottomMargin = 0)
    {
        var section = CreateCardContainer();
        AddToStack(section);

        action.Margin = Padding.Empty;
        var titleLineHeight = Math.Max(AppTheme.SectionFont.Height, AppTheme.LegendFont.Height) + Owner.Scale(Metrics.Space2);
        var header = new Panel
        {
            AutoSize = false,
            Height = Math.Max(titleLineHeight, action.Height),
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, bottomMargin)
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
            Font = AppTheme.SectionFont,
            AutoSize = false,
            Height = titleLineHeight,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        header.Controls.Add(titleLabel);

        Label? descLabel = null;
        if (description is not null)
        {
            descLabel = new Label
            {
                Text = description,
                Font = AppTheme.LegendFont,
                AutoSize = false,
                Height = AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space4),
                ForeColor = AppTheme.Muted,
                BackColor = AppTheme.Card,
                Margin = Padding.Empty
            };
            header.Controls.Add(descLabel);
        }
        descriptionLabel = descLabel;

        header.Controls.Add(action);

        void LayoutHeader()
        {
            var gap = Owner.Scale(Metrics.Space12);
            var leftWidth = Math.Max(Owner.Scale(Metrics.MinDescriptionWidth), header.ClientSize.Width - action.Width - gap);
            var titleLeft = iconView is not null ? Owner.Scale(Metrics.CardTextLeft) : 0;
            var titleWidth = Math.Max(Owner.Scale(Metrics.MinLabelWidth), leftWidth - titleLeft);

            int targetHeight;
            if (descLabel is null)
            {
                targetHeight = Math.Max(titleLineHeight, action.Height);
                if (iconView is not null)
                    iconView.SetBounds(0, Math.Max(0, (targetHeight - iconView.Height) / 2), iconView.Width, iconView.Height);
                titleLabel.SetBounds(titleLeft, Math.Max(0, (targetHeight - titleLabel.Height) / 2), titleWidth, titleLabel.Height);
            }
            else
            {
                if (iconView is not null)
                    iconView.SetBounds(0, Math.Max(0, (titleLineHeight - iconView.Height) / 2), iconView.Width, iconView.Height);
                titleLabel.SetBounds(titleLeft, 0, titleWidth, titleLineHeight);

                var descSize = TextRenderer.MeasureText(
                    descLabel.Text,
                    descLabel.Font,
                    new Size(leftWidth, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left);
                var descHeight = Math.Max(descLabel.Font.Height, descSize.Height) + Owner.Scale(Metrics.Space4);
                descLabel.SetBounds(0, titleLineHeight + Owner.Scale(Metrics.Space4), leftWidth, descHeight);
                targetHeight = Math.Max(descLabel.Bottom, action.Height);
            }

            action.SetBounds(
                Math.Max(0, header.ClientSize.Width - action.Width),
                Math.Max(0, (targetHeight - action.Height) / 2),
                action.Width,
                action.Height);

            if (header.Height != targetHeight)
                header.Height = targetHeight;
        }

        header.Resize += (_, _) => LayoutHeader();
        header.HandleCreated += (_, _) => LayoutHeader();

        section.Controls.Add(header);
        FitChildren(section);
        LayoutHeader();
        return section;
    }

    /// <summary>
    /// A group caption with an action button aligned to its right edge on the same line,
    /// avoiding a separate button row when a sub-group has a single action.
    /// </summary>
    protected Panel CreateGroupCaptionWithAction(string text, Button action)
    {
        var caption = CreateGroupCaption(text);
        caption.Margin = Padding.Empty;
        caption.AutoEllipsis = true;
        action.Margin = Padding.Empty;

        var rowHeight = Math.Max(caption.Height, action.Height);
        var row = new Panel
        {
            AutoSize = false,
            Height = rowHeight,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
        };
        row.Controls.Add(caption);
        row.Controls.Add(action);

        void LayoutRow()
        {
            var gap = Owner.Scale(Metrics.Space12);
            var leftWidth = Math.Max(Owner.Scale(Metrics.MinLabelWidth), row.ClientSize.Width - action.Width - gap);
            caption.SetBounds(0, Math.Max(0, (row.Height - caption.Height) / 2), leftWidth, caption.Height);
            action.SetBounds(
                Math.Max(0, row.ClientSize.Width - action.Width),
                Math.Max(0, (row.Height - action.Height) / 2),
                action.Width,
                action.Height);
        }

        row.Resize += (_, _) => LayoutRow();
        row.HandleCreated += (_, _) => LayoutRow();
        LayoutRow();
        return row;
    }

    /// <summary>
    /// The caption of a group inside a card: smaller and quieter than the card title, and
    /// without an icon. A card title says what the card is; a caption only tells the rows
    /// below it apart, and drawn as a title with an icon it read as a second card. The
    /// display page had been using this style for its colour groups; keyboard and touchpad
    /// used the title style, so the same kind of heading had two looks.
    /// </summary>
    protected Label CreateGroupCaption(string text) => new()
    {
        Text = text,
        Font = AppTheme.LegendBoldFont,
        ForeColor = AppTheme.Muted,
        BackColor = AppTheme.Card,
        AutoSize = false,
        Height = LineHeight(AppTheme.LegendBoldFont),
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
    };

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
        Tag = Card.DescriptionTag,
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
    /// The two hour steppers of a schedule with their captions: "turn on at" and "turn off at".
    ///
    /// The row used to be a FlowLayoutPanel that sat at the left edge and left the rest of
    /// the card empty, and its steppers did not line up with the controls below. It is a grid
    /// of four columns - caption, stepper, caption, stepper - so that the first stepper
    /// starts where a choice group below it starts and the second one ends at the right edge
    /// of the card. A fixed caption column was tried first and dropped: the Russian captions
    /// need more width than the card has at its narrowest.
    ///
    /// Disable the grid, not the steppers: the captions and the icons then go quiet together
    /// with the controls.
    /// </summary>
    protected TableLayoutPanel CreateScheduleTimeRow(out HourStepper onHour, out HourStepper offHour)
    {
        var stepperWidth = Owner.Scale(Metrics.HourStepperWidth);
        var rowHeight = Owner.Scale(Metrics.HourStepperHeight);
        var grid = new TableLayoutPanel
        {
            ColumnCount = 4,
            RowCount = 1,
            AutoSize = false,
            Height = rowHeight,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4)),
            Padding = Padding.Empty
        };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, stepperWidth));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, stepperWidth));

        var turnOnCaption = L.T("Включать в", "Turn on at", "开启时间");
        var turnOffCaption = L.T("Выключать в", "Turn off at", "关闭时间");
        onHour = CreateHourStepper();
        onHour.Caption = turnOnCaption;
        offHour = CreateHourStepper();
        offHour.Caption = turnOffCaption;
        grid.Controls.Add(CreateTimeCaption(PanelIcon.Sun, turnOnCaption, 0), 0, 0);
        grid.Controls.Add(onHour, 1, 0);
        grid.Controls.Add(
            CreateTimeCaption(PanelIcon.Moon, turnOffCaption, Owner.Scale(Metrics.Space8)),
            2,
            0);
        grid.Controls.Add(offHour, 3, 0);
        return grid;
    }

    /// <summary>
    /// Adds a captioned row of choices under the times of a schedule row. The options start
    /// where the first stepper starts and end where the second one ends.
    /// </summary>
    protected void AddScheduleChoiceRow(TableLayoutPanel times, string caption, IReadOnlyList<RadioButton> buttons)
    {
        var gap = Owner.Scale(Metrics.Space4);
        var rowHeight = Owner.Scale(Metrics.RowHeight);
        // Three rows: the times, an empty row of the gap, the choices. The count is set
        // before the styles on purpose - adding a style beyond the row count grows the table
        // by one row, and the choice row would land in the gap.
        times.RowCount = 3;
        times.RowStyles.Add(new RowStyle(SizeType.Absolute, gap));
        times.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
        times.Height += gap + rowHeight;
        // The row now ends with a choice group, which carries the larger gap below it.
        times.Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space8));

        times.Controls.Add(new FlatLabel
        {
            Text = caption,
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = Padding.Empty
        }, 0, 2);

        var group = CreateChoiceGroup(buttons);
        group.Dock = DockStyle.Fill;
        group.Margin = Padding.Empty;
        times.Controls.Add(group, 1, 2);
        times.SetColumnSpan(group, times.ColumnCount - 1);
    }

    private HourStepper CreateHourStepper() => new()
    {
        Minimum = 0,
        Maximum = 23,
        ButtonWidth = Owner.Scale(Metrics.HourStepperButtonWidth),
        Dock = DockStyle.Fill,
        Margin = Padding.Empty
    };

    /// <summary>
    /// The icon and the caption of one half of the time row. The icon stands at the left edge
    /// and the text at CardTextLeft, like every other row that has an icon in front of it.
    /// </summary>
    private Panel CreateTimeCaption(PanelIcon icon, string text, int inset)
    {
        var host = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            Padding = new Padding(inset + Owner.Scale(Metrics.CardTextLeft), 0, 0, 0)
        };
        host.Controls.Add(new FlatLabel
        {
            Text = text,
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = Padding.Empty
        });
        var iconSize = Owner.Scale(Metrics.IconInline);
        host.Controls.Add(new PanelIconView(icon)
        {
            Size = new Size(iconSize, iconSize),
            Location = new Point(inset, Math.Max(0, (Owner.Scale(Metrics.HourStepperHeight) - iconSize) / 2)),
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        });
        return host;
    }

    /// <summary>
    /// A toggle button: a native RadioButton, but custom-painted -
    /// the selected state is shown by a full-strength accent border and a bold title.
    /// The behavior (Tab, space, screen reader, disabled state) stays system-provided.
    /// The size comes from the group it is added to: see <see cref="CreateChoiceGroup"/>.
    /// </summary>
    protected RadioButton CreateChoice(string text, Tone tone = Tone.Accent, string? subText = null, PanelIcon? icon = null)
    {
        var button = new FlatChoiceButton
        {
            AutoSize = false,
            Size = new Size(Owner.Scale(Metrics.ChoiceDefaultWidth), Owner.Scale(Metrics.RowHeight)),
            Text = text,
            SubText = subText,
            Tone = tone,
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
    ///
    /// The group always takes the whole width it is given. It used to be capped at a fixed
    /// number of points per button, which made a row of two options end short of a row of
    /// three: the two rows under one caption column then had different right edges, and the
    /// pair looked unaligned rather than deliberately sized.
    /// </summary>
    protected TableLayoutPanel CreateChoiceGroup(IReadOnlyList<RadioButton> buttons, int height = Metrics.RowHeight)
    {
        var gap = Owner.Scale(Metrics.ChoiceGap);
        var totalColumns = buttons.Count > 0 ? buttons.Count * 2 - 1 : 1;
        var group = new TableLayoutPanel
        {
            ColumnCount = totalColumns,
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
            if (index > 0)
                group.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, gap));
            group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / buttons.Count));
            var button = buttons[index];
            button.Dock = DockStyle.Fill;
            button.Margin = Padding.Empty;
            group.Controls.Add(button, index * 2, 0);
        }

        return group;
    }

    /// <summary>
    /// A grid of choices for a list longer than one row: two columns, equal widths, the
    /// same gap as <see cref="CreateChoiceGroup"/>. Audio used five buttons in a grid of its
    /// own and colour modes fourteen in another, so the same kind of option stood at two
    /// different widths and gaps on two pages.
    /// </summary>
    protected TableLayoutPanel CreateChoiceGrid(IReadOnlyList<RadioButton> buttons, int columns = 2)
    {
        var gap = Owner.Scale(Metrics.ChoiceGap);
        var rows = (buttons.Count + columns - 1) / columns;
        var totalColumns = columns * 2 - 1;
        var totalRows = rows * 2 - 1;
        var grid = new TableLayoutPanel
        {
            ColumnCount = totalColumns,
            RowCount = totalRows,
            AutoSize = false,
            Height = Owner.Scale(Metrics.RowHeight) * rows + gap * (rows - 1),
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space8)),
            Padding = Padding.Empty
        };
        for (var column = 0; column < columns; column++)
        {
            if (column > 0)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, gap));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / columns));
        }
        for (var row = 0; row < rows; row++)
        {
            if (row > 0)
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, gap));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));
        }

        // A count that does not fill the last row leaves one button alone in it. Half an
        // empty row reads as a missing option, so a button on its own spans the whole row.
        var orphan = buttons.Count % columns == 1;
        for (var index = 0; index < buttons.Count; index++)
        {
            var button = buttons[index];
            var last = index == buttons.Count - 1;
            button.Dock = DockStyle.Fill;
            button.Margin = Padding.Empty;
            grid.Controls.Add(button, (index % columns) * 2, (index / columns) * 2);
            if (last && orphan)
                grid.SetColumnSpan(button, totalColumns);
        }

        return grid;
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
        string caption, IReadOnlyList<RadioButton> buttons, int labelWidth = Metrics.LabeledCaptionWidth, int height = Metrics.RowHeight, PanelIcon? icon = null)
        => CreateLabeledRow(caption, CreateChoiceGroup(buttons, height), labelWidth, height, icon);

    /// <summary>
    /// Wraps a longer list of choices beside its caption into multiple aligned rows so
    /// panels with four or more refresh rates stay readable without squishing buttons.
    /// </summary>
    protected TableLayoutPanel CreateLabeledChoiceGrid(
        string caption, IReadOnlyList<RadioButton> buttons, int columns = 3, int labelWidth = Metrics.LabeledCaptionWidth, PanelIcon? icon = null)
    {
        var grid = CreateChoiceGrid(buttons, columns);
        return CreateLabeledRow(caption, grid, labelWidth, grid.Height, icon, alignTop: true);
    }

    private TableLayoutPanel CreateLabeledRow(
        string caption, Control rightControl, int labelWidth, int totalHeight, PanelIcon? icon, bool alignTop = false)
    {
        var isScaledHeight = !alignTop;
        var rowHeight = isScaledHeight ? Owner.Scale(totalHeight) : totalHeight;
        var row = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = false,
            Height = rowHeight,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space8)),
            Padding = Padding.Empty
        };
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Owner.Scale(labelWidth)));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var singleRowHeight = Owner.Scale(Metrics.RowHeight);
        var iconSize = Owner.Scale(Metrics.IconInline);
        var captionHost = new Panel
        {
            Dock = alignTop ? DockStyle.Top : DockStyle.Fill,
            Height = singleRowHeight,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            // An icon row puts its text where every other row of a card puts it (a switch
            // row, a card title): the icon at the card's own edge, the text at
            // Metrics.CardTextLeft. Measuring the icon and one gap put it 2 points left of
            // that, which is visible next to a switch row on the same card.
            Padding = new Padding(icon is null ? 0 : Owner.Scale(Metrics.CardTextLeft), 0, 0, 0)
        };
        captionHost.Controls.Add(new FlatLabel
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
                Location = new Point(0, Math.Max(0, (singleRowHeight - iconSize) / 2)),
                ForeColor = AppTheme.Muted,
                BackColor = AppTheme.Card,
                Margin = Padding.Empty
            });
        row.Controls.Add(captionHost, 0, 0);

        rightControl.Dock = DockStyle.Fill;
        rightControl.Margin = Padding.Empty;
        row.Controls.Add(rightControl, 1, 0);
        return row;
    }

    /// <summary>
    /// The width every button of one row shares. Buttons of different widths side by side
    /// read as an accident - that is what the hand-tuned sizes had become ("check" 190 next
    /// to "install" 150, "disable" 200 next to "re-enable" 140). The caption decides: the
    /// longest one gets room for its text, the icon, the gap between them and a small inset,
    /// and the shorter buttons take the same width so the pair lines up.
    ///
    /// The captions are passed in rather than measured inside <see cref="CreateActionButton"/>
    /// because a row has to agree on one number before any of its buttons is created.
    /// </summary>
    protected int ActionButtonWidth(params string[] captions)
    {
        // The captions come back in device pixels, while CreateActionButton takes design
        // points and scales them once. Mixing the two made every action button scale² wide:
        // on a 250% display a 180-point button came out 1125 pixels wide, with its label
        // stranded in the middle of the card.
        var widest = 0;
        foreach (var caption in captions)
        {
            widest = Math.Max(widest, TextRenderer.MeasureText(
                caption, AppTheme.BaseFont, new Size(int.MaxValue, 0), TextFormatFlags.NoPrefix).Width);
        }

        var design = (int)Math.Ceiling(widest / Owner.ScaleFactor)
            + Metrics.IconInline + Metrics.ActionButtonGap + Metrics.Space16;
        return Math.Max(Metrics.ActionButtonMinWidth, design);
    }

    protected FlatActionButton CreateActionButton(
        string text, int width = Metrics.ActionButtonDefaultWidth, int height = Metrics.ActionButtonHeight,
        ActionButtonVariant variant = ActionButtonVariant.Secondary, PanelIcon? icon = null)
    {
        var button = new FlatActionButton
        {
            Text = text,
            AutoSize = false,
            Size = new Size(Owner.Scale(width), Owner.Scale(height)),
            Variant = variant,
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

    protected void AddToStack(Control control) => _stack.Controls.Add(control);

    protected void RemoveFromStack(Control control)
    {
        _stack.Controls.Remove(control);
        control.Dispose();
        _stack.Arrange();
    }

    protected void PlaceBefore(Control control, Control anchor)
    {
        var index = _stack.Controls.IndexOf(anchor);
        if (index >= 0)
            _stack.Controls.SetChildIndex(control, index);
        _stack.Arrange();
    }

    /// <summary>
    /// Stretches the container's children to its width and recomputes the height
    /// of the descriptions from the actual wrapping. The rule itself belongs to
    /// <see cref="Card"/>, which the driver window uses too.
    /// </summary>
    protected void FitChildren(Control container)
    {
        if (container is VerticalStack stack)
            stack.Arrange();
    }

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
        // Unknown is 0xFF (all bits set), so HasFlag(Charging/NoSystemBattery) would match it.
        if (status.BatteryChargeStatus != BatteryChargeStatus.Unknown)
        {
            if (status.BatteryChargeStatus.HasFlag(BatteryChargeStatus.Charging))
                return L.T("заряжается", "charging", "充电中");
            if (status.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery))
                return L.T("нет батареи", "no battery", "无电池");
        }
        return status.PowerLineStatus == PowerLineStatus.Online
            ? L.T("от сети", "on AC power", "接通电源")
            : L.T("от батареи", "on battery", "使用电池");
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

    /// <summary>
    /// The same place when the read has no rights to run in: without the background task
    /// every sensor read is refused, so the dashes are a missing binding rather than a
    /// broken sensor - the two look identical otherwise.
    /// </summary>
    protected static string SensorsNotAuthorized => L.T(
        "Нет прав, нажмите для привязки",
        "Not authorized, click to bind",
        "未授权，点击绑定");

    /// <summary>
    /// The same place while the read is under way. Without it the strip would say that
    /// nothing has been refreshed during the second the privileged task takes to answer,
    /// which reads as a failure right before the values appear.
    /// </summary>
    protected static string SensorsRefreshing => L.T(
        "считывание датчиков…",
        "reading sensors…",
        "传感器读取中…");

    /// <summary>The single outcome text for the section's status line.</summary>
    protected static string DescribeOutcome(HardwareApplyOutcome outcome, string? error) => outcome switch
    {
        HardwareApplyOutcome.Declined => L.T(
            "Отменено, нужны права администратора.",
            "Cancelled, administrator rights are required.",
            "已取消，需要管理员权限。"),
        HardwareApplyOutcome.Busy => error ?? L.T(
            "Другая настройка ещё применяется.",
            "Another setting is still being applied.",
            "另一项设置正在应用。"),
        _ => L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + (error ?? string.Empty)
    };
}
