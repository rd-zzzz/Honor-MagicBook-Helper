using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HonorMagicBookHelper;

internal sealed record ApplicationUpdate(
    Version Version,
    Uri DownloadUrl,
    Uri ReleasePageUrl,
    long Size,
    string? Sha256);

internal sealed record ApplicationUpdateCheck(
    Version? LatestVersion,
    ApplicationUpdate? Update);

internal sealed class ApplicationUpdateService
{
    /// <summary>Startup argument for the new build: wait for the previous process to exit.</summary>
    internal const string RestartArgument = "--restart-after";

    private const string BackupSuffix = ".old";
    private const string TempSuffix = ".new";

    private static readonly Uri LatestReleaseApi =
        new("https://api.github.com/repos/rd-zzzz/Honor-MagicBook-Helper/releases/latest");

    private static readonly HttpClient Http = CreateHttpClient();

    private static string UpdateRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper", "AppUpdates");

    private static string DriverUpdateRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper", "DriverUpdates");

    internal Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);

    /// <summary>
    /// Checks the latest release. Null - GitHub answered non-2xx (a proxy 502,
    /// a request-limit 403): the check said nothing about the presence of an update.
    /// </summary>
    internal async Task<ApplicationUpdateCheck?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        checkCancellation.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await Http.GetAsync(LatestReleaseApi, checkCancellation.Token);
        if (!response.IsSuccessStatusCode)
        {
            AppLog.Info($"Application update check got no answer: {(int)response.StatusCode} ({response.ReasonPhrase})");
            return null;
        }
        await using var stream = await response.Content.ReadAsStreamAsync(checkCancellation.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: checkCancellation.Token);
        var root = document.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        if (!TryParseVersion(tag, out var latestVersion))
            return new ApplicationUpdateCheck(null, null);
        if (latestVersion <= CurrentVersion)
            return new ApplicationUpdateCheck(latestVersion, null);

        if (!root.TryGetProperty("assets", out var assets))
            return new ApplicationUpdateCheck(latestVersion, null);
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var name)
                || !string.Equals(name.GetString(), "HonorMagicBookHelper.exe", StringComparison.OrdinalIgnoreCase)
                || !asset.TryGetProperty("browser_download_url", out var downloadText)
                || !Uri.TryCreate(downloadText.GetString(), UriKind.Absolute, out var downloadUrl))
                continue;

            var pageText = root.TryGetProperty("html_url", out var page) ? page.GetString() : null;
            var releasePage = Uri.TryCreate(pageText, UriKind.Absolute, out var pageUrl)
                ? pageUrl
                : new Uri("https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/latest");
            var size = asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var value)
                ? value
                : 0;
            var digest = asset.TryGetProperty("digest", out var digestElement)
                ? digestElement.GetString()
                : null;
            var sha256 = digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true
                ? digest[7..]
                : null;
            return new ApplicationUpdateCheck(latestVersion,
                new ApplicationUpdate(latestVersion, downloadUrl, releasePage, size, sha256));
        }
        return new ApplicationUpdateCheck(latestVersion, null);
    }

    internal async Task DownloadAndRestartAsync(
        ApplicationUpdate update,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var updateDirectory = Path.Combine(UpdateRoot, update.Version.ToString());
        Directory.CreateDirectory(updateDirectory);
        var downloadedPath = Path.Combine(updateDirectory, "HonorMagicBookHelper.exe");

        using (var response = await Http.GetAsync(update.DownloadUrl,
                   HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? update.Size;
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = new FileStream(
                downloadedPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            var buffer = new byte[81920];
            long written = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                written += read;
                if (total > 0)
                    progress?.Report((int)Math.Clamp(written * 100 / total, 0, 100));
            }
        }

        await ValidateDownloadedApplicationAsync(downloadedPath, update, cancellationToken);
        PreloadReferencedAssemblies();
        await ApplyUpdateAsync(downloadedPath, cancellationToken);
        StartUpdatedApplication();
        Application.Exit();
    }

    private static async Task ValidateDownloadedApplicationAsync(
        string path,
        ApplicationUpdate update,
        CancellationToken cancellationToken)
    {
        if (update.Size > 0 && new FileInfo(path).Length != update.Size)
            throw new InvalidDataException(L.T(
                "Размер загруженного обновления не совпадает с размером файла релиза.",
                "The downloaded update size does not match the release asset.",
                "更新文件大小与发布信息不一致。"));

        using (var stream = File.OpenRead(path))
        {
            if (stream.Length < 1024 * 1024 || stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
                throw new InvalidDataException(L.T(
                    "Загруженный файл обновления повреждён.",
                    "The downloaded update file is invalid.",
                    "更新文件无效。"));
        }

        if (!string.IsNullOrWhiteSpace(update.Sha256))
        {
            await using var stream = File.OpenRead(path);
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            if (!actualHash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T(
                    "Контрольная сумма обновления приложения не совпадает.",
                    "The application update checksum does not match.",
                    "更新文件校验和不匹配。"));
        }

        var fileVersionText = FileVersionInfo.GetVersionInfo(path).FileVersion;
        if (!TryParseVersion(fileVersionText, out var fileVersion)
            || fileVersion.Major != update.Version.Major
            || fileVersion.Minor != update.Version.Minor
            || fileVersion.Build != update.Version.Build)
            throw new InvalidDataException(L.T(
                "Версия загруженного приложения не совпадает с версией релиза.",
                "The downloaded application version does not match the release.",
                "更新文件版本与发布版本不一致。"));
    }

    /// <summary>
    /// Loads all assemblies the application depends on. A single-file exe
    /// loads them from its own file lazily, based on the launch path; after the
    /// exe is replaced, that path already holds a different file, and the very first new assembly - for example,
    /// System.Diagnostics.Process for the restart - will not load.
    /// </summary>
    private static void PreloadReferencedAssemblies()
    {
        var loaded = new HashSet<string>(
            AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetName().Name ?? string.Empty),
            StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<Assembly>(AppDomain.CurrentDomain.GetAssemblies());
        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is null || !loaded.Add(reference.Name))
                    continue;
                try
                {
                    pending.Push(Assembly.Load(reference));
                }
                catch (Exception exception) when (exception is IOException or BadImageFormatException)
                {
                    // Assemblies missing from the distribution are not needed by the application anyway.
                }
            }
        }
    }

    /// <summary>
    /// Puts the new build in place of the current one. Windows allows renaming
    /// a running exe, so the replacement happens directly from this process: no
    /// helper script and no waiting for the application to exit is needed.
    /// Administrator rights are requested only where the application directory
    /// is closed for writing - for example, if the portable file lives in Program Files.
    /// </summary>
    private async Task ApplyUpdateAsync(string downloadedPath, CancellationToken cancellationToken)
    {
        var targetPath = ResolveTargetPath();
        var backupPath = ChooseBackupPath(targetPath);

        if (!TryReplaceInPlace(downloadedPath, targetPath, backupPath))
            await ReplaceElevatedAsync(downloadedPath, targetPath, backupPath, cancellationToken);

        HideBackup(backupPath);
        TryDeleteDirectory(Path.GetDirectoryName(downloadedPath));
    }

    /// <summary>
    /// The name for the previous build. The version is usually enough, but if the file from the previous
    /// update is still in use, we take a unique name - otherwise the rename
    /// would fail and the application would request administrator rights for nothing.
    /// </summary>
    private string ChooseBackupPath(string targetPath)
    {
        var backupPath = $"{targetPath}.{CurrentVersion.ToString(3)}{BackupSuffix}";
        TryDeleteFile(backupPath);
        return File.Exists(backupPath)
            ? $"{targetPath}.{CurrentVersion.ToString(3)}-{Environment.TickCount64:x}{BackupSuffix}"
            : backupPath;
    }

    private static string ResolveTargetPath()
    {
        var targetPath = Environment.ProcessPath
            ?? throw new InvalidOperationException(L.T(
                "Не удалось определить путь к приложению.",
                "The application path is unavailable.",
                "无法确定应用程序路径。"));
        if (!string.Equals(Path.GetExtension(targetPath), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T(
                "Автообновление доступно только для собранного exe-файла.",
                "Automatic update is available only for the packaged exe.",
                "自动更新仅适用于打包后的 exe 文件。"));
        return targetPath;
    }

    /// <summary>
    /// Returns false if the application directory is protected and the replacement is possible
    /// only with elevated rights. If copying fails, the previous build
    /// is returned to its place, otherwise the application would disappear from its directory.
    /// </summary>
    private static bool TryReplaceInPlace(string downloadedPath, string targetPath, string backupPath)
    {
        // A previous attempt could leave a backup without a target: without restoring it,
        // File.Move below would fail with FileNotFoundException and go to UAC again.
        if (!File.Exists(targetPath))
            TryRestore(backupPath, targetPath);

        try
        {
            File.Move(targetPath, backupPath);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            AppLog.Info($"In-place application update is unavailable: {exception.Message}");
            return false;
        }

        try
        {
            File.Move(downloadedPath, targetPath);
            return true;
        }
        catch
        {
            TryRestore(backupPath, targetPath);
            throw;
        }
    }

    private static async Task ReplaceElevatedAsync(
        string downloadedPath,
        string targetPath,
        string backupPath,
        CancellationToken cancellationToken)
    {
        static string PsLiteral(string value) => "'" + value.Replace("'", "''") + "'";
        // First a copy next to the target file and only then the replacement: if
        // the copy fails (disk full, antivirus), the previous exe stays
        // in place. A failure of the rename itself is rolled back inside the script.
        var tempPath = targetPath + TempSuffix;
        var script = "$ErrorActionPreference='Stop';"
            + "try {"
            + $"Copy-Item -LiteralPath {PsLiteral(downloadedPath)} -Destination {PsLiteral(tempPath)} -Force;"
            + $"Move-Item -LiteralPath {PsLiteral(targetPath)} -Destination {PsLiteral(backupPath)} -Force;"
            + "try {"
            + $"Move-Item -LiteralPath {PsLiteral(tempPath)} -Destination {PsLiteral(targetPath)} -Force"
            + "} catch {"
            + $"if (Test-Path -LiteralPath {PsLiteral(backupPath)}) {{ Move-Item -LiteralPath {PsLiteral(backupPath)} -Destination {PsLiteral(targetPath)} -Force }};"
            + "throw }"
            + "} catch {"
            // A failed copy must not leave half of the new exe next to the app:
            // the folder may be closed to the normal process, so only this
            // script can remove the leftover.
            + $"Remove-Item -LiteralPath {PsLiteral(tempPath)} -Force -ErrorAction SilentlyContinue;"
            + "throw }";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        Process? started;
        try
        {
            started = Process.Start(startInfo);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            // The user closed the UAC prompt - that is a refusal, not an error.
            throw new OperationCanceledException(cancellationToken);
        }

        using var process = started
            ?? throw new InvalidOperationException(L.T(
                "Не удалось запустить обновление приложения.",
                "Could not start the application updater.",
                "无法启动更新程序。"));
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            // The script rolls back on its own, but if it still left the application without
            // an exe, we restore the previous build - otherwise Run would point at nothing.
            TryRestore(backupPath, targetPath);
            throw new IOException(L.T(
                "Не удалось заменить файл приложения.",
                "Could not replace the application file.",
                "无法替换应用程序文件。"));
        }
    }

    /// <summary>
    /// Starts the updated build. The previous process still holds the single-instance
    /// mutex, so the new one receives its pid and waits for it
    /// to exit. The launch comes from the current process, so the new copy
    /// inherits normal user rights rather than installer rights.
    /// </summary>
    private static void StartUpdatedApplication()
    {
        var targetPath = ResolveTargetPath();
        var startInfo = new ProcessStartInfo(targetPath)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(targetPath) ?? string.Empty
        };
        startInfo.ArgumentList.Add(RestartArgument);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        _ = Process.Start(startInfo)
            ?? throw new InvalidOperationException(L.T(
                "Не удалось перезапустить приложение.",
                "Could not restart the application.",
                "无法重新启动程序。"));
    }

    /// <summary>
    /// Removes traces of a past update: the previous exe, the downloaded files and the
    /// staging area of a driver download that was interrupted or abandoned (the driver
    /// window removes its own directory after saving, this covers the rest).
    /// </summary>
    internal static void RemoveUpdateLeftovers()
    {
        try
        {
            var targetPath = Environment.ProcessPath;
            var directory = targetPath is null ? null : Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(targetPath) && !string.IsNullOrEmpty(directory)
                && Directory.Exists(directory))
            {
                foreach (var leftover in Directory.EnumerateFiles(
                             directory, $"{Path.GetFileName(targetPath)}.*{BackupSuffix}"))
                    TryDeleteFile(leftover);
                // A failed update through UAC could leave half of the new exe behind.
                // The script now removes it itself - this is only a fallback.
                TryDeleteFile(targetPath + TempSuffix);
            }
            TryDeleteDirectory(UpdateRoot);
            TryDeleteDirectory(DriverUpdateRoot);
        }
        catch (Exception exception)
        {
            AppLog.Error("Application update cleanup failed", exception);
        }
    }

    private static void HideBackup(string path)
    {
        try
        {
            if (File.Exists(path))
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryRestore(string backupPath, string targetPath)
    {
        try
        {
            if (File.Exists(backupPath) && !File.Exists(targetPath))
                File.Move(backupPath, targetPath);
        }
        catch (Exception exception)
        {
            AppLog.Error("Rolling back the application update failed", exception);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string? path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool TryParseVersion(string? text, out Version version)
    {
        var value = (text ?? string.Empty).Trim().TrimStart('v', 'V');
        var suffix = value.IndexOfAny(['-', '+', ' ']);
        if (suffix >= 0)
            value = value[..suffix];
        return Version.TryParse(value, out version!);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HonorMagicBookHelper/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
