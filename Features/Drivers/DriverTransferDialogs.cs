using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Shared backup and restore pickers for the Settings page and the Drivers and BIOS window.
/// </summary>
internal static class DriverTransferDialogs
{
    internal static void ShowBackupTargetMenu(Control anchor, IWin32Window owner, Action<string> onSelected)
    {
        using var menu = new NativePopupMenu();
        menu.AddItem(
            L.T("Сохранить в архив (.zip)…", "Save as zip archive (.zip)…", "备份为压缩包 (.zip)…"),
            () =>
            {
                var path = PickBackupArchivePath(owner);
                if (path is not null)
                    onSelected(path);
            });
        menu.AddItem(
            L.T("Сохранить в папку…", "Save to folder…", "备份到文件夹…"),
            () =>
            {
                var path = PickBackupFolderPath(owner);
                if (path is not null)
                    onSelected(path);
            });

        var screenPoint = anchor.PointToScreen(new Point(0, anchor.Height));
        var commandId = menu.Show(owner.Handle, screenPoint);
        menu.GetCallback(commandId)?.Invoke();
    }

    internal static void ShowRestoreSourceMenu(Control anchor, IWin32Window owner, Action<string> onSelected)
    {
        using var menu = new NativePopupMenu();
        menu.AddItem(
            L.T("Из архива или файла INF…", "From archive or INF file…", "从压缩包或 INF 文件恢复…"),
            () =>
            {
                var path = PickRestoreFile(owner);
                if (path is not null)
                    onSelected(path);
            });
        menu.AddItem(
            L.T("Из папки с драйверами…", "From driver folder…", "从驱动文件夹恢复…"),
            () =>
            {
                var path = PickRestoreFolder(owner);
                if (path is not null)
                    onSelected(path);
            });

        var screenPoint = anchor.PointToScreen(new Point(0, anchor.Height));
        var commandId = menu.Show(owner.Handle, screenPoint);
        menu.GetCallback(commandId)?.Invoke();
    }

    internal static string ResolveUniqueBackupFolder(
        string parentDirectory,
        string baseName,
        Func<string, bool> exists)
    {
        var candidate = Path.Combine(parentDirectory, baseName);
        if (!exists(candidate))
            return candidate;

        for (var index = 2; index < 1000; index++)
        {
            var numbered = Path.Combine(parentDirectory, $"{baseName}-{index}");
            if (!exists(numbered))
                return numbered;
        }

        return Path.Combine(parentDirectory, $"{baseName}-{Guid.NewGuid():N}");
    }

    internal static bool IsAllowedZipArchiveSelection(string? path)
        => !string.IsNullOrWhiteSpace(path) && DriverTransferService.IsZipArchiveTarget(path);

    private static string? PickBackupArchivePath(IWin32Window owner)
    {
        var fileName = $"{DefaultBackupBaseName()}.zip";
        while (true)
        {
            using var dialog = new SaveFileDialog
            {
                Title = L.T("Резервное копирование драйверов", "Back up drivers", "备份驱动程序"),
                FileName = fileName,
                Filter = $"{L.T("Архив драйверов", "Driver archive", "驱动压缩包")} (*.zip)|*.zip",
                AddExtension = true,
                DefaultExt = "zip",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(owner) != DialogResult.OK)
                return null;

            if (IsAllowedZipArchiveSelection(dialog.FileName))
                return dialog.FileName;

            fileName = Path.GetFileName(dialog.FileName);
            MessageBox.Show(
                owner,
                L.T(
                    "Имя архива должно заканчиваться на .zip. Для сохранения без архива выберите «Сохранить в папку…».",
                    "Archive backups must end with .zip. Choose \"Save to folder…\" for an uncompressed folder backup.",
                    "压缩包备份的文件名必须以 .zip 结尾。若要直接保存文件，请选择“备份到文件夹…”。"),
                L.T("Резервное копирование драйверов", "Back up drivers", "备份驱动程序"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private static string? PickBackupFolderPath(IWin32Window owner)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = L.T(
                "Выберите папку. Внутри будет создана подпапка с копией драйверов.",
                "Choose a parent folder. A subfolder will be created for the backup.",
                "选择保存位置，程序会在其中新建备份子文件夹。"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath))
            return null;

        return ResolveUniqueBackupFolder(
            dialog.SelectedPath,
            DefaultBackupBaseName(),
            path => Directory.Exists(path) || File.Exists(path));
    }

    private static string? PickRestoreFile(IWin32Window owner)
    {
        using var dialog = new OpenFileDialog
        {
            Title = L.T("Восстановление драйверов", "Restore drivers", "恢复驱动程序"),
            Filter = $"{L.T("Драйверы", "Drivers", "驱动程序")} (*.zip;*.inf)|*.zip;*.inf|"
                + $"{L.T("Все файлы", "All files", "所有文件")} (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    private static string? PickRestoreFolder(IWin32Window owner)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = L.T(
                "Выберите папку с файлами драйверов (*.inf).",
                "Choose a folder containing driver files (*.inf).",
                "选择包含驱动文件 (*.inf) 的文件夹。"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        return dialog.ShowDialog(owner) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath)
            ? dialog.SelectedPath
            : null;
    }

    private static string DefaultBackupBaseName()
        => $"{SanitizeFileName(ReadModel())}-drivers-{DateTime.Now:yyyy-MM-dd}";

    private static string ReadModel() => Convert.ToString(Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", "HONOR")) ?? "HONOR";

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrEmpty(cleaned) ? "Honor" : cleaned;
    }
}
