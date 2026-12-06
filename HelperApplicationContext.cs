using System.Diagnostics;

namespace HonorPCHelper;

internal sealed class HelperApplicationContext : ApplicationContext
{
    private const int SensorRefreshIntervalMilliseconds = 5_000;
    // Указатель на значке не требует опроса каждые пять секунд: каждый опрос
    // поднимает привилегированный экземпляр. Десяти секунд хватает.
    private const int TrayHoverIntervalMilliseconds = 10_000;
    // Мышь над иконкой трея генерирует поток событий, а сборка подсказки читает
    // реестр и WMI - поэтому обновление ограничено по частоте.
    private const int TooltipMinIntervalMilliseconds = 750;
    // Оболочка сама решает, сколько держать уведомление; значение лишь
    // подсказывает, что сообщение короткое и задерживать его незачем.
    private const int NotificationTimeoutMilliseconds = 3_000;

    private readonly MessageWindow _window;
    private readonly Control _uiDispatcher;
    private readonly NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.Timer _trayHoverTimer;
    private readonly IntPtr _tooltipHandle;
    private readonly TouchpadBrightnessService _touchpadService;
    private PowerModeEventService? _powerModeEvents;
    private readonly BacklightScheduleService _backlightSchedule;
    private readonly BatteryProtectionService _batteryProtection;
    private readonly MicMuteService _micMute;
    private readonly CameraMuteService _cameraMute;
    private readonly RefreshRateService _refreshRate;
    private readonly ApplicationUpdateWatcher _applicationUpdates;
    private Icon _trayIcon;
    private IntPtr _tooltipText;
    private bool _tooltipAdded;
    private bool _disposed;
    private int _sensorRefreshInProgress;
    // Клавиша Fn+P показывает карточку только когда режим применён, поэтому
    // признак «это было нажатие» переживает переход в поток интерфейса.
    private int _modeKeyNotificationPending;
    // Отрицательные значения, чтобы вскоре после загрузки системы, когда
    // TickCount64 ещё мал, первый опрос датчиков и первое пробуждение экрана
    // не попадали под свои же интервалы подавления.
    private long _lastSensorRefresh = -SensorRefreshIntervalMilliseconds;
    private long _suppressBacklightEventsUntil;
    private long _lastResumeRestore = -ResumeDebounceMilliseconds;
    private IntPtr _displayNotification;
    private IntPtr _hidNotification;
    private readonly System.Windows.Forms.Timer _deviceChangeTimer;
    private Point _lastTrayMousePosition;
    private string _tooltipCache = string.Empty;
    private long _lastTooltipUpdate;
    private const int ResumeSettleMilliseconds = 8000;
    private const int ResumeDebounceMilliseconds = 10000;
    // Смена режима экрана в момент старта или пробуждения попадает на работу
    // драйвера по восстановлению вывода, поэтому частота проверяется позже.
    private const int StartupRefreshRateDelayMilliseconds = 15_000;
    private const int ResumeRefreshRateDelayMilliseconds = 3_000;
    // Перечень драйверов (Win32_PnPSignedDriver) - самый тяжёлый запрос WMI
    // приложения. Сразу после входа в систему он соперничал бы с автозагрузкой,
    // поэтому собирается с задержкой - или сразу, если окно драйверов
    // открыли раньше.
    private static readonly TimeSpan DriverInventoryDelay = TimeSpan.FromMinutes(1);
    private readonly Lazy<Task<IReadOnlyList<DriverComponent>>> _driverComponents = new(StartDriverInventory);

    internal HelperApplicationContext()
    {
        _window = new MessageWindow(OnMenuTooltip, OnDisplayResume, OnHidDeviceChange);
        _uiDispatcher = new Control();
        _ = _uiDispatcher.Handle;
        _tooltipHandle = NativeMethods.CreateWindowEx(
            NativeMethods.WsExTopmost, "tooltips_class32", null,
            NativeMethods.WsPopup | NativeMethods.TtsNoPrefix | NativeMethods.TtsAlwaysTip,
            NativeMethods.CwUseDefault, NativeMethods.CwUseDefault,
            NativeMethods.CwUseDefault, NativeMethods.CwUseDefault,
            _window.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmSetMaxTipWidth, 0, 300);
        NativeMethods.SetWindowPos(
            _tooltipHandle,
            NativeMethods.HwndTopmost,
            0, 0, 0, 0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        _backlightSchedule = new BacklightScheduleService();
        _batteryProtection = new BatteryProtectionService();
        _micMute = new MicMuteService();
        _cameraMute = new CameraMuteService();
        _refreshRate = new RefreshRateService();
        _applicationUpdates = new ApplicationUpdateWatcher();
        ApplicationUpdateWatcher.Changed += OnApplicationUpdateChanged;
        // Выбор, сделанный до появления отдельного значения в реестре,
        // переносится до первого опроса датчиков - иначе пороги, потерянные
        // прошивкой, успеют его перезаписать.
        HardwareSettings.SeedPreferredBatteryProtection();
        _trayIcon = TrayIconFactory.Create(
            HardwareSettings.PerformanceModeActive || HardwareSettings.HunterModeActive,
            ApplicationUpdateWatcher.Available is not null);
        // Подсказка обращается к WMI, поэтому при старте показывается название
        // приложения, а настоящий текст подставляется первым же обновлением:
        // значок в трее не должен ждать опроса датчиков.
        _tooltipCache = "Honor PC Helper";
        _lastTooltipUpdate = 0;
        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = _tooltipCache,
            Visible = true
        };
        _notifyIcon.MouseMove += OnTrayIconMouseMove;
        _notifyIcon.MouseClick += OnTrayIconMouseClick;
        _trayHoverTimer = new System.Windows.Forms.Timer
        {
            Interval = TrayHoverIntervalMilliseconds
        };
        _trayHoverTimer.Tick += OnTrayHoverTimerTick;
        _deviceChangeTimer = new System.Windows.Forms.Timer { Interval = 1_000 };
        _deviceChangeTimer.Tick += OnDeviceChangeTimerTick;

        _touchpadService = new TouchpadBrightnessService(ShowError);
        _hidNotification = NativeMethods.RegisterHidDeviceNotification(_window.Handle);
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        _displayNotification = NativeMethods.RegisterPowerSettingNotification(
            _window.Handle, NativeMethods.GuidConsoleDisplayState, NativeMethods.DeviceNotifyWindowHandle);

        _backlightSchedule.Start();
        _ = Task.Delay(DriverInventoryDelay).ContinueWith(
            _ => _disposed ? null : _driverComponents.Value,
            TaskScheduler.Default);
        _ = Task.Run(StartHardwareServices);
    }

    private static Task<IReadOnlyList<DriverComponent>> StartDriverInventory()
    {
        var task = new DriverUpdateService().BuildDeviceListAsync();
        _ = task.ContinueWith(
            completed => AppLog.Error("Background driver device inventory failed", completed.Exception!),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
        return task;
    }

    /// <summary>
    /// Всё, что обращается к WMI и HID, поднимается в фоне: перечисление
    /// HID-устройств и подключение к root\wmi занимают сотни миллисекунд,
    /// а значок в трее должен появляться сразу после запуска.
    /// </summary>
    private void StartHardwareServices()
    {
        if (_disposed)
            return;

        _touchpadService.Start();
        // Меню трея спрашивает о наличии тачпада при каждом открытии - пусть
        // ответ уже лежит в кэше к тому моменту, как пользователь щёлкнет значок.
        TouchpadHapticsController.IsSupported();
        // Уровень вибрации и жесты краёв живут в прошивке тачпада
        // и сбрасываются при перезагрузке.
        TouchpadHapticsController.Reapply();
        TouchpadGesturesController.Reapply();
        // Индикатор микрофона прошивка не восстанавливает: после перезагрузки
        // он мог остаться включённым при живом микрофоне.
        _micMute.Sync();

        // Проверяем фоновую задачу заранее: иначе первая чувствительная ко
        // времени команда (пороги при подключении адаптера) узнает о её
        // отсутствии слишком поздно и молча ничего не сделает. Пересоздать
        // задачу может только повышение прав - это сделает следующая
        // интерактивная настройка.
        if (!PrivilegedHardware.AreTasksAvailable())
            AppLog.Error("Privileged hardware task is unavailable; background hardware changes will be skipped");

        try
        {
            var events = new PowerModeEventService(
                HandlePowerModeKey,
                HandleKeyboardBacklightChanged,
                HandleMicMuteKey,
                HandleCameraKey,
                HandleScreenshotKey,
                HandleTouchpadChanged,
                HandleRefreshRateKey,
                ShouldIgnoreBacklightEvent,
                HandlePowerModeChanged);
            events.Start();
            _powerModeEvents = events;
            // Приложение могло закрыться, пока служба поднималась.
            if (_disposed)
            {
                events.Dispose();
                return;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not start HONOR WMI event monitoring", exception);
            ShowError(L.T(
                $"Не удалось отслеживать Fn+P: {exception.Message}",
                $"Failed to monitor Fn+P: {exception.Message}",
                $"无法注册 Fn+P 监听：{exception.Message}"));
        }

        _applicationUpdates.Start();

        // Право записи выключателя камеры выдаётся заранее и в стороне от
        // остального запуска: секунда на привилегированную задачу иначе
        // доставалась первому нажатию F8.
        _ = Task.Run(_cameraMute.Prepare);

        // При загрузке система выставляет частоту из прошивки - на батарее это
        // 120 Гц, даже если человек выбрал 60. Проверка отложена: сразу после
        // входа в систему драйвер ещё применяет режим и отвечает старыми данными.
        _ = ApplyRefreshRateAfterStartupAsync();

        _ = RefreshSensorsAsync();

        // После аварийного закрытия или обновления с версии, где было
        // удержание уровня, в EC могли остаться чужие пороги. Сверяем их с
        // выбранным режимом при каждом запуске, чтобы вернуть рабочий предел.
        _ = _batteryProtection.RestoreAfterResumeAsync();
    }

    /// <summary>
    /// Проверка частоты обновления после старта приложения.
    /// </summary>
    private async Task ApplyRefreshRateAfterStartupAsync()
    {
        await Task.Delay(StartupRefreshRateDelayMilliseconds);
        if (_disposed)
            return;

        await _refreshRate.ApplyAsync("startup");
    }

    /// <summary>
    /// Проверка частоты обновления после включения экрана. Задержка нужна по той
    /// же причине, что и при старте: сразу после пробуждения режим ещё меняется,
    /// и прочитанная частота относится к предыдущему состоянию.
    /// </summary>
    private async Task ApplyRefreshRateAfterResumeAsync()
    {
        await Task.Delay(ResumeRefreshRateDelayMilliseconds);
        if (_disposed)
            return;

        await _refreshRate.ApplyAsync("resume");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            // Окно закрывается до остановки служб: его обработчики ещё
            // обращаются к планировщику подсветки и к реестру.
            foreach (var panel in Application.OpenForms.OfType<ControlPanelForm>().ToArray())
                panel.Close();
            _touchpadService.Dispose();
            _powerModeEvents?.Dispose();
            _backlightSchedule.Dispose();
            _batteryProtection.Dispose();
            _micMute.Dispose();
            ApplicationUpdateWatcher.Changed -= OnApplicationUpdateChanged;
            _applicationUpdates.Dispose();
            HideNativeTooltip();
            if (_tooltipHandle != IntPtr.Zero)
                NativeMethods.DestroyWindow(_tooltipHandle);
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (_displayNotification != IntPtr.Zero)
            {
                NativeMethods.UnregisterPowerSettingNotification(_displayNotification);
                _displayNotification = IntPtr.Zero;
            }
            if (_hidNotification != IntPtr.Zero)
            {
                NativeMethods.UnregisterDeviceNotification(_hidNotification);
                _hidNotification = IntPtr.Zero;
            }
            NotificationOverlay.Shutdown();
            _uiDispatcher.Dispose();
            _trayHoverTimer.Dispose();
            _deviceChangeTimer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _window.DestroyHandle();
        }
        base.Dispose(disposing);
    }

    private NativePopupMenu CreateMenu()
    {
        var menu = new NativePopupMenu();

        // Главный вход в панель: первый пункт до первого разделителя.
        // Внизу он оказался бы рядом с «Выход».
        menu.AddItem(
            L.T("Открыть панель управления", "Open control panel", "打开控制面板"),
            () => ShowControlPanel(),
            tooltip: L.T(
                "Состояние и настройки в одном окне.",
                "State and settings in one window.",
                "在一个窗口里查看状态和调整设置。"));
        menu.AddSeparator();

        var batterySub = menu.AddSubMenu(
            L.T("Ограничение заряда", "Charge limit", "充电限制"),
            L.T("Ограничение диапазона заряда для продления срока службы батареи.",
                "Limit the charge range to extend battery lifespan.",
                "限制充电上限，延长电池寿命。"));
        BatteryProtectionMenu.Build(batterySub);

        var backlightSub = menu.AddSubMenu(
            L.T("Клавиатура", "Keyboard", "键盘"),
            L.T("Уровень подсветки, таймаут и автоматическое расписание.",
                "Backlight level, timeout and automatic schedule.",
                "调整背光亮度、熄灭时间和定时计划。"));
        KeyboardBacklightMenu.Build(backlightSub, _backlightSchedule);

        if (TouchpadHapticsController.IsSupported())
        {
            var touchpadSub = menu.AddSubMenu(
                L.T("Тачпад", "Touchpad", "触控板"),
                L.T("Интенсивность виброотклика и жесты на краях тачпада.",
                    "Vibration strength and touchpad edge gestures.",
                    "调整振动强度和边缘手势。"));
            TouchpadMenu.Build(touchpadSub);
        }

        if (TouchscreenController.IsSupported())
        {
            menu.AddItem(
                L.T("Сенсорный экран", "Touchscreen", "触摸屏"),
                ToggleTouchscreen,
                @checked: TouchscreenController.IsEnabled() == true,
                tooltip: L.T(
                    "Выключает сенсорный экран, чтобы случайные касания не мешали работе.",
                    "Turns the touchscreen off so accidental touches do not interfere.",
                    "关闭触摸屏，避免误触。"));
        }

        PowerUnlockMenu.Build(menu, UpdateTrayIcon);

        var displaySub = menu.AddSubMenu(
            L.T("Частота обновления", "Refresh rate", "刷新率"),
            L.T("Частота экрана при работе от батареи и от сети.",
                "Display refresh rate on battery and on AC power.",
                "设置电池供电和接通电源时的刷新率。"));
        RefreshRateMenu.Build(displaySub, () => _ = _refreshRate.ApplyAsync("menu"));

        if (ApplicationUpdateWatcher.Available is { } applicationUpdate)
        {
            var version = applicationUpdate.Version.ToString(3);
            menu.AddItem(
                L.T($"Обновить до {version}", $"Update to {version}", $"更新到 {version}"),
                () => InstallApplicationUpdate(applicationUpdate),
                tooltip: L.T(
                    $"Скачать и установить Honor PC Helper {version}. Приложение перезапустится.",
                    $"Download and install Honor PC Helper {version}. The app will restart.",
                    $"下载并安装 Honor PC Helper {version}，完成后程序会自动重启。"));
        }

        menu.AddItem(
            L.T("Драйвера", "Drivers", "驱动程序"),
            () => ShowDriverManager(),
            tooltip: L.T(
                "Проверка и установка драйверов и прошивок с сервера HONOR.",
                "Check and install drivers and firmware from HONOR.",
                "检查并安装荣耀驱动程序和固件。"));
        menu.AddSeparator();
        var honorServicesSub = menu.AddSubMenu(
            L.T("Службы HONOR", "HONOR services", "荣耀服务"),
            L.T("Отключение фоновых служб HONOR PC Manager, конфликтующих с этим приложением, вместе с их процессами.",
                "Disabling the background HONOR PC Manager services that conflict with this app, along with their processes.",
                "关闭与本程序冲突的荣耀电脑管家后台服务，并结束其残留进程。"));
        HonorServicesMenu.Build(honorServicesSub);
        menu.AddSeparator();
        menu.AddItem(
            L.T("Запускать вместе с Windows", "Start with Windows", "开机自启动"),
            ToggleStartup,
            @checked: StartupManager.IsEnabled);
        menu.AddItem(L.T("Выход", "Exit", "退出"), ExitThread);

        return menu;
    }

    private ControlPanelForm ShowControlPanel(int pageIndex = 0)
    {
        var form = Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault();
        if (form is null || form.IsDisposed)
        {
            // Окно строится заново - это единственный момент, когда смена темы
            // в системе может быть подхвачена без перезапуска приложения.
            if (AppTheme.SystemPrefersDark() != AppTheme.IsDark)
                AppTheme.Refresh();
            form = new ControlPanelForm(
                _backlightSchedule,
                ShowDriverManager,
                InstallApplicationUpdate,
                () => _ = _refreshRate.ApplyAsync("panel"),
                UpdateTrayIcon,
                // Смена темы: окно закрывается и строится заново теми же
                // фабриками, поэтому новые контролы берут уже новые цвета.
                index =>
                {
                    Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault()?.Close();
                    AppTheme.Refresh();
                    ShowControlPanel(index);
                });
            form.Show();
            form.SelectPage(pageIndex);
        }
        else
        {
            if (form.WindowState == FormWindowState.Minimized)
                form.WindowState = FormWindowState.Normal;
            form.Activate();
            form.BringToFront();
            form.SelectPage(pageIndex);
        }
        form.Activate();
        return form;
    }

    private DriverManagerForm ShowDriverManager()
    {
        var form = Application.OpenForms.OfType<DriverManagerForm>().FirstOrDefault();
        if (form is null || form.IsDisposed)
        {
            form = new DriverManagerForm(_driverComponents.Value);
            form.Show();
            form.Activate();
            form.BringToFront();
        }
        else
        {
            form.WindowState = FormWindowState.Normal;
            form.Activate();
            form.BringToFront();
        }
        return form;
    }

    /// <summary>
    /// Обновление из трея идёт через окно драйверов: там уже есть и строка
    /// приложения, и полоса загрузки, поэтому пункт меню открывает окно и
    /// сразу запускает установку.
    /// </summary>
    private void InstallApplicationUpdate(ApplicationUpdate update)
        => ShowDriverManager().RequestApplicationUpdate(update);

    private void OnApplicationUpdateChanged()
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(UpdateTrayIcon);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// Переключатель сенсорного экрана. Устройство выключается в дереве
    /// устройств, а это меняет состояние системы, поэтому команда уходит
    /// привилегированному экземпляру - как и остальные аппаратные настройки.
    /// </summary>
    private void ToggleTouchscreen()
    {
        var off = TouchscreenController.IsEnabled() != false;
        _ = HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunTouchscreenTaskAsync(off),
            "--set-touchscreen-off",
            off.ToString(),
            L.T("Не удалось запустить переключение сенсорного экрана.",
                "Could not start the touchscreen switch.",
                "无法切换触摸屏。"),
            () => ShowNotification(
                off
                    ? L.T("Сенсорный экран выключен", "Touchscreen is off", "触摸屏已关闭")
                    : L.T("Сенсорный экран включён", "Touchscreen is on", "触摸屏已开启")));
    }

    private void ToggleStartup()
    {
        try
        {
            StartupManager.SetEnabled(!StartupManager.IsEnabled);
        }
        catch (Exception exception)
        {
            MessageBox.Show(L.T(
                    $"Не удалось изменить автозапуск: {exception.Message}",
                    $"Failed to change startup setting: {exception.Message}",
                    $"无法修改开机自启动设置：{exception.Message}"),
                "Honor PC Helper", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowError(string message)
    {
        if (_disposed)
            return;

        AppLog.Error(message);
    }

    private async void ApplyPowerModeChange(bool enabled)
    {
        // async void: исключение отсюда завершило бы процесс.
        try
        {
            await ApplyPowerModeChangeCoreAsync(enabled);
        }
        catch (Exception exception)
        {
            AppLog.Error("Performance mode change failed", exception);
        }
    }

    private async Task ApplyPowerModeChangeCoreAsync(bool enabled)
    {
        if (_disposed)
        {
            // Нажатие не должно пережить приложение и всплыть карточкой позже.
            Interlocked.Exchange(ref _modeKeyNotificationPending, 0);
            return;
        }

        // Карточка нужна только на нажатие клавиши: при пробуждении и отказе
        // по политике режим меняется сам, и уведомление было бы ложным.
        var notify = Interlocked.Exchange(ref _modeKeyNotificationPending, 0) == 1;

        if (enabled && !PerformanceModePolicy.CanEnable(out var reason))
        {
            // Режим включил сам человек клавишами Fn+P, поэтому один запрос UAC
            // здесь допустим - но не после того, как он уже отказал.
            await DisablePerformanceModeAsync(Elevation.UnlessDeclined);
            ShowError(reason);
            // Отказ тоже виден: иначе клавиша молча не делает ничего.
            ShowNotification(reason);
            return;
        }

        UpdateTrayIcon();

        if (notify)
            ShowPerformanceModeNotification(enabled);
    }

    // Клавиша Fn+P. Режим включает прошивка, приложение приводит к нему систему
    // и показывает результат в своей карточке.
    private void HandlePowerModeKey(bool enabled)
    {
        if (_disposed)
            return;

        Interlocked.Exchange(ref _modeKeyNotificationPending, 1);
        HandlePowerModeChanged(enabled);
    }

    private void ShowPerformanceModeNotification(bool enabled)
        => ShowNotification(
            enabled
                ? L.T("Режим производительности включён",
                    "Performance mode is on",
                    "高性能模式已开启")
                : L.T("Режим производительности выключен",
                    "Performance mode is off",
                    "高性能模式已关闭"));

    private void HandlePowerModeChanged(bool enabled)
    {
        if (_disposed || _uiDispatcher.IsDisposed || _tooltipHandle == IntPtr.Zero)
        {
            // Флаг нажатия иначе остался бы висеть до следующей смены режима
            // и дал бы ложную карточку.
            Interlocked.Exchange(ref _modeKeyNotificationPending, 0);
            return;
        }

        try
        {
            _uiDispatcher.BeginInvoke(() => ApplyPowerModeChange(enabled));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private bool ShouldIgnoreBacklightEvent()
        => Environment.TickCount64 < Interlocked.Read(ref _suppressBacklightEventsUntil);

    // Вызывается из WndProc (UI-поток) при подключении/отключении HID-устройства.
    // Дебаунс таймером: система шлёт пачку событий на одно физическое подключение.
    private void OnHidDeviceChange(string devicePath)
    {
        if (_disposed || !TouchpadBrightnessService.IsSupportedDevicePath(devicePath))
            return;

        _deviceChangeTimer.Stop();
        _deviceChangeTimer.Start();
    }

    private void OnDeviceChangeTimerTick(object? sender, EventArgs eventArgs)
    {
        _deviceChangeTimer.Stop();
        if (_disposed)
            return;

        // Путь устройства, найденный до переподключения, больше не действителен.
        TouchpadVendorLink.InvalidateCache();
        _touchpadService.Restart();
        // Прошивка тачпада забывает свои настройки при переподключении.
        TouchpadHapticsController.Reapply();
        TouchpadGesturesController.Reapply();
    }

    // On modern standby (S0) systems the classic Resume power event is unreliable;
    // the display turning back on is the dependable wake signal.
    private void OnDisplayResume()
    {
        AppLog.Info("Display turned on, restoring keyboard backlight");
        RestoreAfterResume();
    }

    /// <summary>
    /// Общая часть пробуждения: питание, подсветка, индикаторы и частота экрана.
    /// Вызывается и по Resume, и по включению экрана; дебаунс общий, поэтому
    /// одно пробуждение не выполняет восстановление дважды.
    /// </summary>
    private void RestoreAfterResume()
    {
        if (_disposed)
            return;

        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastResumeRestore) < ResumeDebounceMilliseconds)
            return;

        Interlocked.Exchange(ref _lastResumeRestore, now);
        Interlocked.Exchange(ref _suppressBacklightEventsUntil, now + ResumeSettleMilliseconds);
        _ = _backlightSchedule.RestoreAfterResumeAsync();
        _ = _batteryProtection.RestoreAfterResumeAsync();
        TouchpadHapticsController.Reapply();
        TouchpadGesturesController.Reapply();
        // Индикатор микрофона прошивка после сна не восстанавливает.
        _ = Task.Run(_micMute.Sync);
        // Драйвер после пробуждения возвращает частоту по умолчанию, поэтому
        // режим экрана проверяется заново.
        _ = ApplyRefreshRateAfterResumeAsync();
    }

    private void HandleKeyboardBacklightChanged(KeyboardBacklightLevel level)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                HardwareSettings.KeyboardBacklight = level;
                _backlightSchedule.SetManualOverride();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    // Клавиша F7. Обращение к звуковому движку и к BIOS занимает заметное время,
    // а поток события WMI держать нельзя: он общий на все события прошивки.
    private void HandleMicMuteKey()
    {
        if (_disposed)
            return;

        _ = Task.Run(() =>
        {
            if (_micMute.Toggle() is { } muted)
                ShowMicrophoneNotification(muted);
        });
    }

    /// <summary>
    /// Лампочка на клавише видна только за клавиатурой, а сам звук пропадает
    /// молча, - поэтому о переключении, как и у камеры, сообщает уведомление
    /// оболочки.
    /// </summary>
    private void ShowMicrophoneNotification(bool muted)
    {
        ShowNotification(
            muted
                ? L.T("Микрофон выключен", "Microphone is off", "麦克风已关闭")
                : L.T("Микрофон включён", "Microphone is on", "麦克风已开启"));
    }

    // Клавиша F8. Запись в реестр и, при первом нажатии, запуск привилегированной
    // задачи - поток события WMI на это занимать нельзя.
    private void HandleCameraKey()
    {
        if (_disposed)
            return;

        _ = Task.Run(() =>
        {
            if (_cameraMute.Toggle() is { } off)
                ShowCameraNotification(off);
        });
    }

    /// <summary>
    /// Состояние камеры нигде не видно - ни лампочки на клавише, ни индикатора
    /// в системе, - поэтому о переключении сообщает уведомление оболочки.
    /// </summary>
    private void ShowCameraNotification(bool off)
    {
        ShowNotification(
            off
                ? L.T("Камера выключена", "Camera is off", "摄像头已关闭")
                : L.T("Камера включена", "Camera is on", "摄像头已开启"));
    }

    // Клавиша F3. Панель гасит и включает сама прошивка, и событие несёт уже
    // готовое состояние - отдельным кодом на выключение и на включение.
    // Приложению остаётся показать его: ни лампочки, ни индикатора в системе нет.
    private void HandleTouchpadChanged(bool disabled)
    {
        if (_disposed)
            return;

        AppLog.Info($"Touchpad {(disabled ? "disabled" : "enabled")} by F3 key");
        ShowNotification(
            disabled
                ? L.T("Тачпад выключен", "Touchpad is off", "触控板已关闭")
                : L.T("Тачпад включён", "Touchpad is on", "触控板已开启"));
    }

    // Клавиша Fn+R. Пока был установлен Honor PC Manager, частоту переключал
    // его OSD; после удаления клавиша молчит, поэтому выбор частоты повторён
    // здесь: следующая поддерживаемая частота в текущем разрешении, по кругу.
    private void HandleRefreshRateKey()
    {
        if (_disposed)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                if (RefreshRateController.Query() is not { } mode)
                    return;

                var rates = RefreshRateController.AvailableRates(mode);
                if (rates.Count < 2)
                    return;

                var next = rates.FirstOrDefault(rate => rate > mode.Hertz);
                if (next == 0)
                    next = rates[0];

                if (!RefreshRateController.TrySet(mode, next))
                {
                    AppLog.Error($"Refresh rate switch to {next} Hz by Fn+R failed at {mode.Width}x{mode.Height}");
                    return;
                }

                AppLog.Info($"Refresh rate {mode.Hertz} -> {next} Hz at {mode.Width}x{mode.Height} (Fn+R)");
                ShowNotification(L.T(
                    $"Частота обновления: {next} Гц",
                    $"Refresh rate: {next} Hz",
                    $"刷新率：{next} Hz"));
            }
            catch (Exception exception)
            {
                AppLog.Error("Refresh rate switch by Fn+R failed", exception);
            }
        });
    }

    // Клавиша F12. Открывает выделение области экрана - то же, что Win+Shift+S.
    // Запуск через оболочку может занять время, поэтому не в потоке события WMI.
    private void HandleScreenshotKey()
    {
        if (_disposed)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                using var _ = Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true });
            }
            catch (Exception exception)
            {
                AppLog.Error("Screen snip launch failed", exception);
            }
        });
    }

    // Уведомление показывает значок в трее, а он живёт в потоке интерфейса.
    // Сначала пробуется своя карточка: шарик оболочки не заменяет предыдущее
    // сообщение, а ставит его в очередь, и при частых нажатиях клавиш
    // микрофона и камеры второе уведомление опаздывало на несколько секунд.
    private void ShowNotification(string title)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;

                if (NotificationOverlay.TryPresent(title))
                    return;

                _notifyIcon.ShowBalloonTip(
                    NotificationTimeoutMilliseconds,
                    title,
                    string.Empty,
                    ToolTipIcon.Info);
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void OnTrayIconMouseMove(object? sender, MouseEventArgs eventArgs)
    {
        if (_disposed)
            return;

        try
        {
            _lastTrayMousePosition = Control.MousePosition;
            if (!_trayHoverTimer.Enabled)
                _trayHoverTimer.Start();
            UpdateTrayTooltip();
            _ = RefreshSensorsAsync();
        }
        catch (Exception exception)
        {
            AppLog.Error("Tray tooltip update failed", exception);
        }
    }

    private void OnTrayHoverTimerTick(object? sender, EventArgs eventArgs)
    {
        if (_disposed || Control.MousePosition != _lastTrayMousePosition)
        {
            _trayHoverTimer.Stop();
            return;
        }

        UpdateTrayTooltip();
        _ = RefreshSensorsAsync();
    }

    /// <summary>
    /// Пересобирает подсказку не чаще, чем раз в <see cref="TooltipMinIntervalMilliseconds"/>,
    /// и обращается к оболочке только когда текст действительно изменился.
    /// </summary>
    private void UpdateTrayTooltip(bool force = false)
    {
        if (_disposed)
            return;

        var now = Environment.TickCount64;
        if (!force && now - _lastTooltipUpdate < TooltipMinIntervalMilliseconds)
            return;

        _lastTooltipUpdate = now;
        var text = DiagnosticsService.BuildCompactToolTip();
        if (text == _tooltipCache)
            return;

        _tooltipCache = text;
        _notifyIcon.Text = text;
    }

    private async Task RefreshSensorsAsync()
    {
        if (_disposed || Environment.TickCount64 - Interlocked.Read(ref _lastSensorRefresh) < SensorRefreshIntervalMilliseconds
            || Interlocked.Exchange(ref _sensorRefreshInProgress, 1) != 0)
            return;

        Interlocked.Exchange(ref _lastSensorRefresh, Environment.TickCount64);
        try
        {
            if (!await PrivilegedHardware.TryReadSensorsTaskAsync() || _disposed || _uiDispatcher.IsDisposed)
                return;

            // Опрос заодно сверяет режим с прошивкой, поэтому обновляется и значок.
            _uiDispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                UpdateTrayTooltip(force: true);
                UpdateTrayIcon();
                // Окно не запускает свой опрос датчиков: оно использует уже
                // полученный снимок, поэтому лишнего запроса прав нет.
                foreach (var panel in Application.OpenForms.OfType<ControlPanelForm>())
                    panel.NotifySensorsRefreshed();
            });
        }
        catch (Exception exception)
        {
            AppLog.Error("Hardware sensor refresh failed", exception);
        }
        finally
        {
            Interlocked.Exchange(ref _sensorRefreshInProgress, 0);
        }
    }

    private void OnTrayIconMouseClick(object? sender, MouseEventArgs eventArgs)
    {
        if (_disposed)
            return;

        if (eventArgs.Button == MouseButtons.Right)
        {
            Action? action;
            using var menu = CreateMenu();
            var commandId = menu.Show(_window.Handle);
            HideNativeTooltip();
            action = menu.GetCallback(commandId);
            if (action is not null)
                _uiDispatcher.BeginInvoke(action);
        }
    }

    private void OnMenuTooltip(string? text)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        if (text == null)
        {
            HideNativeTooltip();
            return;
        }

        var mousePos = Control.MousePosition;
        var textPtr = System.Runtime.InteropServices.Marshal.StringToHGlobalUni(text);
        var previousText = _tooltipText;
        _tooltipText = textPtr;
        var ti = new NativeMethods.ToolInfo
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.ToolInfo>(),
            Flags = NativeMethods.TtfIdIsHwnd | NativeMethods.TtfTrack | NativeMethods.TtfAbsolute | NativeMethods.TtfTransparent,
            Window = _window.Handle,
            Id = _window.Handle,
            Text = textPtr
        };
        if (_tooltipAdded)
            NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmUpdateTipTextW, 0, ref ti);
        else
        {
            NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmAddToolW, 0, ref ti);
            _tooltipAdded = true;
        }
        var pos = ((mousePos.Y + 20) << 16) | ((mousePos.X + 16) & 0xFFFF);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmTrackPosition, 0, pos);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmTrackActivate, 1, ref ti);
        if (previousText != IntPtr.Zero)
            System.Runtime.InteropServices.Marshal.FreeHGlobal(previousText);
    }

    private void HideNativeTooltip()
    {
        if (_tooltipHandle == IntPtr.Zero || !_tooltipAdded)
            return;

        var ti = new NativeMethods.ToolInfo
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.ToolInfo>(),
            Flags = NativeMethods.TtfIdIsHwnd | NativeMethods.TtfTrack | NativeMethods.TtfAbsolute | NativeMethods.TtfTransparent,
            Window = _window.Handle,
            Id = _window.Handle,
            Text = _tooltipText
        };
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmTrackActivate, 0, ref ti);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmDelToolW, 0, ref ti);
        _tooltipAdded = false;
        if (_tooltipText != IntPtr.Zero)
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(_tooltipText);
            _tooltipText = IntPtr.Zero;
        }
    }

    private void OnUserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs eventArgs)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(UpdateTheme);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void UpdateTheme() => UpdateTrayIcon();

    private void UpdateTrayIcon()
    {
        // Отдельного значка у HUNTER нет: это тоже производительный режим.
        var icon = TrayIconFactory.Create(
            HardwareSettings.PerformanceModeActive || HardwareSettings.HunterModeActive,
            ApplicationUpdateWatcher.Available is not null);
        if (ReferenceEquals(icon, _trayIcon))
            return;

        _trayIcon = icon;
        _notifyIcon.Icon = icon;
    }

    private async void OnSystemPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs eventArgs)
    {
        // async void: любая ошибка регистрации или обновления значка не должна
        // доходить до верхнего уровня и ронять процесс.
        try
        {
            await OnSystemPowerModeChangedCoreAsync(eventArgs);
        }
        catch (Exception exception)
        {
            AppLog.Error("System power mode handling failed", exception);
        }
    }

    private async Task OnSystemPowerModeChangedCoreAsync(Microsoft.Win32.PowerModeChangedEventArgs eventArgs)
    {
        // Уход в сон и отключение зарядки человек с приложением не связывает:
        // окно UAC здесь недопустимо, режим снимается только через фоновую задачу.
        if (eventArgs.Mode == Microsoft.Win32.PowerModes.Suspend)
        {
            await DisablePerformanceModeAsync(Elevation.Never);
            return;
        }

        if (eventArgs.Mode == Microsoft.Win32.PowerModes.StatusChange)
        {
            if (HardwareSettings.PerformanceModeActive
                && !PerformanceModePolicy.CanEnable(out _))
            {
                await DisablePerformanceModeAsync(Elevation.Never);
            }

            // Отключение и подключение зарядки - единственный повод менять
            // частоту: в остальное время выбор человека не трогается.
            _ = _refreshRate.ApplyAsync("power");
            return;
        }

        if (eventArgs.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            HardwareSettings.PowerUnlock = false;
            HardwareSettings.PerformanceModeActive = false;
            HandlePowerModeChanged(false);
            // Та же восстановительная работа, что и по включению экрана, и с тем
            // же дебаунсом. Выполняется в потоке интерфейса: часть шагов трогает
            // устройства и значок, а событие питания приходит из другого потока.
            PostRestoreAfterResume();
        }
    }

    private void PostRestoreAfterResume()
    {
        try
        {
            _uiDispatcher.BeginInvoke(RestoreAfterResume);
        }
        catch (InvalidOperationException)
        {
            // Приложение уже закрывается.
        }
    }

    /// <summary>
    /// Вызывается из async void обработчиков, поэтому ошибки не выпускает:
    /// исключение оттуда завершило бы процесс.
    /// </summary>
    private async Task DisablePerformanceModeAsync(Elevation elevation)
    {
        if (!HardwareSettings.PerformanceModeActive)
            return;

        try
        {
            if (!await PrivilegedHardware.TryRunPowerUnlockTaskAsync(false, elevation))
                return;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not leave performance mode", exception);
            return;
        }
        HardwareSettings.PowerUnlock = false;
        HardwareSettings.PerformanceModeActive = false;
        HandlePowerModeChanged(false);
    }

    private sealed class MessageWindow : NativeWindow
    {
        private const int WmMenuSelect = 0x011F;
        private readonly Action<string?> _onTooltip;
        private readonly Action _onDisplayResume;
        private readonly Action<string> _onDeviceChange;

        internal MessageWindow(Action<string?> onTooltip,
            Action onDisplayResume, Action<string> onDeviceChange)
        {
            _onTooltip = onTooltip;
            _onDisplayResume = onDisplayResume;
            _onDeviceChange = onDeviceChange;
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == NativeMethods.WmPowerBroadcast
                && message.WParam.ToInt32() == NativeMethods.PbtPowerSettingChange
                && message.LParam != IntPtr.Zero)
            {
                var setting = System.Runtime.InteropServices.Marshal
                    .PtrToStructure<NativeMethods.PowerBroadcastSetting>(message.LParam);
                if (setting.PowerSetting == NativeMethods.GuidConsoleDisplayState && setting.Data == 1)
                    _onDisplayResume();
                base.WndProc(ref message);
                return;
            }
            if (message.Msg == NativeMethods.WmDeviceChange && message.LParam != IntPtr.Zero)
            {
                var eventType = (int)message.WParam.ToInt64();
                if (eventType is NativeMethods.DbtDeviceArrival or NativeMethods.DbtDeviceRemoveComplete
                    && System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, 4)
                        == NativeMethods.DbtDevTypDeviceInterface)
                {
                    var devicePath = System.Runtime.InteropServices.Marshal.PtrToStringUni(
                        message.LParam + NativeMethods.DevBroadcastNameOffset);
                    if (!string.IsNullOrEmpty(devicePath))
                        _onDeviceChange(devicePath);
                }
                base.WndProc(ref message);
                return;
            }
            if (message.Msg == WmMenuSelect)
            {
                var commandId = (int)(message.WParam.ToInt64() & 0xFFFF);
                var flags = (uint)((message.WParam.ToInt64() >> 16) & 0xFFFF);
                var menuHandle = message.LParam;
                if (menuHandle == IntPtr.Zero || commandId == 0xFFFF)
                    _onTooltip(null);
                else if ((flags & NativeMethods.MfPopup) != 0)
                    _onTooltip(NativePopupMenu.GetSubMenuTooltip(menuHandle, commandId));
                else
                    _onTooltip(NativePopupMenu.GetTooltip(commandId));
            }
            base.WndProc(ref message);
        }
    }

}
