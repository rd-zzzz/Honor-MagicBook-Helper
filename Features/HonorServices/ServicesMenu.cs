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
            L.T("Отключить службы HONOR",
                "Disable HONOR services",
                "禁用荣耀服务"),
            async () =>
            {
                if (ConfirmDisable(security: false))
                    await SetEnabledAsync(false);
            },
            tooltip: L.T(
                "Останавливает фоновые службы HONOR PC Manager и закрывает оставшиеся процессы.",
                "Stops the HONOR PC Manager background services and closes their processes.",
                "禁用电脑管家的后台服务，并关闭残留进程。"));
        menu.AddItem(
            L.T("Включить службы HONOR обратно", "Re-enable HONOR services", "重新启用荣耀服务"),
            async () => await SetEnabledAsync(true),
            tooltip: L.T(
                "Возвращает автозапуск фоновых служб HONOR PC Manager и запускает их.",
                "Restores and starts the HONOR PC Manager background services.",
                "恢复并启动电脑管家的后台服务。"));
        menu.AddSeparator();
        menu.AddItem(
            L.T("Отключить защиту QiAnXin",
                "Disable QiAnXin protection",
                "禁用奇安信防护"),
            async () =>
            {
                if (ConfirmDisable(security: true))
                    await SetSecuritySdkEnabledAsync(false);
            },
            tooltip: L.T(
                "Файлы и сетевые соединения перестанут проверяться.",
                "Files and network connections will no longer be checked.",
                "禁用后不再检查文件和网络连接。"));
        menu.AddItem(
            L.T("Включить защиту QiAnXin обратно",
                "Re-enable QiAnXin protection",
                "重新启用奇安信防护"),
            async () => await SetSecuritySdkEnabledAsync(true));
    }

    private static bool ConfirmDisable(bool security)
    {
        var text = security
            ? L.T(
                "Отключить защиту QiAnXin?\n\nФайлы и сетевые соединения перестанут проверяться. Включить её снова можно в этом меню или в панели управления.",
                "Disable QiAnXin protection?\n\nFiles and network connections will no longer be checked. You can turn it back on from this menu or the control panel.",
                "要禁用奇安信防护吗？\n\n禁用后不再检查文件和网络连接，可在此菜单或控制面板中重新启用。")
            : L.T(
                "Отключить фоновые службы HONOR PC Manager и закрыть их процессы?\n\nВключить их снова можно в этом меню или в панели управления.",
                "Disable the HONOR PC Manager background services and close their processes?\n\nYou can turn them back on from this menu or the control panel.",
                "要禁用电脑管家的后台服务并关闭其进程吗？\n\n之后可在此菜单或控制面板中重新启用。");

        return MessageBox.Show(
            text,
            "Honor MagicBook Helper",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning) == DialogResult.Yes;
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
                ? L.T("Не удалось включить защиту QiAnXin.", "Could not enable QiAnXin protection.", "无法启用奇安信防护。")
                : L.T("Не удалось отключить защиту QiAnXin.", "Could not disable QiAnXin protection.", "无法禁用奇安信防护。"),
            () => AppLog.Info($"HONOR security SDK {(enabled ? "enabled" : "disabled")} from menu"));
}
