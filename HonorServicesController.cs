using System.Diagnostics;

namespace HonorPCHelper;

/// <summary>
/// Включение и отключение фоновых служб HONOR (PC Manager, OSD, обновления,
/// Guard), которые могут конфликтовать с этим приложением. Выполняется через
/// одноразовый запрос прав, как и остальные аппаратные команды - приложение
/// само не держит повышенные права постоянно.
///
/// Проверено на машине с HONOR PC Manager 20.0.0.60 (MagicBook Pro 14):
/// у всех перечисленных служб Start = 2 (Automatic) в исходном состоянии,
/// поэтому восстановление автозапуска пишет именно 2. Автозапуска через
/// планировщик или HKCU\…\Run у этих служб нет - всё держится на SCM.
///
/// Отдельно вынесен QAXDefender.SDK (антивирусный SDK QiAnXin, которым
/// PC Manager комплектуется): это компонент реальной защиты, а не просто
/// трея/OSD, поэтому его отключение - самостоятельное, явное действие,
/// не входящее в основную пару "отключить/включить службы HONOR".
/// </summary>
internal static class HonorServicesController
{
    /// <summary>
    /// Итог последнего действия со службами. Хранится отдельным значением
    /// реестра, чтобы не расширять формат результата команды, который читают
    /// и прежние сборки приложения.
    /// </summary>
    internal readonly record struct HonorServiceActionResult(
        DateTime Timestamp,
        string Target,
        bool Enabled,
        int Services,
        int ProcessesStopped,
        int ProcessesRemaining,
        string? Error)
    {
        internal string Serialize() => string.Join('|',
            Timestamp.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            Target,
            Enabled ? 1 : 0,
            Services,
            ProcessesStopped,
            ProcessesRemaining,
            Sanitize(Error));

        /// <summary>
        /// Старые записи могут не иметь части полей (например, счётчика
        /// процессов) - отсутствующие читаются как «неизвестно», не как ошибка.
        /// </summary>
        internal static bool TryParse(string? value, out HonorServiceActionResult result)
        {
            result = default;
            var parts = value?.Split('|');
            if (parts is not { Length: >= 6 }
                || !DateTime.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var timestamp)
                || !int.TryParse(parts[3], out var services)
                || !int.TryParse(parts[4], out var processesStopped))
                return false;

            result = new HonorServiceActionResult(
                timestamp, parts[1], parts[2] == "1", services,
                processesStopped,
                parts.Length > 5 && int.TryParse(parts[5], out var remaining) ? remaining : -1,
                parts.Length > 6 && parts[6].Length > 0 ? parts[6] : null);
            return true;
        }

        private static string Sanitize(string? text)
            => text is null ? string.Empty : text.Replace('|', '/').ReplaceLineEndings(" ");
    }

    /// <summary>Сводка по одной службе для проверки результата без прав администратора.</summary>
    internal readonly record struct HonorServiceState(string Name, bool Installed, bool Running, bool AutostartDisabled);

    private readonly record struct ActionOutcome(bool Ok, int Services, int ProcessesStopped, int ProcessesRemaining);

    // Порядок важен при отключении: MBAMainService держит дочерний
    // MBAProcessWatcher, который перезапускает убитые дочерние процессы
    // (трей, центр уведомлений, антивирус и т.д.) - его нужно остановить
    // первым, чтобы некому было их поднимать обратно. GuardService может
    // по смыслу названия тоже следить за процессами, поэтому идёт следом,
    // до OSD и обновлений.
    private static readonly string[] CoreServiceNames =
        ["MBAMainService", "GuardService", "OSDServer", "HnUpdateService"];

    private const string SecuritySdkServiceName = "QAXDefender.SDK";

    /// <summary>
    /// Каталоги с процессами PC Manager. Служба останавливает только свой
    /// собственный процесс: дочерние exe не входят в общий Job-объект (в
    /// отличие от OSD_Daemon, который уходит вместе с osdservice) и остаются
    /// работать - вместе с ними остаются значок в трее, центр уведомлений,
    /// арбитр производительного режима и фоновые "решатели"
    /// (AwarenessDecision, CollabrativeDecision и подобные).
    ///
    /// Перечислять их по именам нельзя: часть файлов переименовывает себя при
    /// самообновлении (на проверенной машине работал
    /// AwarenessDecision.exe202612611...), и любой список имён устареет в
    /// следующем обновлении PC Manager. Поэтому берутся все процессы, чей
    /// файл лежит внутри каталогов, где живут сами службы.
    /// </summary>
    private static List<string> InstallRoots()
    {
        var roots = new List<string>();
        foreach (var name in CoreServiceNames)
        {
            var imagePath = ServiceImagePath(name);
            if (imagePath is null)
                continue;
            var root = InstallationRootFor(imagePath);
            if (root is null)
                continue;
            if (!roots.Contains(root, StringComparer.OrdinalIgnoreCase))
                roots.Add(root);
        }
        return roots;
    }

    /// <summary>
    /// Путь к exe службы из её ветки в реестре. ImagePath бывает в кавычках и
    /// с аргументами; путь через \SystemRoot\ или \??\ не разбирается - такие
    /// службы просто не дают корня.
    /// </summary>
    private static string? ServiceImagePath(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("ImagePath") is not string raw || string.IsNullOrWhiteSpace(raw))
                return null;

            var path = raw.Trim();
            if (path.StartsWith('"'))
            {
                var end = path.IndexOf('"', 1);
                path = end > 1 ? path[1..end] : path.Trim('"');
            }
            else
            {
                var exe = path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exe > 0)
                    path = path[..(exe + 4)];
            }
            return System.IO.Path.IsPathRooted(path) && System.IO.File.Exists(path) ? path : null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read the image path of HONOR service {name}", exception);
            return null;
        }
    }

    /// <summary>
    /// Каталог установки - ближайший предок с именем HONOR, а если такого нет
    /// (osdservice лежит в System32\RPC\OSD), то каталог самого exe. Второй
    /// случай даёт узкий корень: под ним нет ничего, кроме файлов OSD.
    /// </summary>
    private static string? InstallationRootFor(string imagePath)
    {
        var directory = System.IO.Path.GetDirectoryName(imagePath);
        if (string.IsNullOrEmpty(directory))
            return null;

        for (var current = directory; !string.IsNullOrEmpty(current); current = System.IO.Path.GetDirectoryName(current))
        {
            if (string.Equals(System.IO.Path.GetFileName(current), "HONOR", StringComparison.OrdinalIgnoreCase))
                return current;
        }
        return directory;
    }

    private const string WatcherProcessName = "MBAProcessWatcher";

    /// <summary>
    /// Что намеренно остаётся работать. Антивирусный SDK QiAnXin - это
    /// отдельный переключатель, реальная защита не должна гаснуть вместе с
    /// треем; HnLcdEnhancement - улучшение экрана, к трею и OSD отношения не
    /// имеет, за ним нет службы, и его всё равно поднимут заново.
    ///
    /// \Driver\ добавлен заранее, хотя сейчас в нём нет запущенных файлов:
    /// это каталог, где живут компоненты, связанные с оборудованием, а не с
    /// интерфейсом PC Manager. Список исключений пополняется по факту, то есть
    /// всегда отстаёт от реальности - а этот каталог закрывает целый класс
    /// будущих исключений, не дожидаясь, пока что-то сломается.
    /// </summary>
    private static readonly string[] KeptPathFragments =
    [
        @"\PCManager\qspublic\",
        @"\HnLcdEnhancement\",
        @"\Driver\"
    ];

    internal static bool SetEnabled(bool enabled)
    {
        try
        {
            var outcome = enabled ? EnableAll(CoreServiceNames) : DisableAll(CoreServiceNames);
            Record("core", enabled, outcome);
            return outcome.Ok;
        }
        catch (Exception exception)
        {
            Record("core", enabled, new ActionOutcome(false, 0, 0, -1), exception.Message);
            throw;
        }
    }

    /// <summary>
    /// Отдельный переключатель для антивирусного SDK: отключается только
    /// явным вызовом, не входит в <see cref="SetEnabled"/>.
    /// </summary>
    internal static bool SetSecuritySdkEnabled(bool enabled)
    {
        try
        {
            var outcome = enabled
                ? EnableAll([SecuritySdkServiceName])
                : DisableAll([SecuritySdkServiceName]);
            Record("security", enabled, outcome);
            return outcome.Ok;
        }
        catch (Exception exception)
        {
            Record("security", enabled, new ActionOutcome(false, 0, 0, -1), exception.Message);
            throw;
        }
    }

    /// <summary>
    /// Состояние четырёх основных служб для проверки результата из окна:
    /// Status и Start читаются без прав администратора, поэтому окно может
    /// подтвердить «действительно остановлены и отключены» само, не полагаясь
    /// на отчёт привилегированного экземпляра.
    /// </summary>
    internal static IReadOnlyList<HonorServiceState> QueryCoreServices()
    {
        var states = new List<HonorServiceState>(CoreServiceNames.Length);
        foreach (var name in CoreServiceNames)
            states.Add(QueryService(name));
        return states;
    }

    private static HonorServiceState QueryService(string name)
    {
        var installed = false;
        var running = false;
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            installed = true;
            running = service.Status is System.ServiceProcess.ServiceControllerStatus.Running
                or System.ServiceProcess.ServiceControllerStatus.StartPending;
        }
        catch (Exception)
        {
            // Службы нет или SCM недоступен: ниже попробуем ветку реестра.
        }

        var disabled = false;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("Start") is int start)
            {
                installed = true;
                disabled = start == 4;
            }
        }
        catch (Exception)
        {
        }

        return new HonorServiceState(name, installed, running, disabled);
    }

    private static void Record(string target, bool enabled, ActionOutcome outcome, string? error = null)
        => HardwareSettings.HonorServiceActionResult = new HonorServiceActionResult(
            DateTime.Now, target, enabled, outcome.Services,
            outcome.ProcessesStopped, outcome.ProcessesRemaining, error).Serialize();

    private static ActionOutcome DisableAll(string[] names)
    {
        var ok = true;
        var handled = 0;
        foreach (var name in names)
        {
            // Останов и отключение автозапуска - раздельные попытки: если
            // служба не успела остановиться вовремя, отключение автозапуска
            // всё равно должно пройти, иначе после сбоя останова служба
            // продолжит подниматься при каждой загрузке.
            var stopped = TryStopService(name);
            var disabled = TryDisableAutostart(name);
            if (stopped && disabled)
                handled++;
            if (!stopped || !disabled)
                ok = false;
        }

        var (processesOk, killed, remaining) = StopLeftoverProcesses();
        return new ActionOutcome(ok && processesOk, handled, killed, remaining);
    }

    /// <summary>
    /// Добивает то, что осталось после остановки служб: сначала сторож, потом
    /// все процессы внутри каталогов установки. Второй проход нужен из-за
    /// сторожа - он мог успеть поднять соседа между проходами.
    ///
    /// Итог считается по последнему состоянию, а не по каждой попытке: на
    /// тестовой машине HnRSMService не успевал закрыться за отведённые три
    /// секунды, но исчезал сам чуть позже - поспешный отказ показал бы
    /// "не удалось отключить" при фактически достигнутой цели.
    /// </summary>
    private static (bool Ok, int Killed, int Remaining) StopLeftoverProcesses()
    {
        // Сторож поднимает убитых соседей, поэтому уходит первым.
        var killed = KillProcesses(WatcherProcessName);
        Thread.Sleep(300);

        var roots = InstallRoots();
        if (roots.Count == 0)
        {
            // Без корней перечислять нечего: лучше честный отказ, чем отчёт
            // об успехе при работающем трее PC Manager.
            AppLog.Error("Could not determine the HONOR installation directories");
            return (false, killed, -1);
        }
        AppLog.Info($"HONOR installation directories: {string.Join("; ", roots)}");

        for (var pass = 0; pass < 2; pass++)
            killed += KillUnderRoots(roots);

        var remaining = new List<string>();
        foreach (var (process, path) in ProcessesUnderRoots(roots))
        {
            using (process)
                remaining.Add($"{process.ProcessName} ({process.Id}) {path}");
        }

        foreach (var name in remaining)
            AppLog.Error($"HONOR process {name} is still running after the kill attempts");
        return (remaining.Count == 0, killed, remaining.Count);
    }

    /// <summary>
    /// Все процессы, чей exe лежит внутри каталогов установки. Путь отдаётся
    /// вместе с процессом: он попадает в журнал, и по нему потом видно, что
    /// именно было закрыто, если какая-то функция оборудования перестанет
    /// работать.
    /// </summary>
    private static List<(Process Process, string Path)> ProcessesUnderRoots(List<string> roots)
    {
        var result = new List<(Process, string)>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId)
                {
                    process.Dispose();
                    continue;
                }

                var path = process.MainModule?.FileName;
                if (path is null || !IsUnder(path, roots) || IsKept(path))
                {
                    process.Dispose();
                    continue;
                }
                result.Add((process, path));
            }
            catch
            {
                // Процесс завершился, либо его модуль недоступен без прав -
                // в обоих случаях это не то, что здесь ищется.
                process.Dispose();
            }
        }
        return result;
    }

    private static bool IsUnder(string path, List<string> roots)
    {
        foreach (var root in roots)
        {
            // Разделитель обязателен: иначе "…\HONOR2" попал бы под "…\HONOR".
            if (path.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool IsKept(string path)
    {
        foreach (var fragment in KeptPathFragments)
        {
            if (path.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return string.Equals(System.IO.Path.GetFileName(path), "HonorPCHelper.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static int KillUnderRoots(List<string> roots)
    {
        var killed = 0;
        foreach (var (process, path) in ProcessesUnderRoots(roots))
        {
            using (process)
            {
                if (Kill(process, process.ProcessName, path))
                    killed++;
            }
        }
        return killed;
    }

    private static int KillProcesses(string name)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(name);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not enumerate HONOR process {name}", exception);
            return 0;
        }

        var killed = 0;
        foreach (var process in processes)
        {
            using (process)
            {
                if (Kill(process, name))
                    killed++;
            }
        }
        return killed;
    }

    private static bool Kill(Process process, string name, string? path = null)
    {
        var location = path is null ? string.Empty : $" {path}";
        try
        {
            var processId = process.Id;
            process.Kill();
            if (process.WaitForExit(3000))
                AppLog.Info($"HONOR process stopped: {name} ({processId}){location}");
            else
                // Не приговор: решение принимает StopLeftoverProcesses по
                // состоянию после второго прохода.
                AppLog.Info($"HONOR process {name} ({processId}) is still terminating{location}");
            return true;
        }
        catch (Exception exception)
        {
            // Процесс мог завершиться сам между перечислением и kill - это не
            // ошибка, но проверить это уже нечем: HasExited на уже закрытом
            // объекте тоже бросает.
            AppLog.Error($"Could not stop HONOR process {name}", exception);
            return false;
        }
    }

    private static ActionOutcome EnableAll(string[] names)
    {
        var ok = true;
        var handled = 0;
        foreach (var name in names)
        {
            // Автозапуск восстанавливается до старта: GuardService на
            // проверенной машине поднимается и сразу завершается, и ожидание
            // Running для него всегда истекает, но отказом это не считается.
            var restored = TryRestoreAutostart(name);
            var started = TryStartService(name);
            if (restored && started)
                handled++;
            if (!restored || !started)
                ok = false;
        }
        return new ActionOutcome(ok, handled, 0, 0);
    }

    private static bool TryStopService(string name)
    {
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            if (service.Status is not System.ServiceProcess.ServiceControllerStatus.Stopped
                and not System.ServiceProcess.ServiceControllerStatus.StopPending)
            {
                service.Stop();
                service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
            }
            AppLog.Info($"HONOR service stopped: {name}");
            return true;
        }
        catch (Exception exception) when (IsServiceMissing(exception))
        {
            // Службы нет - останавливать нечего, цель уже достигнута. Это не
            // ошибка: на других моделях и версиях PC Manager набор служб иной.
            AppLog.Info($"HONOR service {name} is not installed; nothing to stop");
            return true;
        }
        catch (Exception exception)
        {
            // Службы может не быть (другая модель, другая версия PC Manager,
            // или уже удалена) - это не повод прерывать отключение остальных.
            AppLog.Error($"Could not stop HONOR service {name}", exception);
            return false;
        }
    }

    private static bool TryStartService(string name)
    {
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            if (service.Status is not System.ServiceProcess.ServiceControllerStatus.Running
                and not System.ServiceProcess.ServiceControllerStatus.StartPending)
            {
                service.Start();
                service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
            }
            AppLog.Info($"HONOR service started: {name}");
            return true;
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            // Автозапуск уже восстановлен, и служба поднимется сама. GuardService
            // на проверенной машине стартует и сразу завершается, поэтому
            // ожидание Running всегда истекает - отказом это не считается.
            AppLog.Info($"HONOR service {name} did not reach Running in time; autostart is restored");
            return true;
        }
        catch (Exception exception) when (IsServiceMissing(exception))
        {
            AppLog.Info($"HONOR service {name} is not installed; nothing to start");
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not start HONOR service {name}", exception);
            return false;
        }
    }

    /// <summary>ERROR_SERVICE_DOES_NOT_EXIST (1060): службы нет на этой машине.</summary>
    private static bool IsServiceMissing(Exception exception)
        => exception is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 }
            || exception.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 };

    private static bool TryDisableAutostart(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            if (key is null)
            {
                // Нет ветки службы - нет и автозапуска, который нужно гасить.
                AppLog.Info($"HONOR service {name} is not installed; nothing to disable");
                return true;
            }
            // 4 = Disabled.
            key.SetValue("Start", 4, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not disable autostart for {name}", exception);
            return false;
        }
    }

    private static bool TryRestoreAutostart(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            if (key is null)
            {
                AppLog.Info($"HONOR service {name} is not installed; nothing to restore");
                return true;
            }
            // 2 = Automatic. Проверено на реальной установке: у всех служб
            // из CoreServiceNames и у QAXDefender.SDK исходное значение
            // именно 2, так что восстановление его записывает - не
            // приближение, а точный откат.
            key.SetValue("Start", 2, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not restore autostart for {name}", exception);
            return false;
        }
    }
}
