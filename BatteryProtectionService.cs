using System.ComponentModel;

namespace HonorPCHelper;

/// <summary>
/// Пределы заряда живут в контроллере батареи, и после пробуждения - в первую
/// очередь после закрытия и открытия крышки - прошивка на части моделей
/// возвращает их к 0-100 %. Служба сверяет пороги с режимом, выбранным
/// в меню, и восстанавливает их, если EC их потерял.
///
/// Проверка идёт несколько раз: пороги сбрасываются не в момент пробуждения,
/// а через несколько секунд после него, когда EC заканчивает инициализацию.
///
/// Вторая работа службы - удержание уровня (пункт «Не разряжать до предела»).
/// На части моделей прошивка, найдя заряд выше верхнего порога, разряжает
/// батарею до него и только тогда переходит на адаптер. Поэтому при питании
/// от сети и заряде выше предела верхний порог ставится на HoldGap процентов
/// ниже текущего уровня: прошивка разряжает батарею только до него.
/// Порог нельзя ставить равным текущему заряду: MagicBook Pro 14 (BIOS 1.12)
/// после такой записи заряжает батарею до конца, поэтому результат каждой
/// записи проверяется. Как только заряд опускается до предела или адаптер
/// отключают, пороги режима возвращаются.
/// </summary>
internal sealed class BatteryProtectionService : IDisposable
{
    private const int CheckDelayMilliseconds = 3000;
    private const int CheckCount = 3;
    // Оболочка присылает несколько событий подряд, и сразу после первого
    // статус питания бывает ещё прежним.
    private const int PowerChangeDelayMilliseconds = 1500;
    private const int WaitForSyncSeconds = 3;
    // Удерживаемый уровень опускается только от саморазряда: чаще незачем.
    private static readonly TimeSpan HoldCheckInterval = TimeSpan.FromMinutes(5);
    // Насколько ниже текущего заряда ставится верхний порог удержания.
    internal const int HoldGap = 2;
    // Проверка результата записи: число проб и сколько проб подряд с зарядкой
    // выше удерживаемого уровня считаются отказом прошивки.
    private const int OutcomeCheckCount = 6;
    private const int OutcomeBadLimit = 2;
    private const double ChargingWatts = 1.0;

    private readonly SemaphoreSlim _sync = new(1, 1);
    // Запускается и останавливается из прохода по фону, и из меню, и при выходе.
    private readonly object _timerGate = new();
    private System.Threading.Timer? _holdTimer;
    private System.Threading.Timer? _outcomeTimer;
    // Пороги удержания сейчас в EC. Между пробуждениями их меняет только
    // эта служба, поэтому без внешнего повода пороги можно не перечитывать.
    private volatile bool _holdActive;
    // Верхний порог удержания или null, когда удержания нет.
    private int? _holdEnd;
    private int _outcomeTicks;
    private int _outcomeBad;
    // Сколько проб подряд не дали телеметрии: неизвестность нельзя считать
    // подтверждением, что зарядки нет.
    private int _outcomeUnknown;
    private bool _disposed;
    // -1 - повтор не запрошен; иначе - право, с которым его запросили.
    private int _rerunElevation = -1;
    private int _powerVersion;
    private int _powerCheckRunning;

    /// <summary>Период проверки результата записи удержания.</summary>
    internal TimeSpan OutcomeCheckInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Прошивка заряжает батарею выше удерживаемого уровня: приложение сняло
    /// удержание и выключило пункт. Аргумент - текст для человека.
    /// </summary>
    internal event Action<string>? HoldFailed;

    internal async Task RestoreAfterResumeAsync()
    {
        if (_disposed || HardwareSettings.PreferredBatteryProtection is null)
            return;

        // Восстановление идёт само по себе, без участия человека, поэтому оно
        // возможно только через фоновую задачу: показывать запрос UAC после
        // каждого открытия крышки нельзя.
        //
        // Проверка по событию питания может держать семафор пару секунд:
        // пропустить из-за неё контроль после пробуждения нельзя, ведь именно
        // он ловит пороги, сброшенные прошивкой.
        if (!PrivilegedHardware.AreTasksAvailable() || !await _sync.WaitAsync(TimeSpan.FromSeconds(WaitForSyncSeconds)))
            return;

        try
        {
            for (var attempt = 0; attempt < CheckCount && !_disposed; attempt++)
            {
                await Task.Delay(CheckDelayMilliseconds);
                if (_disposed)
                    return;

                try
                {
                    await EnforceOnceAsync(Elevation.Never, verify: true);
                }
                catch (Exception exception)
                {
                    AppLog.Error("Charge limit restore after resume failed", exception);
                }
            }
        }
        finally
        {
            _sync.Release();
        }
    }

    /// <summary>
    /// Один проход вне пробуждения: подключение или отключение зарядки,
    /// пункт меню, проверка удержания. Сверяет пороги в EC с теми, что должны
    /// быть сейчас, и записывает их, если они разошлись. Ошибок наружу не
    /// выпускает: вызывается из обработчиков событий.
    /// </summary>
    /// <param name="elevation">
    /// Interactive - действие человека: без фоновой задачи допустим запрос UAC.
    /// </param>
    /// <param name="verify">
    /// Перечитать EC, даже когда служба считает пороги верными. Нужно после
    /// пробуждения и при смене пункта меню: там EC мог измениться без службы.
    /// </param>
    /// <param name="verifyOnFlip">
    /// Читать EC и при смене состояния удержания. false оставляет событию
    /// питания прежний быстрый путь: сразу писать по текущему заряду, не
    /// тратя секунду на чтение, пока адаптер уже подключён.
    /// </param>
    internal async Task EnforceAsync(Elevation elevation, bool verify = false, bool verifyOnFlip = true)
    {
        if (_disposed)
            return;

        if (!await _sync.WaitAsync(0))
        {
            // Другой проход начался раньше и мог не увидеть новое состояние:
            // просим его повториться.
            if ((int)elevation > Volatile.Read(ref _rerunElevation))
                Interlocked.Exchange(ref _rerunElevation, (int)elevation);
            return;
        }

        try
        {
            var runElevation = elevation;
            var runVerify = verify;
            var runVerifyOnFlip = verifyOnFlip;
            while (!_disposed)
            {
                await EnforceOnceAsync(runElevation, runVerify, runVerifyOnFlip);

                var pending = Interlocked.Exchange(ref _rerunElevation, -1);
                if (pending < 0)
                    break;
                runElevation = (Elevation)Math.Max(pending, (int)elevation);
                runVerify = true;
                // Решение о чтении при смене состояния остаётся за исходным
                // вызовом: повтор лишь переигрывает проход с новым состоянием.
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Charge limit enforcement failed", exception);
        }
        finally
        {
            _sync.Release();
        }
    }

    /// <summary>
    /// Отключение или подключение зарядки. Оболочка присылает несколько событий
    /// подряд, а сразу после первого статус питания бывает ещё прежним, поэтому
    /// проверка откладывается и повторяется, если события пришли снова.
    /// </summary>
    internal void SchedulePowerCheck()
    {
        if (_disposed || !HardwareSettings.BatteryHoldAboveLimit)
            return;

        Interlocked.Increment(ref _powerVersion);
        if (Interlocked.Exchange(ref _powerCheckRunning, 1) != 0)
            return;
        _ = Task.Run(PowerCheckLoopAsync);
    }

    /// <summary>Сейчас в EC пороги удержания, а не пороги режима.</summary>
    internal bool IsHolding => _holdActive;

    /// <summary>
    /// Пороги, которые сейчас должны быть в EC: пороги режима, а при питании
    /// от сети и заряде выше предела - с верхним порогом удержания. null -
    /// режиму пороги не нужны (Disabled пишется своей командой).
    /// </summary>
    internal (int Start, int End)? Target(BatteryProtectionMode mode)
    {
        if (mode == BatteryProtectionMode.Disabled)
            return null;

        var (start, limit) = BatteryProtectionController.Thresholds(mode);
        if (!CanHold(limit, out var level))
            return (start, limit);

        // Уже установленное удержание не пересчитывается: иначе повторный выбор
        // того же режима опускал бы порог ещё на HoldGap.
        var end = _holdActive && _holdEnd is { } held && level <= held + HoldGap + 1 ? held : level - HoldGap;
        return (start, end);
    }

    /// <summary>Вызывается после успешной записи режима из меню.</summary>
    internal void NoteModeApplied(BatteryProtectionMode mode, (int Start, int End)? target)
    {
        HardwareSettings.BatteryProtection = mode;
        // Выбор человека нужен и после пробуждения: опрос датчиков перепишет
        // BatteryProtection тем, что осталось в EC.
        HardwareSettings.PreferredBatteryProtection = mode;

        var (_, limit) = BatteryProtectionController.Thresholds(mode);
        NoteApplied(mode, target is { End: var end } && end > limit ? end : null, written: true);
    }

    // Отдельно от SetHoldTimer: остановка нужна и тогда, когда удержания нет.
    private void SetTimer(bool hold)
    {
        if (hold)
            SetHoldTimer(true);
        else
            StopHoldTimer();
    }

    private async Task EnforceOnceAsync(Elevation elevation, bool verify, bool verifyOnFlip = true)
    {
        if (_disposed || HardwareSettings.PreferredBatteryProtection is not { } mode)
            return;

        var (start, limit) = BatteryProtectionController.Thresholds(mode);
        var wholeMode = mode == BatteryProtectionMode.Disabled;
        var level = 0;
        var hold = !wholeMode && CanHold(limit, out level);
        var end = hold ? level - HoldGap : limit;

        // Состояние не изменилось - EC можно не трогать, но только когда
        // проверка не требуется. При verify вызывающий ждёт сверку с тем, что
        // реально лежит в контроллере: прошивка могла потерять пороги, а
        // служба об этом не знает.
        var stateUnchanged = hold == _holdActive;
        // Чтение при смене состояния - отдельное решение. Событию питания
        // важнее записать пороги сразу: пока идёт чтение, адаптер уже
        // подключён, а в EC ещё старые пороги.
        var shouldRead = verify && (stateUnchanged || verifyOnFlip);
        if (!shouldRead)
        {
            if (stateUnchanged)
            {
                SetTimer(hold);
                return;
            }

            // Смена состояния без чтения: end посчитан по текущему заряду,
            // продолжать прежнее удержание из EC нечем.
            AppLog.Info($"Charge thresholds -> {start}–{end} ({(hold ? "hold" : mode.ToString())})");
        }
        else
        {
            // Читается и при неизменившемся состоянии: прошивка могла вернуть
            // свои пороги, не сообщив об этом.
            (int? Start, int? End) current;
            try
            {
                current = await ReadThresholdsAsync(elevation);
            }
            catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
            {
                // Пользователь закрыл запрос UAC.
                PrivilegedHardware.NoteElevationDeclined();
                return;
            }
            catch (ElevationHandledException)
            {
                return;
            }

            // Пока шло чтение, проверка результата могла выключить удержание.
            // Писать пороги удержания после этого нельзя: они снова его
            // включат при выключенном пункте.
            if (hold && !HardwareSettings.BatteryHoldAboveLimit)
            {
                hold = false;
                end = limit;
            }

            // Уже установленное удержание сохраняется, пока заряд не ушёл от него
            // далеко: после пробуждения или перезапуска приложения уровень не
            // нужно считать заново. Сначала берётся то, что помнит сама служба:
            // прошивка могла потерять пороги, и их не стоит опускать ещё ниже.
            // Порог выше нового удержания не даёт - его заменяет вычисленный.
            if (hold)
            {
                if (_holdActive && _holdEnd is { } held && level <= held + HoldGap + 1)
                    end = held;
                else if (current is (int currentStart, int currentEnd)
                    && currentStart == start
                    && currentEnd > limit
                    && level <= currentEnd + HoldGap + 1)
                    end = currentEnd;
            }

            if (current == ((int?, int?))(start, end))
            {
                NoteApplied(mode, hold ? end : null, written: false);
                return;
            }

            var from = current.Start is { } fromStart && current.End is { } fromEnd ? $"{fromStart}–{fromEnd}" : "?";
            AppLog.Info($"Charge thresholds {from} in EC differ from {start}–{end}, writing");
        }

        if (elevation == Elevation.Interactive)
        {
            Func<Task<bool>> run = wholeMode
                ? () => PrivilegedHardware.TryRunBatteryTaskAsync(mode)
                : () => PrivilegedHardware.TryRunBatteryThresholdsAsync(start, end);
            await HardwareCommand.ApplyAsync(
                run,
                wholeMode ? "--set-battery-mode" : "--set-battery-thresholds",
                wholeMode ? mode.ToString() : $"{start},{end}",
                L.T("Не удалось записать пороги заряда.",
                    "Could not write the charge thresholds.",
                    "无法写入充电阈值。"),
                () => NoteApplied(mode, hold ? end : null, written: true));
            // Пункт могли выключить, пока команда шла: вернуть пороги режима,
            // иначе в EC останутся пороги удержания при выключенном пункте.
            if (hold && !HardwareSettings.BatteryHoldAboveLimit)
                await PrivilegedHardware.TryRunBatteryThresholdsSilentlyAsync(start, limit);
            return;
        }

        var applied = wholeMode
            ? await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(mode)
            : await PrivilegedHardware.TryRunBatteryThresholdsSilentlyAsync(start, end);
        if (applied)
        {
            if (hold && !HardwareSettings.BatteryHoldAboveLimit)
            {
                AppLog.Info("Hold was disabled while its thresholds were being written; restoring mode thresholds");
                hold = false;
                end = limit;
                await PrivilegedHardware.TryRunBatteryThresholdsSilentlyAsync(start, limit);
            }
            NoteApplied(mode, hold ? end : null, written: true);
        }
        else
        {
            AppLog.Error($"Charge thresholds {start}–{end} were not applied: the privileged task is unavailable or did not respond");
        }
    }

    /// <summary>
    /// Удержание возможно, когда пункт включён, питание от сети и заряд выше
    /// предела больше чем на HoldGap: иначе новый порог не поднялся бы над
    /// пределом режима.
    /// </summary>
    private static bool CanHold(int limit, out int level)
    {
        level = 0;
        return HardwareSettings.BatteryHoldAboveLimit
               && TryGetPowerState(out var onAc, out level)
               && onAc
               && level - HoldGap > limit;
    }

    /// <summary>
    /// Источник питания и заряд в целых процентах. WinForms отдаёт заряд долей
    /// от 0.0 до 1.0, а 255 - «уровень неизвестен». false - уровень неизвестен.
    /// </summary>
    private static bool TryGetPowerState(out bool onAc, out int level)
    {
        var status = SystemInformation.PowerStatus;
        onAc = status.PowerLineStatus == PowerLineStatus.Online;
        var fraction = status.BatteryLifePercent;
        var known = fraction is >= 0 and < 255;
        level = known ? (int)Math.Round(fraction * 100) : 0;
        return known;
    }

    private void NoteApplied(BatteryProtectionMode mode, int? holdEnd, bool written)
    {
        // Опрос датчиков перепишет BatteryProtection тем, что осталось в EC;
        // здесь то же значение, но сразу.
        HardwareSettings.BatteryProtection = mode;
        // Пункт мог быть выключен, пока команда шла: тогда записанные пороги
        // удержания уже не должны считаться действующим удержанием.
        _holdEnd = HardwareSettings.BatteryHoldAboveLimit ? holdEnd : null;
        _holdActive = _holdEnd.HasValue;
        SetTimer(_holdActive);
        if (written && _holdActive)
            StartOutcomeCheck();
    }

    private void SetHoldTimer(bool hold)
    {
        lock (_timerGate)
        {
            if (!hold || _disposed)
                return;
            _holdTimer ??= new System.Threading.Timer(OnHoldTimer, null, HoldCheckInterval, HoldCheckInterval);
        }
    }

    private void StopHoldTimer()
    {
        lock (_timerGate)
        {
            _holdTimer?.Dispose();
            _holdTimer = null;
        }
    }

    private void OnHoldTimer(object? state) => _ = Task.Run(HoldCheckAsync);

    private async Task HoldCheckAsync()
    {
        if (_disposed)
            return;

        // Периодическая проверка перечитывает EC: прошивка могла вернуть пороги
        // к режиму или к 0-100 % без события пробуждения, и без чтения служба
        // об этом не узнает.
        await EnforceAsync(Elevation.Never, verify: true);
    }

    /// <summary>
    /// Проверка результата записи удержания. Выше удерживаемого уровня батарея
    /// при исправной прошивке только разряжается; зарядка там означает, что
    /// порог не подействовал.
    /// </summary>
    private void StartOutcomeCheck()
    {
        lock (_timerGate)
        {
            _outcomeTimer?.Dispose();
            if (_disposed)
                return;
            Interlocked.Exchange(ref _outcomeTicks, 0);
            Interlocked.Exchange(ref _outcomeBad, 0);
            Interlocked.Exchange(ref _outcomeUnknown, 0);
            _outcomeTimer = new System.Threading.Timer(OnOutcomeTick, null, OutcomeCheckInterval, OutcomeCheckInterval);
        }
    }

    private void StopOutcomeCheck()
    {
        lock (_timerGate)
        {
            _outcomeTimer?.Dispose();
            _outcomeTimer = null;
        }
    }

    private void OnOutcomeTick(object? state) => _ = Task.Run(OutcomeCheckAsync);

    private async Task OutcomeCheckAsync()
    {
        var holdEnd = _holdEnd;
        if (_disposed || !_holdActive || holdEnd is not { } end)
        {
            StopOutcomeCheck();
            return;
        }

        if (Interlocked.Increment(ref _outcomeTicks) > OutcomeCheckCount)
        {
            if (Volatile.Read(ref _outcomeUnknown) > 0)
                AppLog.Info("Charge hold outcome check finished without usable battery telemetry");
            StopOutcomeCheck();
            return;
        }

        var watts = DiagnosticsService.ReadBatteryPowerWatts();
        if (!TryGetPowerState(out _, out var level) || watts is null)
        {
            // Неизвестность - не подтверждение, что зарядки нет. Пробу
            // пропускаем, не сбрасывая счётчик подряд идущих отказов.
            if (Interlocked.Increment(ref _outcomeUnknown) == 1)
                AppLog.Info("Charge hold outcome cannot be verified: battery telemetry is unavailable");
            return;
        }
        Interlocked.Exchange(ref _outcomeUnknown, 0);

        if (watts is not > ChargingWatts || level <= end + 1)
        {
            Interlocked.Exchange(ref _outcomeBad, 0);
            return;
        }

        // Показания заряда в Windows и в прошивке расходятся на процент: одна
        // проба с зарядкой чуть выше порога может быть подзарядкой до самого
        // порога, поэтому отказ подтверждается двумя пробами подряд.
        if (Interlocked.Increment(ref _outcomeBad) < OutcomeBadLimit)
            return;

        await AbortHoldAsync(end, level);
    }

    /// <summary>
    /// Прошивка заряжает батарею выше удерживаемого уровня: пункт на этой
    /// модели не работает. Пороги режима возвращаются, а пункт выключается,
    /// чтобы следующее подключение адаптера не повторило зарядку.
    /// </summary>
    private async Task AbortHoldAsync(int holdEnd, int level)
    {
        AppLog.Error($"Firmware charges above the held level {holdEnd} (level {level}), turning the hold off");
        StopOutcomeCheck();
        StopHoldTimer();
        HardwareSettings.BatteryHoldAboveLimit = false;
        // Снимаем состояние сразу, не дожидаясь семафора: проход, который уже
        // читает EC, не должен снова включить удержание после этой точки.
        _holdEnd = null;
        _holdActive = false;

        var restored = false;
        if (await _sync.WaitAsync(TimeSpan.FromSeconds(WaitForSyncSeconds)))
        {
            try
            {
                if (HardwareSettings.PreferredBatteryProtection is { } mode && mode != BatteryProtectionMode.Disabled)
                {
                    var (start, end) = BatteryProtectionController.Thresholds(mode);
                    await PrivilegedHardware.TryRunBatteryThresholdsSilentlyAsync(start, end);
                }
                restored = true;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not restore charge thresholds after a failed hold", exception);
            }
            finally
            {
                _sync.Release();
            }
        }

        if (!restored)
        {
            // Проход с чтением EC может держать семафор дольше трёх секунд.
            // Состояние уже снято; пороги режима восстановит сверка ниже.
            AppLog.Error("Charge thresholds after a failed hold are still pending: the service is busy");
        }

        // Сверка после снятия: если проход успел записать пороги удержания
        // уже после выключения пункта, она вернёт пороги режима. Если семафор
        // занят, EnforceAsync попросит текущий проход повториться.
        _ = Task.Run(() => EnforceAsync(Elevation.Never, verify: true));

        try
        {
            HoldFailed?.Invoke(L.T(
                "Удержание заряда выключено: прошивка продолжает заряжать батарею",
                "Charge hold turned off: the firmware keeps charging the battery",
                "已关闭“高于上限时不放电”：固件仍在给电池充电"));
        }
        catch (Exception exception)
        {
            AppLog.Error("Charge hold failure notice failed", exception);
        }
    }

    private async Task PowerCheckLoopAsync()
    {
        var seen = 0;
        try
        {
            do
            {
                seen = Volatile.Read(ref _powerVersion);
                await Task.Delay(PowerChangeDelayMilliseconds);
                // Сверка нужна, когда флаг удержания не изменился: прошивка
                // могла вернуть свои пороги, не сообщив об этом. При смене
                // состояния пишем сразу, не читая EC: адаптер уже подключён.
                await EnforceAsync(Elevation.Never, verify: true, verifyOnFlip: false);
            } while (!_disposed && Volatile.Read(ref _powerVersion) != seen);
        }
        finally
        {
            var seenAgain = Volatile.Read(ref _powerVersion);
            Interlocked.Exchange(ref _powerCheckRunning, 0);
            // Событие пришло в последний момент и увидело занятую проверку.
            if (!_disposed && seenAgain != seen)
                SchedulePowerCheck();
        }
    }

    /// <summary>
    /// Пороги из EC; (null, null), если опрос не удался - тогда настройку
    /// имеет смысл применить заново, а не считать её уцелевшей.
    /// </summary>
    private static async Task<(int? Start, int? End)> ReadThresholdsAsync(Elevation elevation)
    {
        var read = elevation == Elevation.Interactive
            ? await PrivilegedHardware.TryReadSensorsTaskAsync(elevation)
            : await PrivilegedHardware.TryReadSensorsSilentlyAsync();
        if (!read || !HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var snapshot))
            return (null, null);

        return (snapshot.ChargeStart, snapshot.ChargeEnd);
    }

    public void Dispose()
    {
        _disposed = true;
        StopHoldTimer();
        StopOutcomeCheck();

        // Удержание не должно пережить приложение: без него пороги не вернутся
        // к режиму после отключения адаптера, и следующее подключение зарядило
        // бы батарею выше предела. Фоновая задача обычно отвечает за секунду,
        // дольше закрывать приложение из-за неё незачем.
        if (_holdActive)
        {
            var restore = Task.Run(RestoreNormalBeforeExitAsync);
            restore.Wait(TimeSpan.FromSeconds(3));
        }
        // Семафор не освобождается: в этот момент проход может ещё
        // выполняться и его finally вызовет Release.
    }

    private async Task RestoreNormalBeforeExitAsync()
    {
        await _sync.WaitAsync();
        try
        {
            if (HardwareSettings.PreferredBatteryProtection is { } mode)
            {
                var (start, end) = BatteryProtectionController.Thresholds(mode);
                await PrivilegedHardware.TryRunBatteryThresholdsSilentlyAsync(start, end);
                _holdEnd = null;
                _holdActive = false;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not restore charge thresholds before exit", exception);
        }
        finally
        {
            _sync.Release();
        }
    }
}
