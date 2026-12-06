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
        if (enabled)
            return EnableAll(CoreServiceNames);

        // Останавливать процессы нужно в любом случае: службы могут уже быть
        // выключены с прошлого раза, а их потомки - всё ещё висеть в памяти.
        var servicesStopped = DisableAll(CoreServiceNames);
        var processesStopped = StopLeftoverProcesses();
        return servicesStopped && processesStopped;
    }

    /// <summary>
    /// Отдельный переключатель для антивирусного SDK: отключается только
    /// явным вызовом, не входит в <see cref="SetEnabled"/>.
    /// </summary>
    internal static bool SetSecuritySdkEnabled(bool enabled) => enabled
        ? EnableAll([SecuritySdkServiceName])
        : DisableAll([SecuritySdkServiceName]);

    private static bool DisableAll(string[] names)
    {
        var ok = true;
        foreach (var name in names)
        {
            // Останов и отключение автозапуска - раздельные попытки: если
            // служба не успела остановиться вовремя, отключение автозапуска
            // всё равно должно пройти, иначе после сбоя останова служба
            // продолжит подниматься при каждой загрузке.
            if (!TryStopService(name))
                ok = false;
            if (!TryDisableAutostart(name))
                ok = false;
        }
        return ok;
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
    private static bool StopLeftoverProcesses()
    {
        // Сторож поднимает убитых соседей, поэтому уходит первым.
        KillProcesses(WatcherProcessName);
        Thread.Sleep(300);

        var roots = InstallRoots();
        if (roots.Count == 0)
        {
            // Без корней перечислять нечего: лучше честный отказ, чем отчёт
            // об успехе при работающем трее PC Manager.
            AppLog.Error("Could not determine the HONOR installation directories");
            return false;
        }
        AppLog.Info($"HONOR installation directories: {string.Join("; ", roots)}");

        for (var pass = 0; pass < 2; pass++)
            KillUnderRoots(roots);

        var remaining = new List<string>();
        foreach (var (process, path) in ProcessesUnderRoots(roots))
        {
            using (process)
                remaining.Add($"{process.ProcessName} ({process.Id}) {path}");
        }

        foreach (var name in remaining)
            AppLog.Error($"HONOR process {name} is still running after the kill attempts");
        return remaining.Count == 0;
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

    private static void KillUnderRoots(List<string> roots)
    {
        foreach (var (process, path) in ProcessesUnderRoots(roots))
        {
            using (process)
                Kill(process, process.ProcessName, path);
        }
    }

    private static void KillProcesses(string name)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(name);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not enumerate HONOR process {name}", exception);
            return;
        }

        foreach (var process in processes)
        {
            using (process)
                Kill(process, name);
        }
    }

    private static void Kill(Process process, string name, string? path = null)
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
        }
        catch (Exception exception)
        {
            // Процесс мог завершиться сам между перечислением и kill - это не
            // ошибка, но проверить это уже нечем: HasExited на уже закрытом
            // объекте тоже бросает.
            AppLog.Error($"Could not stop HONOR process {name}", exception);
        }
    }

    private static bool EnableAll(string[] names)
    {
        var ok = true;
        foreach (var name in names)
        {
            if (!TryRestoreAutostart(name))
                ok = false;
        }
        foreach (var name in names)
        {
            if (!TryStartService(name))
                ok = false;
        }
        return ok;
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
