namespace HonorPCHelper;

/// <summary>
/// Общая основа страниц панели управления: заголовок, вертикальный поток
/// разделов и одинаковые элементы (кнопки-переключатели, строка состояния).
///
/// Разделы складываются в FlowLayoutPanel сверху вниз. Ширина каждого раздела
/// подгоняется под ширину страницы при изменении размера окна; высота растёт
/// сама, поэтому содержимое может быть длиннее окна без ручных расчётов.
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
        Padding = new Padding(Owner.Scale(30), Owner.Scale(22), Owner.Scale(30), Owner.Scale(22));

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

    /// <summary>Перечитывает состояние, не трогая строки состояния действий.</summary>
    internal abstract void RefreshState();

    protected void BuildHeader(string title, string subtitle)
    {
        // Заголовок и подзаголовок складываются потоком, а не таблицей:
        // TableLayoutPanel в режиме AutoSize измеряет строку по PreferredSize
        // контрола, и Label с фиксированной высотой обрезался бы по одной строке.
        var header = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(16)),
            Padding = Padding.Empty
        };
        header.Controls.Add(new Label
        {
            Text = title,
            Font = AppTheme.TitleFont,
            AutoSize = true,
            ForeColor = AppTheme.Foreground,
            Margin = new Padding(0, 0, 0, 2)
        });
        header.Controls.Add(CreateDescription(subtitle));
        header.SizeChanged += (_, _) => FitChildren(header);
        AddToStack(header);
        FitChildren(header);
    }

    protected FlowLayoutPanel CreateSection(string title, string? description = null)
        => CreateSection(title, description, out _);

    /// <summary>
    /// Карточка раздела. Справа от заголовка может стоять живое значение
    /// (заряд, частота, температура): в G-Helper это главный признак того,
    /// что окно показывает состояние, а не только настройки.
    /// </summary>
    protected FlowLayoutPanel CreateSection(string title, string? description, out Label status)
    {
        // Плоская карточка: фон чуть светлее страницы и рамка в один пиксель.
        // Никаких скруглений и теней - тот же язык, что у G-Helper.
        var section = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(10)),
            Padding = new Padding(Owner.Scale(14), Owner.Scale(10), Owner.Scale(14), Owner.Scale(8))
        };
        section.Paint += (_, paint) =>
        {
            using var pen = new Pen(AppTheme.CardBorder);
            paint.Graphics.DrawRectangle(pen, 0, 0, section.Width - 1, section.Height - 1);
        };
        // Дети, созданные с фоном страницы, внутри карточки должны сливаться
        // с её фоном, иначе получаются тёмные прямоугольники вокруг надписей.
        section.ControlAdded += (_, added) =>
        {
            if (added.Control is { } child)
                MatchCardBackground(child);
        };

        // Заголовок и значение стоят в одной строке: подпись слева, значение
        // у правого края. Раскладка ручная, а не таблицей: AutoSize-колонка
        // TableLayoutPanel не пересчитывалась после смены текста значения,
        // и «弱 · 1 分钟» обрезалось по краю карточки.
        var headerHeight = Math.Max(AppTheme.BoldFont.Height, AppTheme.LegendFont.Height) + Owner.Scale(2);
        var header = new Panel
        {
            AutoSize = false,
            Height = headerHeight,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(2))
        };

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

        var statusLabel = new Label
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
            var gap = Owner.Scale(12);
            titleLabel.Location = new Point(0, Math.Max(0, (header.Height - titleLabel.Height) / 2));
            var available = Math.Max(Owner.Scale(40), header.Width - titleLabel.Right - gap);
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

        section.Controls.Add(header);
        if (description is not null)
            section.Controls.Add(CreateDescription(description));
        section.SizeChanged += (_, _) => FitChildren(section);
        AddToStack(section);
        // Ширина раздела известна только после AddToStack: до этого
        // MaximumSize описания остаётся проектным, и длинный текст вылезал
        // за правый край одной строкой.
        FitChildren(section);
        return section;
    }

    private static void MatchCardBackground(Control control)
    {
        if (control.BackColor == AppTheme.Background)
            control.BackColor = AppTheme.Card;
        foreach (Control child in control.Controls)
            MatchCardBackground(child);
    }

    /// <summary>
    /// Строка состояния действия: постоянная высота, чтобы появление текста
    /// не сдвигало элементы под ней.
    /// </summary>
    protected Label CreateStatusLabel()
    {
        var label = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Font = AppTheme.LegendFont,
            AutoEllipsis = true,
            Visible = false,
            Margin = new Padding(0, Owner.Scale(1), 0, 0)
        };
        return label;
    }

    protected static void SetStatus(Label label, string? text, Color? color = null)
    {
        // Пустая строка состояния не занимает место: в плоских карточках
        // постоянный пустой отступ в конце выглядел бы дырой. Появление текста
        // раздвигает карточку вниз, ничего не перекрывая - ниже него пусто.
        label.Text = text ?? string.Empty;
        label.Visible = !string.IsNullOrEmpty(label.Text);
        label.ForeColor = color ?? AppTheme.Muted;
    }

    /// <summary>Высота одной строки текста данным шрифтом плюс небольшой отступ.</summary>
    protected int LineHeight(Font font) => font.Height + Owner.Scale(4);

    protected Label CreateDescription(string text) => new()
    {
        Text = text,
        Font = AppTheme.LegendFont,
        // Высота считается по фактическому переносу в FitChildren: GDI
        // измеряет строку с WordBreak, и китайский текст переносится по символам,
        // а не по пробелам. MaximumSize у Label для этого недостаточно.
        AutoSize = false,
        Height = AppTheme.LegendFont.Height + Owner.Scale(4),
        ForeColor = AppTheme.Muted,
        BackColor = AppTheme.Background,
        Tag = DescriptionTag,
        Margin = new Padding(0, 0, 0, Owner.Scale(6))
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
    /// Кнопка-переключатель: нативный RadioButton, но нарисованный сам -
    /// выбранное состояние показывает приглушённая рамка и слабый градиент.
    /// Поведение (Tab, пробел, диктор, недоступность) остаётся системным.
    /// </summary>
    protected RadioButton CreateChoice(string text, int width, int height = 52)
    {
        var button = new FlatChoiceButton
        {
            AutoSize = false,
            Size = new Size(Owner.Scale(width), Owner.Scale(height)),
            Text = text,
            Margin = new Padding(0, 0, Owner.Scale(8), 0)
        };
        return button;
    }

    protected Button CreateActionButton(string text, int width = 180, int height = 34)
    {
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            AutoSize = false,
            Size = new Size(Owner.Scale(width), Owner.Scale(height)),
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Surface,
            UseVisualStyleBackColor = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(0, 0, Owner.Scale(8), 0)
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = AppTheme.SurfaceHover;
        button.FlatAppearance.MouseDownBackColor = AppTheme.SurfacePressed;
        return button;
    }

    protected CheckBox CreateCheckBox(string text)
    {
        var check = new FlatCheckBox
        {
            Text = text,
            AutoSize = false,
            Width = TextRenderer.MeasureText(text, AppTheme.BaseFont).Width + Owner.Scale(30),
            Height = LineHeight(AppTheme.BaseFont),
            Margin = new Padding(0, Owner.Scale(2), 0, Owner.Scale(2))
        };
        return check;
    }

    /// <summary>Плавная строка-разделитель внутри страницы.</summary>
    protected Panel CreateRule() => new()
    {
        Height = 1,
        BackColor = AppTheme.Separator,
        Margin = new Padding(0, Owner.Scale(4), 0, Owner.Scale(12))
    };

    protected void AddToStack(Control control)
    {
        var target = Math.Max(Owner.Scale(240), _stack.ClientSize.Width - control.Margin.Horizontal);
        FitStackChild(control, target);
        _stack.Controls.Add(control);
        ResizeSections();
    }

    /// <summary>
    /// AutoSize у FlowLayoutPanel сам выбирает ширину по содержимому, поэтому
    /// одной записи в Width мало: карточка со коротким текстом сжималась бы.
    /// MinimumSize и MaximumSize с одинаковой шириной фиксируют её, оставляя
    /// высоту автоматической.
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
            FitStackChild(control, Math.Max(Owner.Scale(240), width - control.Margin.Horizontal));
    }

    /// <summary>
    /// Растягивает детей контейнера на его ширину и пересчитывает высоту
    /// описаний по реальному переносу.
    /// </summary>
    private void FitChildren(Control container)
    {
        // Ширина считается без внутреннего отступа карточки: ClientSize его
        // включает, и дети уезжали в отступ, прижимаясь к самой рамке.
        var width = container.ClientSize.Width - container.Padding.Horizontal;
        if (width <= 0)
            return;

        foreach (Control child in container.Controls)
        {
            if (child is Label label && ReferenceEquals(label.Tag, DescriptionTag))
            {
                var target = Math.Max(Owner.Scale(120), width - label.Margin.Horizontal);
                label.Width = target;
                var measured = TextRenderer.MeasureText(
                    label.Text, label.Font, new Size(target, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left);
                var height = measured.Height + Owner.Scale(2);
                if (label.Height != height)
                    label.Height = height;
                continue;
            }

            // Кнопки, флажки и числовые поля имеют собственный размер:
            // растягивание до ширины карточки сделало бы кликабельной всю строку.
            if (child is ButtonBase or NumericUpDown)
                continue;

            var widthTarget = Math.Max(Owner.Scale(80), width - child.Margin.Horizontal);
            if (child.Width != widthTarget)
                child.Width = widthTarget;
        }
    }

    private static readonly object DescriptionTag = new();

    // ---- Подписи, общие для нескольких страниц -------------------------------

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

    /// <summary>Слово о питании: одно и то же в обзоре и на странице батареи.</summary>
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
    /// Температура и обороты одной строкой для правого края заголовка.
    /// null - снимка нет или он устарел: подставлять сюда прошлые значения
    /// нельзя, окно тогда показывает данные неизвестной давности.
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

    /// <summary>Пометка вместо значения, когда датчики давно не опрашивались.</summary>
    protected static string SensorsStale => L.T(
        "датчики не обновлялись",
        "sensors not refreshed",
        "传感器未刷新");

    /// <summary>Единый текст исхода для строки состояния раздела.</summary>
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
