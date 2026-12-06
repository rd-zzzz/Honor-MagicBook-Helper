using Microsoft.Win32;

namespace HonorPCHelper;

/// <summary>
/// Панель управления: боковая навигация слева, страница справа. Меню трея
/// остаётся быстрым одиночным входом; окно нужно там, где важно видеть
/// состояние и менять несколько настроек подряд.
///
/// Страницы создаются при первом открытии: перечисление HID-устройств и
/// режимов экрана занимает сотни миллисекунд, и платить за них при каждом
/// открытии окна незачем. Закрытие окна уничтожает его целиком - повторное
/// открытие стоит одно чтение реестра, это дешевле, чем держать таймеры.
/// </summary>
internal sealed class ControlPanelForm : Form
{
    private sealed record NavEntry(string Title, Func<ControlPanelPage> Factory);

    private readonly BacklightScheduleService _schedule;
    private readonly Func<DriverManagerForm> _showDriverManager;
    private readonly Action<ApplicationUpdate> _installApplicationUpdate;
    private readonly Action _applyRefreshRate;
    private readonly Action _performanceModeChanged;
    private readonly Action<int> _reopen;

    private readonly Panel _host = new();
    private readonly FlowLayoutPanel _sidebar = new();
    private readonly List<NavEntry> _entries = [];
    private readonly List<RadioButton> _navButtons = [];
    private readonly List<ControlPanelPage?> _pages = [];
    private int _selected = -1;
    private bool _reopenPending;
    private readonly float _scale;

    internal ControlPanelForm(
        BacklightScheduleService schedule,
        Func<DriverManagerForm> showDriverManager,
        Action<ApplicationUpdate> installApplicationUpdate,
        Action applyRefreshRate,
        Action performanceModeChanged,
        Action<int> reopen)
    {
        _schedule = schedule;
        _showDriverManager = showDriverManager;
        _installApplicationUpdate = installApplicationUpdate;
        _applyRefreshRate = applyRefreshRate;
        _performanceModeChanged = performanceModeChanged;
        _reopen = reopen;

        Text = "Honor PC Helper";
        StartPosition = FormStartPosition.CenterScreen;
        // Масштаб считаем сами: при 216 точках на дюйм (225 %) WinForms
        // растягивает контейнеры, но не позиции вручную расставленных надписей,
        // из-за чего обзор наезжал сам на себя. Один явный коэффициент для всех
        // размеров даёт одинаковый результат при любом масштабе экрана.
        AutoScaleMode = AutoScaleMode.None;
        using (var graphics = CreateGraphics())
            _scale = Math.Max(1F, graphics.DpiX / 96F);
        // На маленьком экране с высоким масштабом проектные 900×560 в физических
        // пикселях могут не поместиться: окно не должно открываться за краем.
        var workingArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        var width = Math.Min(Scale(900), workingArea.Width - Scale(24));
        var height = Math.Min(Scale(560), workingArea.Height - Scale(24));
        MinimumSize = new Size(Math.Min(Scale(760), width), Math.Min(Scale(480), height));
        Size = new Size(width, height);
        ShowIcon = false;
        Font = AppTheme.BaseFont;
        BackColor = AppTheme.Background;
        ForeColor = AppTheme.Foreground;

        AddNavigation();
        BuildLayout();

        Shown += (_, _) => RefreshCurrentAndOverview();
        Activated += OnActivated;
        FormClosed += (_, _) => SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        // Первая страница выбирается сразу: обзор не обращается к железу
        // при построении, поэтому окно открывается без задержки.
        _navButtons[0].Checked = true;
    }

    /// <summary>Планировщик подсветки нужен странице клавиатуры.</summary>
    internal BacklightScheduleService BacklightSchedule => _schedule;

    /// <summary>Перевод проектных точек (96 dpi) в физические пиксели экрана.</summary>
    internal int Scale(int value) => (int)Math.Round(value * _scale);

    internal void OpenDriverManager() => _showDriverManager();

    internal void InstallApplicationUpdate(ApplicationUpdate update) => _installApplicationUpdate(update);

    internal void ApplyRefreshRateSetting() => _applyRefreshRate();

    internal void NotifyPerformanceModeChanged()
    {
        _performanceModeChanged();
        RefreshOverview();
    }

    internal void RefreshOverview()
    {
        if (_pages.Count > 0)
            _pages[0]?.RefreshState();
    }

    /// <summary>Переход на страницу по клику в обзоре; используется и навигацией.</summary>
    internal void SelectPage(int index)
    {
        if (index < 0 || index >= _navButtons.Count)
            return;

        if (!_navButtons[index].Checked)
            _navButtons[index].Checked = true;
        else
            ShowPage(index);
    }

    /// <summary>
    /// Вызывается из потока интерфейса после успешного опроса датчиков:
    /// окно не запускает свой опрос, а использует тот, что уже сделан для трея.
    /// </summary>
    internal void NotifySensorsRefreshed()
    {
        if (IsDisposed)
            return;

        RefreshOverview();
        if (_selected > 0)
            _pages[_selected]?.RefreshState();
    }

    private void AddNavigation()
    {
        AddNav("Обзор", "Overview", "概览", () => new OverviewPage(this));
        AddNav("Батарея", "Battery", "电池", () => new BatteryPage(this));
        AddNav("Клавиатура", "Keyboard", "键盘", () => new KeyboardPage(this));
        AddNav("Тачпад и экран", "Touchpad & screen", "触控板 / 触控屏",
            () => new TouchpadPage(this));
        AddNav("Дисплей", "Display", "显示", () => new DisplayPage(this));
        AddNav("Производительность", "Performance", "性能模式",
            () => new PerformancePage(this));
        AddNav("Службы HONOR", "HONOR services", "荣耀服务", () => new HonorServicesPage(this));
        AddNav("Драйверы и обновления", "Drivers & updates", "驱动与更新",
            () => new DriversPage(this));
    }

    private void AddNav(string russian, string english, string chinese, Func<ControlPanelPage> factory)
    {
        var index = _entries.Count;
        _entries.Add(new NavEntry(L.T(russian, english, chinese), factory));
        _pages.Add(null);

        var button = new RadioButton
        {
            Appearance = Appearance.Button,
            FlatStyle = FlatStyle.Flat,
            Text = _entries[index].Title,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoSize = false,
            Size = new Size(Scale(182), Scale(36)),
            Padding = new Padding(Scale(12), 0, 0, 0),
            Margin = new Padding(0, Scale(1), 0, Scale(1)),
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Background,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.CheckedBackColor = AppTheme.Surface;
        button.FlatAppearance.MouseOverBackColor = AppTheme.SurfaceHover;
        button.FlatAppearance.MouseDownBackColor = AppTheme.SurfacePressed;
        // Единственный нарисованный элемент панели: полоска выбора. Остальное -
        // нативные контролы, чтобы не терять клавиатуру и экранный диктор.
        button.Paint += (_, paint) =>
        {
            if (!button.Checked)
                return;
            using var brush = new SolidBrush(AppTheme.Accent);
            paint.Graphics.FillRectangle(brush, 0, 0, Scale(3), button.Height);
        };
        button.CheckedChanged += (_, _) =>
        {
            if (button.Checked)
                ShowPage(index);
        };

        _navButtons.Add(button);
        _sidebar.Controls.Add(button);

        // Разделитель перед группой «опасных» действий: службы и драйверы
        // не должны стоять вплотную к повседневным настройкам.
        if (index == 5)
        {
            _sidebar.Controls.Add(new Panel
            {
                Height = 1,
                Width = Scale(164),
                BackColor = AppTheme.Separator,
                Margin = new Padding(Scale(10), Scale(12), Scale(8), Scale(12))
            });
        }
    }

    private void BuildLayout()
    {
        _host.Dock = DockStyle.Fill;
        _host.BackColor = AppTheme.Background;

        _sidebar.Dock = DockStyle.Fill;
        _sidebar.FlowDirection = FlowDirection.TopDown;
        _sidebar.WrapContents = false;
        _sidebar.AutoScroll = false;
        _sidebar.Padding = new Padding(Scale(8), Scale(10), Scale(8), Scale(8));
        _sidebar.BackColor = AppTheme.Background;

        var sidebarPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = Scale(200),
            BackColor = AppTheme.Background
        };
        sidebarPanel.Controls.Add(_sidebar);

        var separator = new Panel
        {
            Dock = DockStyle.Left,
            Width = 1,
            BackColor = AppTheme.Separator
        };

        // Порядок добавления задаёт стыковку: Fill кладётся первым и забирает
        // остаток после боковых панелей.
        Controls.Add(_host);
        Controls.Add(separator);
        Controls.Add(sidebarPanel);
    }

    private void ShowPage(int index)
    {
        if (index < 0 || index >= _entries.Count)
            return;

        var page = _pages[index];
        if (page is null)
        {
            try
            {
                page = _entries[index].Factory();
            }
            catch (Exception exception)
            {
                // Страница, которая не смогла построиться, не должна ронять
                // уже открытое окно: сообщаем и оставляем предыдущую.
                AppLog.Error($"Could not build control panel page {_entries[index].Title}", exception);
                MessageBox.Show(this, exception.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                if (_selected >= 0)
                    _navButtons[_selected].Checked = true;
                return;
            }

            _pages[index] = page;
            _host.Controls.Add(page);
        }

        if (_selected == index)
        {
            page.RefreshState();
            return;
        }

        _selected = index;
        foreach (Control control in _host.Controls)
            control.Visible = false;
        page.Visible = true;
        page.RefreshState();

        // Обзор всегда показывает актуальные значения: он виден только когда
        // выбран, но после действия на другой странице должен быть свежим.
        if (index != 0)
            RefreshOverview();
    }

    private void RefreshCurrentAndOverview()
    {
        if (IsDisposed || _selected < 0)
            return;

        _pages[_selected]?.RefreshState();
        if (_selected != 0)
            RefreshOverview();
    }

    /// <summary>
    /// Каждое возвращение к окну - повод перечитать состояние (Fn+P и штекер
    /// питания меняют его мимо приложения) и проверить, не сменилась ли тема.
    /// Смена темы пересобирает окно: контролы помнят цвет с момента создания,
    /// и перекрашивать их по одному значило бы оставить где-нибудь старый тон.
    /// </summary>
    private void OnActivated(object? sender, EventArgs eventArgs)
    {
        RefreshCurrentAndOverview();
        if (_reopenPending || AppTheme.SystemPrefersDark() == AppTheme.IsDark)
            return;

        _reopenPending = true;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;
                var index = Math.Max(0, _selected);
                AppTheme.Refresh();
                _reopen(index);
            });
        }
        catch (InvalidOperationException)
        {
            _reopenPending = false;
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs eventArgs)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(async () =>
            {
                // Драйвер применяет режим не сразу: те же две секунды, что
                // в RefreshRateService, иначе прочитается прежняя частота.
                await Task.Delay(2000);
                if (!IsDisposed && _selected >= 0 && _pages[_selected] is DisplayPage)
                    _pages[_selected]!.RefreshState();
                RefreshOverview();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }
}
