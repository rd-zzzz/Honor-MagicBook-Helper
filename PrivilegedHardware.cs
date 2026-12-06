using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace HonorPCHelper;

/// <summary>
/// Можно ли ради команды показать запрос UAC, если фоновая задача ещё
/// не зарегистрирована или указывает на прежний путь приложения.
/// </summary>
internal enum Elevation
{
    /// <summary>Команда идёт только через задачу: её не инициировал человек.</summary>
    Never,

    /// <summary>
    /// Запрос допустим, пока человек не отклонил его в этом сеансе: иначе
    /// фоновые действия - опрос датчиков при наведении на значок - показывали
    /// бы окно UAC снова и снова.
    /// </summary>
    UnlessDeclined,

    /// <summary>Действие пользователя: спросить можно всегда.</summary>
    Interactive
}

/// <summary>
/// Привилегированный экземпляр выполнил команду, но оборудование её отклонило.
/// Сообщение - то, что записал привилегированный экземпляр.
/// </summary>
internal sealed class PrivilegedCommandException(string message) : InvalidOperationException(message);

/// <summary>
/// Запасной экземпляр с UAC уже выполнил команду и сам показал пользователю
/// результат; повторный запрос прав не нужен.
/// </summary>
internal sealed class ElevationHandledException : Exception;

/// <summary>
/// Слот команды занят чужой командой или был подменён во время ожидания.
/// Действие из меню сообщает об этом человеку сразу, вместо того чтобы
/// молча ждать тайм-аут и уходить за UAC.
/// </summary>
internal sealed class HardwareCommandBusyException(string message) : InvalidOperationException(message);

internal static class PrivilegedHardware
{
    private const string TaskName = "Honor PC Helper Privileged Hardware";
    private const char CommandSeparator = '\u001F';
    private const string BacklightStateArgument = "--apply-keyboard-backlight-state";
    private const string BatteryThresholdsArgument = "--apply-battery-thresholds";
    // Задача запускается планировщиком, а не сразу: на этой машине первый
    // запуск после замены exe и запуск сразу после выхода из сна занимали
    // около десяти секунд. Десятисекундного ожидания не хватало - команда
    // помечалась как непринятая, и вызывающий уходил за UAC, хотя задача
    // её всё-таки брала.
    private const int PickupTimeoutMilliseconds = 15_000;
    // Задача ограничена минутой; самая долгая команда - отключение
    // ограничения заряда с секундной паузой - укладывается с запасом.
    private const int ResultTimeoutMilliseconds = 30_000;
    private static readonly object RunLock = new();

    // Человек закрыл запрос UAC. Фоновые действия больше не спрашивают
    // до конца сеанса; действия из меню спрашивают по-прежнему.
    private static volatile bool _elevationDeclined;

    // Проверка задачи создаёт COM-объект планировщика и стоит десятки
    // миллисекунд, а команда уходит на каждое изменение настройки и на каждый
    // опрос датчиков. Результат кэшируется и сбрасывается, как только запуск
    // задачи не удался, - тогда следующая попытка проверит регистрацию заново.
    private static volatile bool _tasksVerified;
    private static bool _taskMismatchReported;

    internal static void EnsureRegistered()
    {
        dynamic? service = null;
        dynamic? folder = null;
        dynamic? definition = null;
        dynamic? action = null;
        try
        {
            service = CreateService();
            folder = service.GetFolder("\\");
            definition = service.NewTask(0);
            definition.RegistrationInfo.Description = "Honor PC Helper privileged hardware control";
            definition.Principal.UserId = WindowsIdentity.GetCurrent().Name;
            definition.Principal.LogonType = 3;
            definition.Principal.RunLevel = 1;
            definition.Settings.Enabled = true;
            definition.Settings.AllowDemandStart = true;
            definition.Settings.DisallowStartIfOnBatteries = false;
            definition.Settings.StopIfGoingOnBatteries = false;
            definition.Settings.ExecutionTimeLimit = "PT1M";

            action = definition.Actions.Create(0);
            action.Path = GetExecutablePath();
            action.Arguments = "--run-pending-hardware-command";
            folder.RegisterTaskDefinition(TaskName, definition, 6, null, null, 3, null);
            _tasksVerified = true;
            // Задача теперь наша: если её снова перехватит другая сборка,
            // об этом стоит написать ещё раз.
            _taskMismatchReported = false;
        }
        finally
        {
            Release(action);
            Release(definition);
            Release(folder);
            Release(service);
        }
    }

    internal static bool AreTasksAvailable()
    {
        if (_tasksVerified)
            return true;

        dynamic? service = null;
        dynamic? folder = null;
        dynamic? task = null;
        dynamic? definition = null;
        dynamic? action = null;
        try
        {
            service = CreateService();
            folder = service.GetFolder("\\");
            task = folder.GetTask(TaskName);
            definition = task.Definition;
            action = definition.Actions.Item(1);
            var executablePath = Convert.ToString(action.Path);
            _tasksVerified = !string.IsNullOrWhiteSpace(executablePath)
                && File.Exists(executablePath)
                && string.Equals(Path.GetFullPath(executablePath), Path.GetFullPath(GetExecutablePath()), StringComparison.OrdinalIgnoreCase)
                && string.Equals(Convert.ToString(action.Arguments)?.Trim(), "--run-pending-hardware-command", StringComparison.Ordinal);
            if (!_tasksVerified)
            {
                // Без этой строки в журнале оставалось только «задача недоступна»,
                // и причину приходилось искать вручную: чаще всего задача
                // осталась от другой сборки, потому что её перерегистрировал
                // последний запуск с повышением прав.
                ReportTaskMismatch(executablePath);
            }
            return _tasksVerified;
        }
        catch
        {
            return false;
        }
        finally
        {
            Release(action);
            Release(definition);
            Release(task);
            Release(folder);
            Release(service);
        }
    }

    /// <summary>
    /// Объясняет в журнале, почему задача считается недоступной. Пишется один
    /// раз за запуск: проверка вызывается на каждом опросе датчиков, и без
    /// флага журнал забивался бы одинаковыми строками.
    /// </summary>
    private static void ReportTaskMismatch(string? registeredPath)
    {
        if (_taskMismatchReported)
            return;
        _taskMismatchReported = true;

        var expected = GetExecutablePath();
        if (string.IsNullOrWhiteSpace(registeredPath))
            AppLog.Error($"Privileged task '{TaskName}' has no executable path; expected {expected}");
        else if (!File.Exists(registeredPath))
            AppLog.Error($"Privileged task '{TaskName}' points to a missing file: {registeredPath}; expected {expected}");
        else if (!string.Equals(Path.GetFullPath(registeredPath), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
            AppLog.Error(
                $"Privileged task '{TaskName}' points to another build: {registeredPath}; expected {expected}. " +
                "Hardware changes will fall back to an elevation prompt until the task is registered from this executable.");
        else
            AppLog.Error($"Privileged task '{TaskName}' has unexpected arguments.");
    }

    internal static void RemoveRegistered()
    {
        dynamic? service = null;
        dynamic? folder = null;
        try
        {
            service = CreateService();
            folder = service.GetFolder("\\");
            _tasksVerified = false;
            DeleteTask(folder, TaskName);
            DeleteTask(folder, "Honor PC Helper Hardware Command");
            DeleteTask(folder, "Honor PC Helper Hardware Settings");
        }
        finally
        {
            Release(folder);
            Release(service);
        }
    }

    internal static bool TryRunGrantBrightnessAccessTask()
        => TryRunTask(Elevation.UnlessDeclined, "--grant-brightness-access", "1");

    internal static bool TryRunCameraTask(bool off)
        => TryRunTask(Elevation.Interactive, "--apply-camera-off", off.ToString());

    internal static bool TryRunGrantCameraAccessTask(Elevation elevation)
        => TryRunTask(elevation, "--grant-camera-access", "1");

    internal static Task<bool> TryRunBacklightTaskAsync(
        KeyboardBacklightLevel level, Elevation elevation = Elevation.Interactive)
        => Task.Run(() => TryRunTask(elevation, "--apply-keyboard-backlight", level.ToString()));

    internal static Task<bool> TryRunBacklightTimeoutTaskAsync(ushort seconds)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-keyboard-backlight-timeout", seconds.ToString()));

    internal static Task<bool> TryRunBatteryTaskAsync(BatteryProtectionMode mode)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-battery-mode", mode.ToString()));

    /// <summary>Произвольная пара порогов: удержание уровня пишет в EC не режим.</summary>
    internal static Task<bool> TryRunBatteryThresholdsAsync(int start, int end)
        => Task.Run(() => TryRunTask(Elevation.Interactive, BatteryThresholdsArgument, $"{start},{end}"));

    internal static Task<bool> TryRunPowerUnlockTaskAsync(bool enabled, Elevation elevation = Elevation.Interactive)
        => Task.Run(() => TryRunTask(elevation, "--apply-power-unlock", enabled.ToString()));

    internal static Task<bool> TryRunTouchscreenTaskAsync(bool off)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-touchscreen-off", off.ToString()));

    internal static Task<bool> TryRunHonorServicesTaskAsync(bool enabled)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-honor-services", enabled.ToString()));

    internal static Task<bool> TryRunHonorSecuritySdkTaskAsync(bool enabled)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-honor-security-sdk", enabled.ToString()));

    internal static Task<bool> TryReadSensorsTaskAsync()
        => Task.Run(() => TryReadSensorsTask(Elevation.UnlessDeclined));

    internal static Task<bool> TryReadSensorsTaskAsync(Elevation elevation)
        => Task.Run(() => TryReadSensorsTask(elevation));

    /// <summary>
    /// Восстановление настроек после пробуждения человек не инициировал,
    /// поэтому окно UAC там недопустимо: без установленной фоновой задачи
    /// команда просто не выполняется.
    /// </summary>
    internal static Task<bool> TryRunBatteryTaskSilentlyAsync(BatteryProtectionMode mode)
        => Task.Run(() => TryRunTask(Elevation.Never, "--apply-battery-mode", mode.ToString()));

    internal static Task<bool> TryRunBatteryThresholdsSilentlyAsync(int start, int end)
        => Task.Run(() => TryRunTask(Elevation.Never, BatteryThresholdsArgument, $"{start},{end}"));

    /// <summary>
    /// Уровень и таймаут подсветки одной командой: после пробуждения их
    /// переприменяют несколько раз подряд, и каждая отдельная команда стоила бы
    /// ещё одного запуска привилегированного экземпляра.
    /// </summary>
    internal static Task<bool> TryRunBacklightStateTaskSilentlyAsync(KeyboardBacklightLevel level, ushort seconds)
        => Task.Run(() => TryRunTask(Elevation.Never, BacklightStateArgument, $"{level},{seconds}"));

    internal static Task<bool> TryReadSensorsSilentlyAsync()
        => Task.Run(() => TryReadSensorsTask(Elevation.Never));

    /// <summary>Запоминает отказ от UAC, чтобы фоновые действия больше не спрашивали.</summary>
    internal static void NoteElevationDeclined() => _elevationDeclined = true;

    private static bool TryReadSensorsTask(Elevation elevation)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (!TryRunTask(elevation, "--read-sensors", requestId))
            return false;

        return WaitFor(
            () => HardwareSettings.SensorSnapshot?.StartsWith(requestId + '|', StringComparison.Ordinal) == true,
            5000);
    }

    /// <summary>
    /// Ждёт результата привилегированного экземпляра. Пауза начинается с пяти
    /// миллисекунд и растёт до пятидесяти: обычный ответ приходит почти сразу,
    /// и фиксированный шаг в 50 мс заметно задерживал бы применение настройки.
    /// </summary>
    private static bool WaitFor(Func<bool> completed, int timeoutMilliseconds)
    {
        var deadline = Environment.TickCount64 + timeoutMilliseconds;
        var delay = 5;
        while (true)
        {
            if (completed())
                return true;
            if (Environment.TickCount64 >= deadline)
                return false;
            Thread.Sleep(delay);
            if (delay < 50)
                delay *= 2;
        }
    }

    /// <summary>
    /// Точка входа фоновой задачи. Команда лежит в реестре вместе с номером
    /// запроса, и по этому же номеру вызывающий находит итог: иначе отказ BIOS
    /// выглядел бы для меню как успех - оно видело бы только, что команду забрали.
    /// </summary>
    internal static int RunPendingCommand()
    {
        var command = HardwareSettings.PendingHardwareCommand;
        if (string.IsNullOrEmpty(command))
        {
            // Задача успела стартовать уже после того, как вызывающий сдался и снял команду.
            AppLog.Error("Privileged instance found no pending command");
            return 2;
        }

        HardwareSettings.PendingHardwareCommand = null;
        var parts = command.Split(CommandSeparator);
        if (parts.Length != 3)
        {
            AppLog.Error($"Malformed pending hardware command: {command}");
            return 2;
        }

        var (requestId, argument, value) = (parts[0], parts[1], parts[2]);
        try
        {
            var exitCode = Execute(argument, value) ? 0 : 2;
            HardwareSettings.HardwareCommandResult = string.Join(CommandSeparator, requestId, exitCode);
            return exitCode;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Privileged hardware command failed: {argument} {value}", exception);
            HardwareSettings.HardwareCommandResult = string.Join(CommandSeparator, requestId, 1, exception.Message);
            return 1;
        }
    }

    /// <summary>Выполняет команду; false - команда или её значение не разобраны.</summary>
    private static bool Execute(string argument, string value)
    {
        switch (argument)
        {
            case "--apply-keyboard-backlight" when Enum.TryParse<KeyboardBacklightLevel>(value, true, out var level):
                new KeyboardBacklightController().SetLevel(level);
                return true;
            case "--apply-keyboard-backlight-timeout" when ushort.TryParse(value, out var seconds):
                new KeyboardBacklightController().SetTimeout(seconds);
                return true;
            case BacklightStateArgument when TryParseBacklightState(value, out var stateLevel, out var stateSeconds):
                new KeyboardBacklightController().SetState(stateLevel, stateSeconds);
                return true;
            case "--apply-battery-mode" when Enum.TryParse<BatteryProtectionMode>(value, true, out var mode):
                new BatteryProtectionController().SetMode(mode);
                return true;
            case BatteryThresholdsArgument when BatteryProtectionController.TryParseThresholds(value, out var start, out var end):
                new BatteryProtectionController().SetThresholds(start, end);
                return true;
            case "--apply-power-unlock" when bool.TryParse(value, out var enabled):
                new PowerUnlockController().SetEnabled(enabled);
                return true;
            case "--apply-camera-off" when bool.TryParse(value, out var cameraOff):
                CameraMuteController.SetCameraOff(cameraOff);
                return true;
            case "--apply-touchscreen-off" when bool.TryParse(value, out var touchscreenOff):
                TouchscreenController.SetOff(touchscreenOff);
                return true;
            case "--apply-honor-services" when bool.TryParse(value, out var honorServicesEnabled):
                // Итог важен: если хоть один процесс PC Manager пережил попытку,
                // меню не должно показывать "отключено".
                return HonorServicesController.SetEnabled(honorServicesEnabled);
            case "--apply-honor-security-sdk" when bool.TryParse(value, out var securitySdkEnabled):
                return HonorServicesController.SetSecuritySdkEnabled(securitySdkEnabled);
            case "--grant-brightness-access":
                HonorAcpiDirect.GrantAccess();
                return true;
            case "--grant-camera-access":
                CameraMuteController.GrantAccess();
                return true;
            case "--read-sensors":
                HardwareSensorController.ReadAndStore(value);
                return true;
            default:
                return false;
        }
    }

    private static bool TryParseBacklightState(string value, out KeyboardBacklightLevel level, out ushort seconds)
    {
        level = default;
        seconds = 0;
        var separator = value.IndexOf(',');
        return separator > 0
            && Enum.TryParse(value.AsSpan(0, separator), true, out level)
            && ushort.TryParse(value.AsSpan(separator + 1), out seconds);
    }

    /// <summary>
    /// Отдаёт команду фоновой задаче и ждёт её итога. true - команда выполнена;
    /// false - задача недоступна или не ответила. Если привилегированный
    /// экземпляр команду выполнил, а оборудование её отклонило, бросает
    /// <see cref="PrivilegedCommandException"/>: повторять её через UAC незачем.
    ///
    /// Слот PendingHardwareCommand - одно значение в реестре, а не очередь,
    /// поэтому своя команда никогда не пишется поверх чужой: перед записью
    /// слот проверяется на пустоту, после записи значение перечитывается,
    /// а признаком получения считается не "слот опустел", а "слот больше
    /// не содержит нашу команду". Занятый или подменённый слот даёт
    /// <see cref="HardwareCommandBusyException"/> для действия из меню; фоновые
    /// шаги (сенсоры, восстановление после пробуждения) пропускаются молча -
    /// их данные обновятся сами.
    /// </summary>
    private static bool TryRunTask(Elevation elevation, string argument, string value)
    {
        lock (RunLock)
        {
            if (!AreTasksAvailable())
                return CanElevate(elevation) && RunElevatedAndInstall(argument, value);

            var requestId = Guid.NewGuid().ToString("N");
            var command = string.Join(CommandSeparator, requestId, argument, value);
            if (!TryReserveSlot(command, elevation))
                return false;

            dynamic? service = null;
            dynamic? folder = null;
            dynamic? task = null;
            dynamic? runningTask = null;
            try
            {
                service = CreateService();
                folder = service.GetFolder("\\");
                task = folder.GetTask(TaskName);
                HardwareSettings.HardwareCommandResult = null;
                runningTask = task.Run(null);

                if (!WaitForPickup(command, elevation))
                    return false;
            }
            catch (HardwareCommandBusyException)
            {
                // Слот подменили во время ожидания: это не отказ задачи,
                // и уходить за UAC отсюда нельзя.
                throw;
            }
            catch (ElevationHandledException)
            {
                // Привилегированный экземпляр уже показал результат пользователю;
                // повторять команду через UAC нельзя.
                throw;
            }
            catch (Exception exception)
            {
                _tasksVerified = false;
                AppLog.Error($"Could not run privileged hardware command: {argument} {value}", exception);
                return false;
            }
            finally
            {
                ReleasePendingCommand(requestId);
                Release(runningTask);
                Release(task);
                Release(folder);
                Release(service);
            }

            return WaitForResult(requestId, argument, elevation);
        }
    }

    /// <summary>
    /// Занимает слот, только если он пуст. Чужую команду не трогаем: она либо
    /// ещё не забрана задачей, либо записана снаружи. Сразу после записи
    /// значение перечитывается - окно между проверкой и записью невелико,
    /// но не нулевое.
    ///
    /// Восстановление после пробуждения (Elevation.Never) повторяет попытку:
    /// пропущенный шаг там означает, что настройка осталась несверенной до
    /// следующего события питания, а свежие данные сенсоров, наоборот, придут
    /// сами, поэтому сенсоры слот уступают сразу.
    /// </summary>
    private static bool TryReserveSlot(string command, Elevation elevation)
    {
        var attempts = elevation == Elevation.Never ? 3 : 1;
        for (var attempt = 1; ; attempt++)
        {
            var occupant = HardwareSettings.PendingHardwareCommand;
            if (string.IsNullOrEmpty(occupant))
            {
                HardwareSettings.PendingHardwareCommand = command;
                var written = HardwareSettings.PendingHardwareCommand;
                if (string.Equals(written, command, StringComparison.Ordinal))
                    return true;
                occupant = written;
            }

            if (attempt >= attempts)
            {
                ReportConflict(occupant, elevation);
                return false;
            }

            Thread.Sleep(700);
        }
    }

    /// <summary>
    /// Ждёт, пока команда перестанет быть нашей. Опустевший слот означает, что
    /// её забрали; слот с другой командой - что её подменили, и это отдельный
    /// исход, а не "задача не ответила".
    /// </summary>
    private static bool WaitForPickup(string command, Elevation elevation)
    {
        string? occupant = null;
        var picked = WaitFor(() =>
        {
            var current = HardwareSettings.PendingHardwareCommand;
            if (string.IsNullOrEmpty(current))
                return true;
            if (string.Equals(current, command, StringComparison.Ordinal))
                return false;
            occupant = current;
            return true;
        }, PickupTimeoutMilliseconds);

        if (!picked)
        {
            // Слот мог опустеть в последний момент, когда ожидание уже
            // закончилось: задача способна начать работу на границе интервала.
            // Проверяем ещё раз, прежде чем объявлять, что команду не взяли.
            if (string.IsNullOrEmpty(HardwareSettings.PendingHardwareCommand))
                return true;

            // Задача не ответила: возможно, она указывает на прежний путь
            // приложения. Следующая команда проверит регистрацию заново.
            _tasksVerified = false;
            AppLog.Error("Privileged hardware task did not pick up the command in time");
            return false;
        }

        if (occupant is null)
            return true;

        ReportConflict(occupant, elevation);
        return false;
    }

    /// <summary>
    /// Снимает команду, только если в слоте всё ещё наша. Безусловная очистка
    /// удалила бы команду, которую уже записал кто-то другой.
    /// </summary>
    private static void ReleasePendingCommand(string requestId)
    {
        var current = HardwareSettings.PendingHardwareCommand;
        if (current is not null && !current.StartsWith(requestId + CommandSeparator, StringComparison.Ordinal))
            return;
        HardwareSettings.PendingHardwareCommand = null;
    }

    /// <summary>
    /// Слот занят чужой командой. Действие, которое человек только что запустил,
    /// обязано сказать об этом: иначе вызывающий решит, что задача не ответила,
    /// и уйдёт за UAC. Фоновые шаги просто пропускают цикл.
    /// </summary>
    private static void ReportConflict(string? occupant, Elevation elevation)
    {
        var parts = occupant?.Split(CommandSeparator);
        var argument = parts is { Length: >= 2 } ? parts[1] : "unknown";
        AppLog.Info($"Pending hardware command slot is busy with {argument}; step skipped");

        if (elevation != Elevation.Interactive)
            return;

        throw new HardwareCommandBusyException(L.T(
            "Другая настройка ещё применяется. Подождите пару секунд и повторите.",
            "Another setting is still being applied. Wait a moment and try again.",
            "另一项设置正在应用，请稍候再试。"));
    }

    private static bool CanElevate(Elevation elevation) => elevation switch
    {
        Elevation.Interactive => true,
        Elevation.UnlessDeclined => !_elevationDeclined,
        _ => false
    };

    /// <summary>Итог команды, которую привилегированный экземпляр уже забрал.</summary>
    private static bool WaitForResult(string requestId, string argument, Elevation elevation)
    {
        string[]? result = null;
        if (!WaitFor(() =>
            {
                result = HardwareSettings.HardwareCommandResult?.Split(CommandSeparator);
                return result is { Length: >= 2 } && result[0] == requestId;
            }, ResultTimeoutMilliseconds)
            || result is null)
        {
            AppLog.Error($"Privileged hardware command {argument} returned no result");
            // Пока задача выполняла команду, слот мог занять кто-то другой.
            // Это другой исход, чем "задача не ответила", и уходить за UAC
            // в этом случае не нужно.
            var occupant = HardwareSettings.PendingHardwareCommand;
            if (!string.IsNullOrEmpty(occupant)
                && !occupant.StartsWith(requestId + CommandSeparator, StringComparison.Ordinal))
                ReportConflict(occupant, elevation);
            return false;
        }

        HardwareSettings.HardwareCommandResult = null;
        return result[1] switch
        {
            "0" => true,
            "1" => throw new PrivilegedCommandException(result.Length > 2 && !string.IsNullOrWhiteSpace(result[2])
                ? result[2]
                : L.T("Команда оборудования не выполнена.",
                    "The hardware command failed.",
                    "硬件命令执行失败。")),
            _ => false
        };
    }

    private static bool RunElevatedAndInstall(string argument, string value)
    {
        var startInfo = new ProcessStartInfo(GetExecutablePath())
        {
            UseShellExecute = true,
            Verb = "runas"
        };
        startInfo.ArgumentList.Add(argument.Replace("--apply-", "--set-", StringComparison.Ordinal));
        startInfo.ArgumentList.Add(value);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return false;
            // Привилегированный экземпляр показывает ошибку сам; без ожидания
            // его диалог мог бы остаться без родителя, а вызывающий код -
            // навсегда ждать ответа.
            if (!process.WaitForExit((int)TimeSpan.FromMinutes(5).TotalMilliseconds))
            {
                AppLog.Error($"Elevated hardware command {argument} did not finish in time");
                // Экземпляр всё ещё работает - его окно ошибки могло ждать человека.
                // Запрашивать права заново поверх него и повторять команду нельзя.
                throw new ElevationHandledException();
            }
            // 1 и 2 - экземпляр уже отработал и показал причину; второй запрос
            // UAC здесь только повторил бы то же окно.
            if (process.ExitCode is 1 or 2)
                throw new ElevationHandledException();
            return process.ExitCode == 0;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            NoteElevationDeclined();
            throw;
        }
        catch (ElevationHandledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not initialize privileged hardware control", exception);
            return false;
        }
    }

    private static void DeleteTask(dynamic folder, string name)
    {
        try
        {
            folder.DeleteTask(name, 0);
        }
        catch (FileNotFoundException)
        {
        }
        catch (COMException exception) when ((uint)exception.HResult == 0x80070002)
        {
        }
    }

    private static dynamic CreateService()
    {
        var serviceType = Type.GetTypeFromProgID("Schedule.Service")
            ?? throw new InvalidOperationException("Windows Task Scheduler is unavailable.");
        dynamic service = Activator.CreateInstance(serviceType)!;
        service.Connect();
        return service;
    }

    private static string GetExecutablePath() => Environment.ProcessPath
        ?? throw new InvalidOperationException("Could not determine the path to HonorPCHelper.exe.");

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.FinalReleaseComObject(value);
    }
}
