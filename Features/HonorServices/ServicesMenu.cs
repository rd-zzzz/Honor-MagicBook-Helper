namespace HonorMagicBookHelper;

/// <summary>
/// Four separate items rather than checkable toggles: disabling and
/// enabling the HONOR services are commands in their own right, with no
/// "currently enabled/disabled" value for a checkmark (a service may be
/// missing altogether if HONOR PC Manager has already been uninstalled).
///
/// The antivirus SDK (QAXDefender.SDK) gets its own pair of items and is not
/// part of the main "Disable HONOR services": it is a real protection
/// component, not just the tray/OSD, and disabling it along with everything else
/// would be an unexpected side effect.
/// </summary>
internal static class HonorServicesMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        menu.AddItem(
            L.T("Отключить службы HONOR (рекомендуется удалить HONOR PC Manager)",
                "Disable HONOR services (uninstalling HONOR PC Manager is recommended)",
                "禁用荣耀服务（建议直接卸载荣耀电脑管家）"),
            async () => await SetEnabledAsync(false),
            tooltip: L.T(
                "Останавливает и отключает автозапуск служб MBAMainService, GuardService, OSDServer и " +
                "HnUpdateService, а затем завершает все фоновые процессы HONOR, оставшиеся в каталоге " +
                "установки (трей, центр уведомлений, движки решений). Это не только правка настроек: " +
                "подходящие процессы действительно закрываются. Встроенная защита QiAnXin и улучшение экрана " +
                "не затрагиваются. Если ничего не изменилось, надёжнее удалить HONOR PC Manager.",
                "Stops and disables autostart for the MBAMainService, GuardService, OSDServer and " +
                "HnUpdateService services, then terminates every HONOR background process still running " +
                "under the install directory (tray, notification centre, decision engines). This is more " +
                "than a settings change: matching processes are actually closed. The bundled QiAnXin " +
                "protection and the display enhancement are left alone. If nothing changes, uninstalling " +
                "HONOR PC Manager is more reliable.",
                "停止并禁用 MBAMainService、GuardService、OSDServer、HnUpdateService 四个服务的自启动，" +
                "然后结束荣耀安装目录下仍在运行的全部后台进程（托盘、通知中心、决策引擎等）。这不只是改设置：" +
                "匹配到的进程会被真正关闭。奇安信的防护组件与屏幕增强会保留。如果仍无效果，" +
                "建议直接卸载荣耀电脑管家。"));
        menu.AddItem(
            L.T("Включить службы HONOR обратно", "Re-enable HONOR services", "重新启用荣耀服务"),
            async () => await SetEnabledAsync(true),
            tooltip: L.T(
                "Восстанавливает автозапуск служб MBAMainService, GuardService, OSDServer и HnUpdateService и " +
                "запускает их снова. Если HONOR PC Manager уже удалён, службы не найдутся - это ожидаемо, их " +
                "включать и не нужно.",
                "Restores autostart for the MBAMainService, GuardService, OSDServer and HnUpdateService services " +
                "and starts them again. If HONOR PC Manager is already uninstalled, the services won't be found - " +
                "that's expected, there is nothing left to re-enable.",
                "恢复 MBAMainService、GuardService、OSDServer、HnUpdateService 四个服务的自启动并重新启动它们。" +
                "如果荣耀电脑管家已经卸载，会找不到这些服务——这是正常的，本来也没有需要重新启用的东西。"));
        menu.AddSeparator();
        menu.AddItem(
            L.T("Отключить антивирусный SDK HONOR (снижает защиту)",
                "Disable HONOR's bundled antivirus SDK (reduces protection)",
                "禁用荣耀捆绑的安全防护组件（会降低防护）"),
            async () => await SetSecuritySdkEnabledAsync(false),
            tooltip: L.T(
                "Отдельно от остальных служб: отключает QAXDefender.SDK - антивирусный SDK QiAnXin, которым " +
                "комплектуется PC Manager. Делает то же самое, что \"Отключить службы HONOR\", но только с ним, " +
                "потому что отключение реальной защиты - не то действие, которое стоит делать заодно со всем остальным.",
                "Separate from the other services: disables QAXDefender.SDK, the QiAnXin antivirus SDK bundled " +
                "with PC Manager. Does the same thing as \"Disable HONOR services\", but only to this one, because " +
                "turning off real-time protection isn't something that should happen as a side effect of everything else.",
                "与其他服务分开：单独禁用 QAXDefender.SDK——电脑管家捆绑的奇安信防护 SDK。做的事和\"禁用荣耀服务\"一样，" +
                "只是只针对它，因为关闭实时防护不该是顺带发生的副作用。"));
        menu.AddItem(
            L.T("Включить антивирусный SDK HONOR обратно",
                "Re-enable HONOR's bundled antivirus SDK",
                "重新启用荣耀安全防护组件"),
            async () => await SetSecuritySdkEnabledAsync(true),
            tooltip: L.T(
                "Восстанавливает автозапуск QAXDefender.SDK и запускает его снова.",
                "Restores autostart for QAXDefender.SDK and starts it again.",
                "恢复 QAXDefender.SDK 的自启动并重新启动它。"));
    }

    private static Task SetEnabledAsync(bool enabled)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunHonorServicesTaskAsync(enabled),
            "--set-honor-services",
            enabled.ToString(),
            enabled
                ? L.T("Не удалось включить службы HONOR.", "Could not enable the HONOR services.", "无法启用荣耀服务。")
                : L.T("Не удалось отключить службы HONOR.", "Could not disable the HONOR services.", "无法禁用荣耀服务。"),
            () => AppLog.Info($"HONOR services {(enabled ? "enabled" : "disabled")} from menu"));

    private static Task SetSecuritySdkEnabledAsync(bool enabled)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunHonorSecuritySdkTaskAsync(enabled),
            "--set-honor-security-sdk",
            enabled.ToString(),
            enabled
                ? L.T("Не удалось включить антивирусный SDK HONOR.", "Could not enable the HONOR antivirus SDK.", "无法启用荣耀安全防护组件。")
                : L.T("Не удалось отключить антивирусный SDK HONOR.", "Could not disable the HONOR antivirus SDK.", "无法禁用荣耀安全防护组件。"),
            () => AppLog.Info($"HONOR security SDK {(enabled ? "enabled" : "disabled")} from menu"));
}
