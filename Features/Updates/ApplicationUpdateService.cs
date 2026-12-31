using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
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
    string Sha256);

internal sealed record ApplicationUpdateCheck(
    Version? LatestVersion,
    ApplicationUpdate? Update);

/// <summary>
/// GitHub answered 403 or 429 for its hourly request quota. The network is fine and the same
/// check succeeds after the window rolls or from another exit address, so the page reports it
/// as its own state instead of "GitHub did not answer".
/// </summary>
internal sealed class ApplicationUpdateRateLimitException()
    : Exception("GitHub rate limit reached for this address.");

/// <summary>What the update is doing at the moment; the callers turn this into one line of text.</summary>
internal enum ApplicationUpdatePhase
{
    Connecting,
    Downloading,
    Verifying,
    Installing
}

/// <summary>
/// One report of the download: the phase, the share of the file that has arrived and the
/// byte counts behind it. <see cref="Total"/> is zero when the server does not announce a
/// size, and then only the amount received can be shown.
/// </summary>
internal sealed record ApplicationUpdateProgress(
    ApplicationUpdatePhase Phase,
    int Percent,
    long Received,
    long Total)
{
    /// <summary>
    /// The line the panel and the driver window show while the update runs. The amount of
    /// data is part of it: a bar that stays at the same percentage for a minute is
    /// indistinguishable from a bar that stopped moving because the connection died.
    /// </summary>
    internal string Caption() => Phase switch
    {
        ApplicationUpdatePhase.Connecting => L.T("Подключение…", "Connecting…", "正在连接…"),
        ApplicationUpdatePhase.Downloading => Total > 0
            ? string.Format(
                L.T("Загрузка… {0}% ({1} из {2})", "Downloading… {0}% ({1} of {2})", "正在下载… {0}%（{1} / {2}）"),
                Percent,
                Size(Received),
                Size(Total))
            : string.Format(
                L.T("Загрузка… {0}", "Downloading… {0}", "正在下载… {0}"), Size(Received)),
        ApplicationUpdatePhase.Verifying => L.T("Проверка файла…", "Verifying the file…", "正在校验文件…"),
        _ => L.T("Установка и перезапуск…", "Installing and restarting…", "正在替换程序并重启…")
    };

    private static string Size(long bytes)
        => (bytes / (1024d * 1024d)).ToString("0.0", CultureInfo.CurrentCulture)
            + L.T(" МБ", " MB", " MB");
}

internal sealed class ApplicationUpdateService
{
    /// <summary>Startup argument for the new build: wait for the previous process to exit.</summary>
    internal const string RestartArgument = "--restart-after";

    /// <summary>
    /// Set while an update is being downloaded and installed. Only one may run: a second
    /// one would race with the first over the downloaded file, the backup name and the
    /// restart. The settings page and the driver window can both start it.
    /// </summary>
    private static int _applying;
    private static ApplicationUpdate? _activeUpdate;
    private static ApplicationUpdateProgress? _activeProgress;
    private static Exception? _lastFailure;
    private static readonly Lock ActiveStateLock = new();

    internal static event Action? ActiveStateChanged;

    /// <summary>
    /// True while another window - or the same window before it was rebuilt by a language
    /// or theme change - is already downloading the update.
    /// </summary>
    internal static bool IsApplying => Volatile.Read(ref _applying) != 0;

    internal static ApplicationUpdate? ActiveUpdate
    {
        get { lock (ActiveStateLock) return _activeUpdate; }
    }

    internal static ApplicationUpdateProgress? LatestProgress
    {
        get { lock (ActiveStateLock) return _activeProgress; }
    }

    internal static Exception? LastFailure
    {
        get { lock (ActiveStateLock) return _lastFailure; }
    }

    /// <summary>
    /// The server is considered gone when nothing arrives for this long. The HTTP client's
    /// own ten-minute budget is far too coarse to tell a slow download from a dead one.
    /// </summary>
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long the release file may take to answer the request itself. Without it a
    /// connection that never answers stays on "Connecting…" for ten minutes.
    /// </summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(120);

    private const string BackupSuffix = ".old";
    private const string TempSuffix = ".new";

    private const string Repository = "rd-zzzz/Honor-MagicBook-Helper";
    private const string AssetName = "HonorMagicBookHelper.exe";

    private static readonly Uri LatestReleaseApi =
        new($"https://api.github.com/repos/{Repository}/releases/latest");

    private static readonly Uri LatestReleasePage =
        new($"https://github.com/{Repository}/releases/latest");

    /// <summary>The release list, for the About card and for whoever wants to read the notes.</summary>
    internal static readonly Uri ReleasesPage =
        new($"https://github.com/{Repository}/releases");

    // Where GitHub itself sends a release asset: the api answer names github.com, and the
    // redirect that serves the bytes goes to one of the asset stores.
    private static readonly string[] ReleaseAssetHosts =
    [
        "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"
    ];

    // A proxy attempt is capped well below the check's own deadline so a proxy that accepts
    // the connection and then says nothing still leaves time for the direct retry.
    private static readonly TimeSpan ProxyAttemptTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ProxyProbeTimeout = TimeSpan.FromMilliseconds(300);

    private static readonly HttpClient DirectHttp = CreateHttpClient(proxy: null);
    private static readonly object ProxiedHttpLock = new();
    private static HttpClient? _proxiedHttp;
    private static Uri? _proxiedHttpFor;
    private static string? _proxiedHttpOverrides;

    private static string UpdateRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper", "AppUpdates");

    internal static string DriverUpdateRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper", "DriverUpdates");

    internal Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);

    /// <summary>
    /// Checks the latest release. Null for other non-2xx replies (for example a proxy 502):
    /// the check said nothing about the presence of an update. Rate-limited 403/429 throws
    /// <see cref="ApplicationUpdateRateLimitException"/>.
    /// </summary>
    internal async Task<ApplicationUpdateCheck?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        checkCancellation.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await GetAsync(LatestReleaseApi, checkCancellation.Token);
        if (!response.IsSuccessStatusCode)
        {
            var remaining = response.Headers.TryGetValues("x-ratelimit-remaining", out var values)
                ? values.FirstOrDefault()
                : null;
            if (IsRateLimited(response.StatusCode, remaining))
            {
                AppLog.Info($"Application update check is rate limited: "
                    + $"{(int)response.StatusCode} ({response.ReasonPhrase})");
                throw new ApplicationUpdateRateLimitException();
            }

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

        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True
            || root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
            return new ApplicationUpdateCheck(latestVersion, null);

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return new ApplicationUpdateCheck(latestVersion, null);
        foreach (var asset in assets.EnumerateArray())
        {
            var assetName = asset.TryGetProperty("name", out var name) ? name.GetString() : null;
            if (!string.Equals(assetName, AssetName, StringComparison.OrdinalIgnoreCase))
                continue;

            var downloadText = asset.TryGetProperty("browser_download_url", out var downloadElement)
                ? downloadElement.GetString()
                : null;
            var size = asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var value)
                ? value
                : 0;
            var digest = asset.TryGetProperty("digest", out var digestElement)
                ? digestElement.GetString()
                : null;
            var sha256 = digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true
                ? digest[7..]
                : null;

            // Accept only the exact release asset URL with positive size and a full SHA-256 digest:
            // without them there is nothing reliable to verify after download or after an elevated copy.
            if (!IsValidReleaseAsset(tag, assetName, downloadText, size, sha256)
                || !Uri.TryCreate(downloadText, UriKind.Absolute, out var downloadUrl))
            {
                AppLog.Error($"Ignoring an unverified application release asset for {tag}: {downloadText ?? "(missing)"}");
                continue;
            }

            var pageText = root.TryGetProperty("html_url", out var page) ? page.GetString() : null;
            var releasePage = Uri.TryCreate(pageText, UriKind.Absolute, out var pageUrl)
                && string.Equals(pageUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && IsHostWithin(pageUrl.Host, "github.com")
                ? pageUrl
                : LatestReleasePage;
            return new ApplicationUpdateCheck(latestVersion,
                new ApplicationUpdate(latestVersion, downloadUrl, releasePage, size, sha256!));
        }
        return new ApplicationUpdateCheck(latestVersion, null);
    }

    /// <summary>
    /// Downloads the release next to the running exe, verifies it, replaces the file and
    /// starts the new build. Progress stages cover connecting, downloading, verifying, and
    /// installing; a stalled connection throws a timeout error.
    /// </summary>
    internal async Task DownloadAndRestartAsync(
        ApplicationUpdate update,
        IProgress<ApplicationUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var lease = MaintenanceGate.TryEnter();
        if (lease is null || DriverTransferService.HasActiveTransfer())
            throw new InvalidOperationException(MaintenanceGate.BusyMessage);

        if (Interlocked.CompareExchange(ref _applying, 1, 0) != 0)
            throw new InvalidOperationException(L.T(
                "Обновление уже загружается.",
                "An update is already being downloaded.",
                "更新正在下载中。"));

        lock (ActiveStateLock)
        {
            _activeUpdate = update;
            _activeProgress = new ApplicationUpdateProgress(ApplicationUpdatePhase.Connecting, 0, 0, 0);
            _lastFailure = null;
        }
        ActiveStateChanged?.Invoke();

        IProgress<ApplicationUpdateProgress> trackedProgress = new Progress<ApplicationUpdateProgress>(report =>
        {
            lock (ActiveStateLock)
                _activeProgress = report;
            progress?.Report(report);
            ActiveStateChanged?.Invoke();
        });

        try
        {
            var updateDirectory = Path.Combine(UpdateRoot, update.Version.ToString());
            Directory.CreateDirectory(updateDirectory);
            var downloadedPath = Path.Combine(updateDirectory, "HonorMagicBookHelper.exe");

            await DownloadFileAsync(update, downloadedPath, trackedProgress, cancellationToken);
            trackedProgress.Report(new ApplicationUpdateProgress(
                ApplicationUpdatePhase.Verifying, 100, update.Size, update.Size));
            await ValidateDownloadedApplicationAsync(downloadedPath, update, cancellationToken);
            PreloadReferencedAssemblies();
            trackedProgress.Report(new ApplicationUpdateProgress(
                ApplicationUpdatePhase.Installing, 100, update.Size, update.Size));
            await ApplyUpdateAsync(downloadedPath, update.Sha256, cancellationToken);
            StartUpdatedApplication();
            Application.Exit();
        }
        catch (Exception exception)
        {
            lock (ActiveStateLock)
                _lastFailure = exception;
            throw;
        }
        finally
        {
            lock (ActiveStateLock)
            {
                _activeUpdate = null;
                _activeProgress = null;
            }
            Volatile.Write(ref _applying, 0);
            ActiveStateChanged?.Invoke();
        }
    }

    /// <summary>
    /// The transfer alone: connects, writes the file and reports the connecting and
    /// downloading phases. Kept apart from the installation because this is the part that
    /// depends on the network - it is the one with the two deadlines - while everything
    /// after it is local file work.
    /// </summary>
    internal async Task DownloadFileAsync(
        ApplicationUpdate update,
        string downloadedPath,
        IProgress<ApplicationUpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new ApplicationUpdateProgress(ApplicationUpdatePhase.Connecting, 0, 0, 0));
        using var response = await ConnectAsync(update.DownloadUrl, cancellationToken);
        response.EnsureSuccessStatusCode();

        // The handler follows redirects, so the address that answered is not necessarily the
        // one that was asked. The bytes are only taken from GitHub's own asset stores: the
        // answer names github.com, and the transfer itself is served from a store address.
        var finalHost = response.RequestMessage?.RequestUri?.Host;
        if (finalHost is null || !IsReleaseAssetHost(finalHost))
        {
            AppLog.Error($"The application update was redirected to {finalHost ?? "an unknown host"}");
            throw new InvalidOperationException(L.T(
                "Файл обновления пришёл с чужого адреса. Загрузка остановлена.",
                "The update file came from a foreign address. The download was stopped.",
                "更新文件来自其他地址，已停止下载。"));
        }

        var total = response.Content.Headers.ContentLength ?? update.Size;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var destination = new FileStream(
            downloadedPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        // One deadline for the whole transfer, restarted before every read: a read
        // that returns nothing for a minute is a dead connection, not a slow one.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var buffer = new byte[81920];
        long written = 0;
        var lastPercent = -1;
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            int read;
            try
            {
                read = await source.ReadAsync(buffer, stall.Token);
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested && stall.IsCancellationRequested)
            {
                throw new TimeoutException(string.Format(
                    L.T("Сервер не присылал данные {0} секунд: загрузка остановлена.",
                        "The server sent nothing for {0} seconds: the download was stopped.",
                        "服务器 {0} 秒内没有发送数据：下载已中止。"),
                    (int)StallTimeout.TotalSeconds));
            }

            if (read == 0)
                break;

            if (update.Size > 0 && written + read > update.Size)
            {
                destination.Close();
                TryDeleteFile(downloadedPath);
                throw new InvalidDataException(L.T(
                    "Размер загруженного обновления превышает указанный в релизе.",
                    "The downloaded update exceeded the size announced by the release.",
                    "更新文件超出发布信息声明的大小，已中止下载。"));
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            written += read;
            var percent = total > 0 ? (int)Math.Clamp(written * 100 / total, 0, 100) : 0;
            // One report per percentage point rather than per 80 KB: a hundred messages
            // fill a bar, a thousand of them only flood the UI thread.
            if (percent == lastPercent && written != total)
                continue;
            lastPercent = percent;
            progress?.Report(new ApplicationUpdateProgress(
                ApplicationUpdatePhase.Downloading, percent, written, total));
        }
    }

    /// <summary>
    /// The request for the release file, with its own deadline: a connection that never
    /// answers would otherwise keep the page on "Connecting…" until the HTTP client's own
    /// ten-minute budget expires. Only the response headers are awaited here; the transfer
    /// itself has the stall limit in <see cref="DownloadAndRestartAsync"/>.
    /// </summary>
    private static async Task<HttpResponseMessage> ConnectAsync(Uri url, CancellationToken cancellationToken)
    {
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connect.CancelAfter(ConnectTimeout);
        try
        {
            return await GetAsync(url, connect.Token);
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested && connect.IsCancellationRequested)
        {
            throw new TimeoutException(string.Format(
                L.T("Сервер не ответил за {0} секунд: загрузка не начата.",
                    "The server did not answer within {0} seconds: the download was not started.",
                    "服务器 {0} 秒内没有响应：下载未开始。"),
                (int)ConnectTimeout.TotalSeconds));
        }
    }

    /// <summary>
    /// The one place the update traffic leaves the machine. The system proxy is used when
    /// Windows has one, because a tunnel configured as a system proxy never reaches the
    /// process that connects directly; it is dropped for a direct connection when nothing
    /// listens on it or when it refuses the request, and never because of an HTTP status -
    /// a 403 or a 502 is GitHub's answer and repeating it directly would spend it twice.
    /// </summary>
    private static async Task<HttpResponseMessage> GetAsync(Uri url, CancellationToken cancellationToken)
    {
        var route = SystemProxyRoute.ReadSettings(url);
        if (route is not null
            && route.Overrides?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(entry => entry == "*") == true)
        {
            route = null;
        }
        if (route is not null && !await SystemProxyRoute.IsListeningAsync(route.Proxy, ProxyProbeTimeout))
        {
            AppLog.Info($"Nothing listens on the system proxy {route.Proxy}; update requests connect directly");
            route = null;
        }

        if (route is null)
            return await DirectHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        try
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(ProxyAttemptTimeout);
            // Keep the full bypass table on the client so every redirect hop is evaluated
            // independently (e.g. github.com bypassed while release-assets goes via proxy).
            AppLog.Info(route.IsBypassed(url)
                ? $"Update request to {url.Host} bypasses the system proxy {route.Proxy} (redirects remain proxy-aware)"
                : $"Update request to {url.Host} goes through the system proxy {route.Proxy}");
            return await ProxiedHttp(route)
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, attempt.Token);
        }
        catch (Exception exception) when (SystemProxyRoute.IsConnectionFailure(exception, cancellationToken))
        {
            AppLog.Info($"The system proxy {route.Proxy} did not answer ({exception.GetType().Name}: "
                + $"{exception.Message}); retrying directly");
            return await DirectHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
    }

    /// <summary>
    /// One client per proxy address and bypass rule set, kept for the process. The previous
    /// one is left to the garbage collector instead of being disposed: a download may still
    /// be reading its response body, and the settings change at most a handful of times.
    /// </summary>
    private static HttpClient ProxiedHttp(SystemProxyRoute route)
    {
        lock (ProxiedHttpLock)
        {
            if (_proxiedHttp is null
                || !Equals(_proxiedHttpFor, route.Proxy)
                || !string.Equals(_proxiedHttpOverrides, route.Overrides, StringComparison.OrdinalIgnoreCase))
            {
                _proxiedHttp = CreateHttpClient(route);
                _proxiedHttpFor = route.Proxy;
                _proxiedHttpOverrides = route.Overrides;
            }

            return _proxiedHttp;
        }
    }

    private static async Task ValidateDownloadedApplicationAsync(
        string path,
        ApplicationUpdate update,
        CancellationToken cancellationToken)
    {
        if (update.Size <= 0 || new FileInfo(path).Length != update.Size)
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

        if (!IsValidSha256Hex(update.Sha256))
            throw new InvalidDataException(L.T(
                "В релизе отсутствует корректная контрольная сумма SHA-256.",
                "The release is missing a valid SHA-256 checksum.",
                "发布信息缺少有效的 SHA-256 校验和。"));

        await using (var stream = File.OpenRead(path))
        {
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
    /// Puts the new build in place of the current one. Writable directories are replaced
    /// directly in place (Windows allows renaming a running exe); protected directories fall
    /// back to an elevated PowerShell helper script.
    /// </summary>
    private async Task ApplyUpdateAsync(string downloadedPath, string sha256, CancellationToken cancellationToken)
    {
        var targetPath = ResolveTargetPath();
        var versionText = CurrentVersion.ToString(3);
        var defaultBackupPath = $"{targetPath}.{versionText}{BackupSuffix}";
        string? restoreBackupPath = null;

        // Restore any orphaned backup BEFORE ChooseBackupPath deletes the default .old file;
        // otherwise retrying after an interrupted replace can erase the only copy of the old exe.
        var restoreCandidate = FindRestoreCandidate(
            targetPath,
            defaultBackupPath,
            File.Exists,
            EnumerateBackups);
        if (restoreCandidate is not null)
        {
            try
            {
                File.Move(restoreCandidate, targetPath);
            }
            catch (UnauthorizedAccessException)
            {
                // Protected folder: keep the backup intact and let the elevated script restore it first.
                restoreBackupPath = restoreCandidate;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not restore the previous application build before updating", exception);
                throw;
            }
        }

        var backupPath = restoreBackupPath is not null
            ? restoreBackupPath
            : SelectBackupPath(
                targetPath,
                versionText,
                Environment.TickCount64.ToString("x", CultureInfo.InvariantCulture),
                targetExists: File.Exists(targetPath),
                tryDelete: TryDeleteFileReturn,
                exists: File.Exists);

        if (restoreBackupPath is not null || !TryReplaceInPlace(downloadedPath, targetPath, backupPath))
            await ReplaceElevatedAsync(downloadedPath, targetPath, backupPath, sha256, restoreBackupPath, cancellationToken);

        HideBackup(backupPath);
        TryDeleteDirectory(Path.GetDirectoryName(downloadedPath));
    }

    internal static string? FindRestoreCandidate(
        string targetPath,
        string defaultBackupPath,
        Func<string, bool> exists,
        Func<string, IEnumerable<string>> enumerateBackups)
    {
        if (exists(targetPath))
            return null;
        if (exists(defaultBackupPath))
            return defaultBackupPath;
        return enumerateBackups(targetPath).FirstOrDefault(exists);
    }

    internal static string SelectBackupPath(
        string targetPath,
        string versionText,
        string tickSuffix,
        bool targetExists,
        Func<string, bool> tryDelete,
        Func<string, bool> exists)
    {
        var defaultBackupPath = $"{targetPath}.{versionText}{BackupSuffix}";
        if (!targetExists)
            return exists(defaultBackupPath)
                ? $"{targetPath}.{versionText}-{tickSuffix}{BackupSuffix}"
                : defaultBackupPath;

        _ = tryDelete(defaultBackupPath);
        return exists(defaultBackupPath)
            ? $"{targetPath}.{versionText}-{tickSuffix}{BackupSuffix}"
            : defaultBackupPath;
    }

    internal static bool IsVersionedBackup(string targetPath, string candidate)
        => candidate.StartsWith(targetPath + ".", StringComparison.OrdinalIgnoreCase)
            && System.Text.RegularExpressions.Regex.IsMatch(candidate[(targetPath.Length + 1)..],
                @"^\d+\.\d+\.\d+(?:-[0-9a-f]+)?\.old$");

    private static IEnumerable<string> EnumerateBackups(string targetPath)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return [];
        return Directory.EnumerateFiles(directory, $"{Path.GetFileName(targetPath)}.*{BackupSuffix}")
            .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
            .ToArray();
    }

    private static bool TryDeleteFileReturn(string path)
    {
        TryDeleteFile(path);
        return !File.Exists(path);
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
        // the replacement below would fail with FileNotFoundException and go to UAC again.
        if (!File.Exists(targetPath))
            TryRestore(backupPath, targetPath);

        var stagingPath = targetPath + TempSuffix;
        try
        {
            // The download sits under the local application data, usually on another volume,
            // and Replace works only inside one: the file is copied next to the target first.
            // That copy is also the first thing that fails when the directory is closed for
            // writing, and at that point nothing has been touched yet.
            File.Copy(downloadedPath, stagingPath, overwrite: true);
            // One call rather than two moves: the pair leaves a moment where the target does
            // not exist, and a failure between them - twice in a row - would leave the
            // application directory with no exe at all. Replace puts the copy of the old file
            // aside and the new file in place as one operation.
            File.Replace(stagingPath, targetPath, backupPath, ignoreMetadataErrors: true);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            // The directory is closed for writing (Program Files), or the file system refuses
            // the replace: the elevated path copies and then moves, which handles both.
            TryDeleteFile(stagingPath);
            AppLog.Info($"In-place application update is unavailable: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// Replaces a protected executable using an elevated PowerShell process.
    /// Because the downloaded file sits in the user profile, another process running as the
    /// same user could swap it between validation and the elevated copy. The elevated script
    /// therefore verifies the SHA-256 hash of the staged copy inside the protected folder
    /// before moving the existing executable aside.
    /// </summary>
    private static async Task ReplaceElevatedAsync(
        string downloadedPath,
        string targetPath,
        string backupPath,
        string sha256,
        string? restoreBackupPath,
        CancellationToken cancellationToken)
    {
        static string PsLiteral(string value) => "'" + value.Replace("'", "''") + "'";
        var tempPath = targetPath + TempSuffix;
        var restoreClause = restoreBackupPath is null
            ? string.Empty
            : $"if (-not (Test-Path -LiteralPath {PsLiteral(targetPath)}) -and (Test-Path -LiteralPath {PsLiteral(restoreBackupPath)})) {{ Move-Item -LiteralPath {PsLiteral(restoreBackupPath)} -Destination {PsLiteral(targetPath)} -Force }};"
                + $"if (-not (Test-Path -LiteralPath {PsLiteral(targetPath)})) {{ throw 'missing-target' }};";
        // The running image may still be locked. Keep this rollback copy hidden until
        // the next elevated replacement and prune only our versioned backup names.
        var cleanup = string.Concat(EnumerateBackups(targetPath)
            .Where(path => !string.Equals(path, backupPath, StringComparison.OrdinalIgnoreCase)
                && IsVersionedBackup(targetPath, path))
            .Select(path => $"Remove-Item -LiteralPath {PsLiteral(path)} -Force -ErrorAction SilentlyContinue;"));
        var script = "$ErrorActionPreference='Stop';"
            + "try {"
            + restoreClause
            + $"Copy-Item -LiteralPath {PsLiteral(downloadedPath)} -Destination {PsLiteral(tempPath)} -Force;"
            + $"if ((Get-FileHash -LiteralPath {PsLiteral(tempPath)} -Algorithm SHA256).Hash -ne {PsLiteral(sha256.ToUpperInvariant())}) {{ throw 'hash' }};"
            + $"Move-Item -LiteralPath {PsLiteral(targetPath)} -Destination {PsLiteral(backupPath)} -Force;"
            + "try {"
            + $"Move-Item -LiteralPath {PsLiteral(tempPath)} -Destination {PsLiteral(targetPath)} -Force"
            + "} catch {"
            + $"if (Test-Path -LiteralPath {PsLiteral(backupPath)}) {{ Move-Item -LiteralPath {PsLiteral(backupPath)} -Destination {PsLiteral(targetPath)} -Force }};"
            + "throw }"
            + "} catch {"
            + $"Remove-Item -LiteralPath {PsLiteral(tempPath)} -Force -ErrorAction SilentlyContinue;"
            + "throw };"
            + $"try {{ $b=Get-Item -LiteralPath {PsLiteral(backupPath)} -Force; $b.Attributes=$b.Attributes -bor [IO.FileAttributes]::Hidden }} catch {{}};"
            + cleanup;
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
        using var replaceTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        replaceTimeout.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(replaceTimeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(L.T(
                "Замена файла приложения превысила время ожидания.",
                "Replacing the application file timed out.",
                "替换程序文件超时。"));
        }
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
    internal static void RemoveInstalledBackups()
    {
        try
        {
            var targetPath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(targetPath))
                return;
            foreach (var leftover in EnumerateBackups(targetPath))
                TryDeleteFile(leftover);
            TryDeleteFile(targetPath + TempSuffix);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not remove installed update backups", exception);
        }
    }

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

    internal static bool IsValidReleaseAsset(
        string? tag, string? assetName, string? downloadUrl, long size, string? sha256)
    {
        if (string.IsNullOrWhiteSpace(tag)
            || tag.IndexOfAny(['/', '\\', '?', '#', ' ']) >= 0
            || tag.Contains("..", StringComparison.Ordinal))
            return false;

        if (!string.Equals(assetName, AssetName, StringComparison.OrdinalIgnoreCase))
            return false;

        var expectedUrl = $"https://github.com/{Repository}/releases/download/{tag}/{AssetName}";
        return string.Equals(downloadUrl, expectedUrl, StringComparison.OrdinalIgnoreCase)
            && size > 0
            && IsValidSha256Hex(sha256);
    }

    private static bool IsValidSha256Hex(string? sha256)
        => sha256 is { Length: 64 } && sha256.All(char.IsAsciiHexDigit);

    private static bool IsReleaseAssetHost(string host)
        => ReleaseAssetHosts.Any(domain => IsHostWithin(host, domain));

    /// <summary>
    /// The hourly limit answers 403 with "x-ratelimit-remaining: 0"; the secondary limit
    /// answers 429 without that header. A 403 from a blocked user agent carries no such
    /// header and must not be read as "wait an hour".
    /// </summary>
    internal static bool IsRateLimited(HttpStatusCode statusCode, string? remaining)
        => statusCode == HttpStatusCode.TooManyRequests
            || statusCode == HttpStatusCode.Forbidden && remaining == "0";

    /// <summary>Equal to the domain or below it: "github.com" matches, "notgithub.com" does not.</summary>
    private static bool IsHostWithin(string host, string domain)
        => string.Equals(host, domain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    private static HttpClient CreateHttpClient(IWebProxy? proxy)
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = proxy is not null,
            Proxy = proxy
        })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HonorMagicBookHelper/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
