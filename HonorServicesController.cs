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

    internal static bool SetEnabled(bool enabled) => enabled ? EnableAll(CoreServiceNames) : DisableAll(CoreServiceNames);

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
        catch (Exception exception)
        {
            AppLog.Error($"Could not start HONOR service {name}", exception);
            return false;
        }
    }

    private static bool TryDisableAutostart(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            if (key is null)
                return false;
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
                return false;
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
