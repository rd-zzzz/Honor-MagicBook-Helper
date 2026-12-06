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
    /// Процессы, которые PC Manager оставляет после остановки служб. Служба
    /// останавливает только свой собственный процесс: дочерние exe не входят
    /// в общий Job-объект (в отличие от OSD_Daemon, который уходит вместе с
    /// osdservice) и продолжают работать - вместе с ними остаются значок в
    /// трее, центр уведомлений и арбитр производительного режима.
    ///
    /// MBAProcessWatcher стоит первым: он поднимает убитые соседние процессы
    /// заново, поэтому его нужно убрать до остальных. HnDisplayEngine.exe
    /// (HnLcdEnhancement) в список не входит: к трею и OSD он отношения не
    /// имеет, за ним нет службы, и после kill его всё равно поднимут заново -
    /// убийство только мигало бы улучшением экрана.
    /// </summary>
    private static readonly string[] LeftoverProcesses =
    [
        "MBAProcessWatcher",
        "PCManagerTray",
        "ControlCenterTrayUI",
        "PCManager",
        "MessageCenterUI",
        "MBAMessageCenter",
        "MBAAntiVirus",
        "HNAccountUI",
        "AdvancedService",
        "ManagerUpdate",
        "HnPerformanceCenter",
        "HnPerfPowerNexus",
        "HnRSMService",
        "HnCloudService",
        "HnTrustCircleService",
        "HnExScreen"
    ];

    private const string WatcherProcessName = "MBAProcessWatcher";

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
    /// Добивает то, что осталось после остановки служб. Второй проход нужен
    /// из-за сторожа: он мог успеть поднять соседа между двумя проходами.
    ///
    /// Итог считается по последнему состоянию, а не по каждой попытке: на
    /// тестовой машине HnRSMService не успевал закрыться за отведённые три
    /// секунды, но исчезал сам чуть позже - поспешный отказ показал бы
    /// "не удалось отключить" при фактически достигнутой цели.
    /// </summary>
    private static bool StopLeftoverProcesses()
    {
        foreach (var name in LeftoverProcesses)
        {
            if (CountProcesses(name) == 0)
                continue;
            KillProcesses(name);
            // Даём сторожу проявиться, прежде чем проверять остальных.
            if (name == WatcherProcessName)
                Thread.Sleep(300);
        }

        var remaining = new List<string>();
        foreach (var name in LeftoverProcesses)
        {
            if (CountProcesses(name) == 0)
                continue;
            KillProcesses(name);
            if (CountProcesses(name) > 0)
                remaining.Add(name);
        }

        foreach (var name in remaining)
            AppLog.Error($"HONOR process {name} is still running after the kill attempts");
        return remaining.Count == 0;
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
            {
                try
                {
                    var processId = process.Id;
                    process.Kill();
                    if (process.WaitForExit(3000))
                        AppLog.Info($"HONOR process stopped: {name} ({processId})");
                    else
                        // Не приговор: решение принимает StopLeftoverProcesses
                        // по состоянию после второго прохода.
                        AppLog.Info($"HONOR process {name} ({processId}) is still terminating");
                }
                catch (Exception exception)
                {
                    // Процесс мог завершиться сам между перечислением и kill -
                    // это не ошибка, но проверить это уже нечем: HasExited на
                    // уже закрытом объекте тоже бросает.
                    AppLog.Error($"Could not stop HONOR process {name}", exception);
                }
            }
        }
    }

    private static int CountProcesses(string name)
    {
        try
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes)
                process.Dispose();
            return processes.Length;
        }
        catch
        {
            return 0;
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
