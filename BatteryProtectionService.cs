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
/// батарею до него и только тогда переходит на адаптер; на самом пороге она
/// уровень держит. Поэтому при питании от сети и заряде выше предела верхний
/// порог поднимается до текущего уровня: батарея не заряжается и не
/// разряжается. Как только заряд опускается до предела или адаптер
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

    private readonly SemaphoreSlim _sync = new(1, 1);
    // Запускается и останавливается из прохода по фону, и из меню, и при выходе.
    private readonly object _timerGate = new();
    private System.Threading.Timer? _holdTimer;
    // Пороги удержания сейчас в EC. Между пробуждениями их меняет только
    // эта служба, поэтому без внешнего повода пороги можно не перечитывать.
    private volatile bool _holdActive;
    private bool _disposed;
    // -1 - повтор не запрошен; иначе - право, с которым его запросили.
    private int _rerunElevation = -1;
    private int _powerVersion;
    private int _powerCheckRunning;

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
    internal async Task EnforceAsync(Elevation elevation, bool verify = false)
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
            while (!_disposed)
            {
                await EnforceOnceAsync(runElevation, runVerify);

                var pending = Interlocked.Exchange(ref _rerunElevation, -1);
                if (pending < 0)
                    break;
                runElevation = (Elevation)Math.Max(pending, (int)elevation);
                runVerify = true;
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
    /// от сети и заряде выше предела - с верхним порогом, поднятым до текущего
    /// уровня. null - режиму пороги не нужны (Disabled пишется своей командой).
    /// </summary>
    internal (int Start, int End)? Target(BatteryProtectionMode mode)
    {
        if (mode == BatteryProtectionMode.Disabled)
            return null;

        var (start, end) = BatteryProtectionController.Thresholds(mode);
        return (start, NeedsHold(end) ? Level() : end);
    }

    /// <summary>Вызывается после успешной записи режима из меню.</summary>
    internal void NoteModeApplied(BatteryProtectionMode mode, (int Start, int End)? target)
    {
        HardwareSettings.BatteryProtection = mode;
        // Выбор человека нужен и после пробуждения: опрос датчиков перепишет
        // BatteryProtection тем, что осталось в EC.
        HardwareSettings.PreferredBatteryProtection = mode;

        var (_, limit) = BatteryProtectionController.Thresholds(mode);
        var hold = target is { End: var end } && end > limit;
        _holdActive = hold;
        SetTimer(hold);
    }

    // Отдельно от SetHoldTimer: остановка нужна и тогда, когда удержания нет.
    private void SetTimer(bool hold)
    {
        if (hold)
            SetHoldTimer(true);
        else
            StopHoldTimer();
    }

    private async Task EnforceOnceAsync(Elevation elevation, bool verify)
    {
        if (_disposed || HardwareSettings.PreferredBatteryProtection is not { } mode)
            return;

        var (start, limit) = BatteryProtectionController.Thresholds(mode);
        var wholeMode = mode == BatteryProtectionMode.Disabled;
        var hold = !wholeMode && NeedsHold(limit);
        var target = (Start: start, End: hold ? Level() : limit);

        if (!verify && hold == _holdActive)
        {
            SetTimer(hold);
            return;
        }

        if (verify)
        {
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

            if (current == ((int?, int?))target)
            {
                NoteApplied(mode, hold);
                return;
            }

            var from = current.Start is { } fromStart && current.End is { } fromEnd ? $"{fromStart}–{fromEnd}" : "?";
            AppLog.Info($"Charge thresholds {from} in EC differ from {start}–{target.End}, writing");
        }
        // Без проверки EC не перечитывается: служба уже знает, что пороги
        // разошлись, а каждая секунда чтения - это секунда разряда батареи
        // после подключения адаптера.
        else
        {
            AppLog.Info($"Charge thresholds -> {start}–{target.End} ({(hold ? "hold" : mode.ToString())})");
        }

        if (elevation == Elevation.Interactive)
        {
            Func<Task<bool>> run = wholeMode
                ? () => PrivilegedHardware.TryRunBatteryTaskAsync(mode)
                : () => PrivilegedHardware.TryRunBatteryThresholdsAsync(target.Start, target.End);
            await HardwareCommand.ApplyAsync(
                run,
                wholeMode ? "--set-battery-mode" : "--set-battery-thresholds",
                wholeMode ? mode.ToString() : $"{target.Start},{target.End}",
                L.T("Не удалось записать пороги заряда.",
                    "Could not write the charge thresholds.",
                    "无法写入充电阈值。"),
                () => NoteApplied(mode, hold));
            return;
        }

        var applied = wholeMode
            ? await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(mode)
            : await PrivilegedHardware.TryRunBatteryThresholdsSilentlyAsync(target.Start, target.End);
        if (applied)
            NoteApplied(mode, hold);
    }

    private static bool NeedsHold(int limit)
        => HardwareSettings.BatteryHoldAboveLimit
           && TryGetPowerState(out var onAc, out var level)
           && onAc && level > limit;

    // Вызывается только после NeedsHold, то есть когда уровень известен.
    private static int Level() => TryGetPowerState(out _, out var level) ? level : 0;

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

    private void NoteApplied(BatteryProtectionMode mode, bool hold)
    {
        // Опрос датчиков перепишет BatteryProtection тем, что осталось в EC;
        // здесь то же значение, но сразу.
        HardwareSettings.BatteryProtection = mode;
        _holdActive = hold;
        SetTimer(hold);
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

        await EnforceAsync(Elevation.Never);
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
                await EnforceAsync(Elevation.Never);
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
