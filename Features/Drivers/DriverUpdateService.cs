using System.Buffers;
using System.IO.Compression;
using System.Globalization;
using System.Management;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal sealed record DriverComponent(
    int Id,
    string Name,
    string DisplayName,
    string CurrentVersion,
    string PackageType,
    string? DeviceName = null,
    string? AppName = null);

internal sealed record DriverUpdate(
    DriverComponent Component,
    string Version,
    string VersionId,
    string DownloadBaseUrl,
    long Size,
    string? Sha256,
    string? ReleaseDate = null,
    bool IsUpdate = true,
    string? PackageTitle = null,
    bool BiosVerified = false);

internal enum DriverDownloadPhase
{
    Connecting,
    Downloading,
    Verifying
}

internal readonly record struct DriverDownloadProgress(
    DriverDownloadPhase Phase,
    long BytesWritten,
    long? TotalBytes);

internal enum DriverPlatformStatus
{
    Succeeded,
    Rejected,
    Failed
}

internal enum DriverSupportStatus
{
    Skipped,
    Matched,
    NoCatalogMatch,
    AmbiguousMatch,
    Incomplete,
    Failed
}

internal enum DriverCheckUiStatus
{
    FullyChecked,
    PartiallyChecked,
    ModelNotMatched,
    ModelAmbiguous,
    PartialCatalogUnmatched,
    PartialCatalogAmbiguous,
    PlatformRejected,
    ServerNoResponse
}

internal sealed record DriverCheckResult(
    IReadOnlyList<DriverComponent> Components,
    IReadOnlyList<DriverUpdate> Updates,
    IReadOnlyDictionary<int, string> AvailableVersions,
    bool IsComplete = true,
    bool PlatformSucceeded = true,
    IReadOnlySet<int>? AnsweredComponentIds = null,
    DriverPlatformStatus PlatformStatus = DriverPlatformStatus.Succeeded,
    DriverSupportStatus SupportStatus = DriverSupportStatus.Matched,
    string? CatalogName = null,
    bool BiosBlocked = false,
    bool SerialMatched = false,
    bool DownloadCheckIncomplete = false);

internal sealed partial class DriverUpdateService
{
    private const string CheckUrl =
        "https://update.platform.hihonorcloud.com/hid_and_common/v2/CheckEx.action?latest=true&verType=true&defenceHijack=true";
    private const string LaptopProductId = "CMCG10000120";
    private const int SupportRequestConcurrency = 6;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DownloadStallTimeout = TimeSpan.FromMinutes(1);

    // Driver endpoints must not inherit a stale local WinINET proxy.  A number
    // of VPN/proxy clients leave 127.0.0.1 configured after they stop, which
    // otherwise turns every update check into a timeout.
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseProxy = false,
        // HONOR catalogs return bulky JSON, and requests are seconds apart:
        // compression and connection reuse noticeably shorten
        // the check time.
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    internal async Task<DriverCheckResult> CheckAsync(
        CancellationToken cancellationToken = default)
    {
        var installedComponents = await ReadInstalledComponentsAsync(cancellationToken);
        return await CheckAsync(installedComponents, cancellationToken);
    }

    internal async Task<IReadOnlyList<DriverComponent>> ReadInstalledComponentsAsync(
        CancellationToken cancellationToken = default)
        => await Task.Run(ReadInstalledComponents, cancellationToken);

    internal async Task<IReadOnlyList<DriverComponent>> BuildDeviceListAsync(
        CancellationToken cancellationToken = default)
        => AddMissingCatalogComponents(await ReadInstalledComponentsAsync(cancellationToken));

    internal async Task<DriverCheckResult> CheckAsync(
        IReadOnlyList<DriverComponent> installedComponents,
        CancellationToken cancellationToken = default,
        CatalogMatch? confirmedCatalog = null)
    {
        var requestComponents = AddMissingCatalogComponents(installedComponents);
        // Keep synthetic support-only IDs (>= 100, e.g. split AMD chipset packages) out of the
        // update-platform API, while still passing every positive component ID (including >= 100)
        // to support catalog matching and coverage checks so installed versions are compared properly.
        var supportRequestComponents = requestComponents.Where(component => component.Id > 0).ToList();
        var serverRequestComponents = supportRequestComponents.Where(component => component.Id < 100).ToList();

        var machine = ReadMachineIdentity();
        var dashboard = string.Join(';', serverRequestComponents.Select(component => $"{component.Name}:{component.CurrentVersion}")) + ";";
        var helperVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? string.Empty;
        var request = new
        {
            components = serverRequestComponents.Select(component => new
            {
                AppName = component.AppName ?? component.Name,
                PackageName = component.Name,
                PackageType = component.PackageType,
                PackageVersionCode = component.CurrentVersion,
                PackageVersionName = helperVersion,
                componentID = component.Id.ToString()
            }),
            rules = new
            {
                C_version = machine.CVersion,
                Dashboard = dashboard,
                DashboardFlash = string.Empty,
                DeviceName = machine.DeviceName,
                FirmWare = string.Empty,
                Language = System.Globalization.CultureInfo.CurrentUICulture.Name,
                OS = Environment.OSVersion.VersionString,
                deviceId = string.Empty,
                udid = string.Empty
            }
        };

        AppLog.Info($"Checking HONOR driver updates for {machine.DeviceName}/{machine.CVersion}; "
            + $"{installedComponents.Count} detected, {serverRequestComponents.Count} requested");
        AppLog.Info($"Installed component versions: {dashboard}");

        var platformTask = CheckAndFilterPlatformAsync(request, serverRequestComponents, cancellationToken);
        using var supportSiteCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var supportSiteTask = CheckSupportSiteAsync(machine, supportRequestComponents, supportSiteCts.Token, confirmedCatalog);

        IReadOnlyList<DriverUpdate> apiUpdates;
        IReadOnlyDictionary<int, string> apiVersions;
        IReadOnlyList<DriverUpdate> availableApiUpdates;
        DriverPlatformStatus platformStatus;
        bool platformHasUnverifiedDownloads;
        try
        {
            (apiUpdates, apiVersions, availableApiUpdates, platformStatus, platformHasUnverifiedDownloads) = await platformTask;
        }
        catch
        {
            supportSiteCts.Cancel();
            try
            {
                await supportSiteTask;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                AppLog.Error("HONOR support catalog failed during cancelled update check", exception);
            }
            throw;
        }
        var platformSucceeded = platformStatus == DriverPlatformStatus.Succeeded;
        var platformHasMissingDownloads = availableApiUpdates.Count < apiUpdates.Count || platformHasUnverifiedDownloads;
        // A component the platform did not answer for is not a component that is up to date:
        // on the tested model the platform lists 9 packages where the catalog has 58, and the
        // BIOS version and the firmware packages exist only in the catalog. The catalog is
        // therefore skipped only when the platform covered every component that was asked
        // about - otherwise the BIOS card and a dozen rows would lose their version.
        var platformCoveredIds = availableApiUpdates.Select(update => update.Component.Id).ToHashSet();
        var platformCoversRequest = supportRequestComponents.All(component => platformCoveredIds.Contains(component.Id));

        IReadOnlyList<DriverComponent> siteComponents;
        IReadOnlyList<DriverUpdate> siteUpdates;
        IReadOnlyDictionary<int, string> siteVersions;
        DriverSupportStatus supportStatus;
        string? catalogName = null;
        var biosBlocked = false;
        if (platformSucceeded
            && !platformHasMissingDownloads
            && confirmedCatalog is null
            && platformCoversRequest
            && (availableApiUpdates.Count > 0 || apiVersions.Count > 0))
        {
            supportSiteCts.Cancel();
            try
            {
                await supportSiteTask;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            siteComponents = Array.Empty<DriverComponent>();
            siteUpdates = Array.Empty<DriverUpdate>();
            siteVersions = new Dictionary<int, string>();
            supportStatus = DriverSupportStatus.Skipped;
        }
        else
        {
            (siteComponents, siteUpdates, siteVersions, supportStatus, catalogName, biosBlocked) = await supportSiteTask;
        }
        var siteCheckComplete = supportStatus is DriverSupportStatus.Skipped or DriverSupportStatus.Matched;
        var (availableSiteUpdates, unverifiedSite) = await FilterAvailableDownloadsAsync(siteUpdates, cancellationToken);
        var downloadCheckIncomplete = unverifiedSite || availableSiteUpdates.Count < siteUpdates.Count;
        if (downloadCheckIncomplete)
        {
            siteCheckComplete = false;
            if (supportStatus == DriverSupportStatus.Matched)
                supportStatus = DriverSupportStatus.Incomplete;
        }
        // When several packages map to the same component, prefer one whose version
        // can be compared with the installed driver (and for cameras, prefer the
        // matching branch or newest release date so an older higher-numbered branch
        // cannot shadow a newer release).
        if (confirmedCatalog is not null && availableSiteUpdates.Count == 0)
            throw new InvalidDataException("No usable packages from the selected HONOR family.");
        var updates = availableApiUpdates.Concat(availableSiteUpdates)
            .GroupBy(update => update.Component.Id)
            .Select(SelectPreferredUpdate)
            .ToList();
        var availableVersions = apiVersions.ToDictionary(item => item.Key, item => item.Value);
        foreach (var item in siteVersions)
        {
            if (!availableVersions.TryGetValue(item.Key, out var version)
                || CompareVersions(item.Value, version) > 0)
                availableVersions[item.Key] = item.Value;
        }
        // Keep missing catalog entries visible even when HONOR has no compatible
        // package for this particular model. Previously those entries were used
        // in the request and then discarded unless the server returned a version,
        // which made devices without a detected driver disappear from the UI.
        var components = requestComponents.Concat(siteComponents)
            .GroupBy(component => component.Id)
            .Select(group => group.First())
            .ToList();
        foreach (var update in updates.Where(update => update.IsUpdate))
        {
            AppLog.Info($"Update available for {update.Component.Name}: "
                + $"{update.Component.CurrentVersion} -> {update.Version}");
        }
        var serialMatched = confirmedCatalog is not null && catalogName is not null;
        AppLog.Info($"HONOR driver update check completed; mode={(serialMatched ? "serial" : "anonymous")}, "
            + $"catalogLinksIncomplete={downloadCheckIncomplete}, "
            + $"platform={platformStatus}, support={supportStatus}, "
            + $"{updates.Count(update => update.IsUpdate)} update(s), "
            + $"{updates.Count} package(s)");
        var answeredIds = CollectAnsweredComponentIds(
            apiVersions.Keys,
            availableApiUpdates.Select(update => update.Component.Id),
            siteVersions.Keys,
            availableSiteUpdates.Select(update => update.Component.Id));
        foreach (var missing in apiUpdates.Concat(siteUpdates).Select(item => item.Component.Id)
                     .Except(updates.Select(item => item.Component.Id)))
        {
            answeredIds.Remove(missing);
            availableVersions.Remove(missing);
        }
        return new DriverCheckResult(
            components, updates, availableVersions, siteCheckComplete, platformSucceeded, answeredIds,
            platformStatus, supportStatus, catalogName, biosBlocked, serialMatched, downloadCheckIncomplete);
    }

    internal static DriverCheckUiStatus ClassifyUiStatus(DriverCheckResult result, bool allAnswered)
    {
        if (result.Updates.Count == 0 && !result.IsComplete && result.PlatformStatus != DriverPlatformStatus.Failed)
        {
            if (result.SupportStatus == DriverSupportStatus.AmbiguousMatch)
                return DriverCheckUiStatus.ModelAmbiguous;
            if (result.SupportStatus == DriverSupportStatus.NoCatalogMatch)
                return DriverCheckUiStatus.ModelNotMatched;
        }

        if (result.Updates.Count == 0 && !result.IsComplete && !result.PlatformSucceeded)
            return result.PlatformStatus == DriverPlatformStatus.Rejected
                ? DriverCheckUiStatus.PlatformRejected : DriverCheckUiStatus.ServerNoResponse;

        if (!result.IsComplete && result.PlatformSucceeded && result.Updates.Count > 0)
        {
            if (result.SupportStatus == DriverSupportStatus.AmbiguousMatch)
                return DriverCheckUiStatus.PartialCatalogAmbiguous;
            if (result.SupportStatus == DriverSupportStatus.NoCatalogMatch)
                return DriverCheckUiStatus.PartialCatalogUnmatched;
        }

        return !result.BiosBlocked && result.IsComplete && result.PlatformSucceeded && allAnswered
            ? DriverCheckUiStatus.FullyChecked
            : DriverCheckUiStatus.PartiallyChecked;
    }

    internal static DriverSupportStatus ClassifySupportOutcome(bool hadFailure, bool hadAmbiguous)
        => hadAmbiguous
            ? DriverSupportStatus.AmbiguousMatch
            : hadFailure
                ? DriverSupportStatus.Failed
                : DriverSupportStatus.NoCatalogMatch;

    internal static DriverUpdate SelectPreferredUpdate(IEnumerable<DriverUpdate> candidates)
    {
        var list = candidates.ToList();
        var isCamera = list.Count > 0 && list[0].Component.Id == CameraComponentId;
        Dictionary<(int Major, int Minor), DateTime>? cameraBranchDates = null;
        if (isCamera)
        {
            // Compare different camera Major.Minor branches by each branch's newest release
            // date so an older 2023 1.5.x branch cannot shadow a newer 2026 1.0.x branch when
            // the installed branch is unknown, while still letting VersionParts win over a
            // re-stamped ReleaseDate within the same branch.
            cameraBranchDates = new Dictionary<(int Major, int Minor), DateTime>();
            foreach (var update in list)
            {
                var key = CameraBranchKey(update.Version);
                var date = ParseReleaseDateKey(update.ReleaseDate);
                if (!cameraBranchDates.TryGetValue(key, out var existing) || date > existing)
                    cameraBranchDates[key] = date;
            }
        }

        return list
            .OrderByDescending(update =>
                IsComparableVersion(update.Version, update.Component.CurrentVersion))
            .ThenByDescending(update =>
                isCamera && MatchesMajorMinor(update.Version, update.Component.CurrentVersion))
            .ThenByDescending(update =>
                cameraBranchDates is not null
                    ? cameraBranchDates.GetValueOrDefault(CameraBranchKey(update.Version), DateTime.MinValue)
                    : DateTime.MinValue)
            .ThenByDescending(update => VersionParts(update.Version), VersionPartComparer.Instance)
            .ThenByDescending(update => ParseReleaseDateKey(update.ReleaseDate))
            .First();
    }

    private static (int Major, int Minor) CameraBranchKey(string version)
    {
        if (string.IsNullOrWhiteSpace(version) || IsDateCode(version))
            return (-1, -1);
        var parts = VersionParts(version);
        return parts.Length >= 2 ? (parts[0], parts[1]) : (-1, -1);
    }

    private static bool MatchesMajorMinor(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right) || right == "0")
            return false;
        if (IsDateCode(left) || IsDateCode(right))
            return false;
        var a = VersionParts(left);
        var b = VersionParts(right);
        return a.Length >= 2 && b.Length >= 2 && a[0] == b[0] && a[1] == b[1];
    }

    private static DateTime ParseReleaseDateKey(string? value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date.Date
            : DateTime.MinValue;

    internal static HashSet<int> CollectAnsweredComponentIds(params IEnumerable<int>[] sources)
    {
        var result = new HashSet<int>();
        foreach (var source in sources)
            result.UnionWith(source);
        return result;
    }

    internal static bool AreAllComponentsAnswered(
        IEnumerable<DriverComponent> components,
        IReadOnlySet<int> answeredIds)
    {
        var sawAny = false;
        foreach (var component in components)
        {
            // Catalog-only placeholders without a locally installed/readable version (e.g.
            // optional Intel components absent on this model) may legitimately have no package
            // on either endpoint and must not mark a healthy check incomplete.
            if (component.Id <= 0 || component.Id is 87 or 88
                || string.IsNullOrWhiteSpace(component.CurrentVersion)
                || component.CurrentVersion == "0")
                continue;
            sawAny = true;
            if (!answeredIds.Contains(component.Id))
                return false;
        }
        return sawAny;
    }

    internal static bool ShouldPaintRowAsUpdated(
        bool locallyReadable,
        bool updateAvailable,
        bool componentAnswered,
        bool fullyChecked)
        => locallyReadable && !updateAvailable && (componentAnswered || fullyChecked);

    private static async Task<(IReadOnlyList<DriverUpdate> Updates, bool HasUnverified)> FilterAvailableDownloadsAsync(
        IEnumerable<DriverUpdate> updates,
        CancellationToken cancellationToken)
    {
        // A single package with a relative or broken address used to break the whole check:
        // UriBuilder threw before GroupBy. We simply skip such a package.
        var groups = updates
            .Select(update =>
            {
                try
                {
                    return (Update: update, Url: (Uri?)GetDownloadUrl(update.DownloadBaseUrl));
                }
                catch (Exception exception)
                {
                    AppLog.Error($"Ignoring driver package with invalid URL: "
                        + $"{update.Component.Name} {update.Version}", exception);
                    return (Update: update, Url: null);
                }
            })
            .Where(item => item.Url is not null)
            .GroupBy(item => item.Url!)
            .Select(group => (Url: group.Key, Updates: group.Select(item => item.Update).ToArray()))
            .ToArray();
        var unverified = 0;
        using var requestSlots = new SemaphoreSlim(SupportRequestConcurrency);
        var checks = groups.Select(async group =>
        {
            await requestSlots.WaitAsync(cancellationToken);
            try
            {
                // The download path checks the host both before the request and after
                // all redirects. The probe has to follow the same rule: otherwise it
                // sends a request to a host the download would refuse, and a link that
                // can only fail is shown as an available update.
                if (!IsOfficialDriverHost(group.Url.Host))
                {
                    AppLog.Info($"Ignoring driver package on a foreign host: {group.Url.Host}");
                    return Array.Empty<DriverUpdate>();
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                using var request = new HttpRequestMessage(HttpMethod.Head, group.Url);
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                var finalHost = response.RequestMessage?.RequestUri?.Host;
                if (finalHost is null || !IsOfficialDriverHost(finalHost))
                {
                    AppLog.Info($"Ignoring driver package redirected outside the HONOR server: {group.Url.Host}");
                    return Array.Empty<DriverUpdate>();
                }
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                {
                    AppLog.Info($"Ignoring missing driver package: {group.Updates[0].Component.Name} "
                        + $"{group.Updates[0].Version} returned {(int)response.StatusCode}");
                    return Array.Empty<DriverUpdate>();
                }
                if (!response.IsSuccessStatusCode)
                    Interlocked.Exchange(ref unverified, 1);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Interlocked.Exchange(ref unverified, 1);
                AppLog.Info($"Driver package availability check timed out for {group.Url.Host}");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                Interlocked.Exchange(ref unverified, 1);
                AppLog.Error($"Driver package availability check failed for {group.Url.Host}", exception);
            }
            finally
            {
                requestSlots.Release();
            }
            return group.Updates;
        });
        return ((await Task.WhenAll(checks)).SelectMany(group => group).ToArray(), Volatile.Read(ref unverified) != 0);
    }

    private static async Task<(
        IReadOnlyList<DriverUpdate> Updates,
        IReadOnlyDictionary<int, string> AvailableVersions,
        IReadOnlyList<DriverUpdate> AvailableUpdates,
        DriverPlatformStatus PlatformStatus,
        bool HasUnverifiedDownloads)> CheckAndFilterPlatformAsync(
        object request,
        IReadOnlyList<DriverComponent> components,
        CancellationToken cancellationToken)
    {
        var (updates, versions, status) = await CheckPlatformAsync(request, components, cancellationToken);
        var (availableUpdates, hasUnverified) = await FilterAvailableDownloadsAsync(updates, cancellationToken);
        return (updates, versions, availableUpdates, status, hasUnverified);
    }

    private static async Task<(
        IReadOnlyList<DriverUpdate> Updates,
        IReadOnlyDictionary<int, string> AvailableVersions,
        DriverPlatformStatus Status)> CheckPlatformAsync(
        object request,
        IReadOnlyList<DriverComponent> components,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // This endpoint is only the fast path. Waiting ten seconds keeps the window
            // responsive before falling back to the support catalog.
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await Http.PostAsJsonAsync(CheckUrl, request, timeout.Token);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
            if (!TryParsePlatformResponse(document.RootElement, out var serverComponents, out var rejectReason, out var businessRejection))
            {
                AppLog.Info($"HONOR update platform returned invalid/rejected response ({rejectReason}); using support catalog");
                return ([], new Dictionary<int, string>(),
                    businessRejection ? DriverPlatformStatus.Rejected : DriverPlatformStatus.Failed);
            }
            var (updates, versions) = ParseUpdates(serverComponents, components);
            return (updates, versions, DriverPlatformStatus.Succeeded);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            AppLog.Info("HONOR update platform request timed out; using support catalog");
            return ([], new Dictionary<int, string>(), DriverPlatformStatus.Failed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            AppLog.Error("HONOR update platform request failed; using support catalog", exception);
            return ([], new Dictionary<int, string>(), DriverPlatformStatus.Failed);
        }
    }

    internal async Task<string> DownloadAsync(
        DriverUpdate update,
        IProgress<DriverDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        IWin32Window? owner = null)
    {
        if (update.Component.Id == 23 && !update.BiosVerified)
            throw new InvalidOperationException(L.T("Совместимость BIOS не подтверждена", "BIOS compatibility unverified", "无法确认 BIOS 兼容性"));
        var safeVersion = SafeFileName(update.Version);
        var packageDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HonorMagicBookHelper", "DriverUpdates", $"{update.Component.Id}_{safeVersion}");

        var downloadUrl = GetDownloadUrl(update.DownloadBaseUrl);
        // The package is downloaded only from an HONOR domain: previously EndsWith("honor.com")
        // let through notahonor.com and similar impostor hosts.
        if (!IsOfficialDriverHost(downloadUrl.Host))
            throw new InvalidDataException(L.T(
                "Адрес пакета драйвера не принадлежит серверу HONOR.",
                "The driver package is not hosted on an HONOR server.",
                "驱动包地址不属于荣耀服务器。"));
        string? finalHost = null;
        var originalPackageName = GetOriginalPackageName(downloadUrl) is { } packageName
            && !packageName.Equals("update.zip", StringComparison.OrdinalIgnoreCase)
                ? packageName
                : SafeFileName(update.PackageTitle ?? update.Component.DisplayName);
        var extension = Path.GetExtension(downloadUrl.AbsolutePath);
        if (string.IsNullOrWhiteSpace(extension) || extension.Length > 8)
            extension = ".download";
        var saveExtension = extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".download", StringComparison.OrdinalIgnoreCase)
            ? ".exe"
            : extension;
        using var dialog = new SaveFileDialog
        {
            Title = L.T("Сохранить драйвер", "Save driver", "保存驱动"),
            FileName = Path.ChangeExtension(originalPackageName, saveExtension),
            Filter = $"{L.T("Файл драйвера", "Driver file", "驱动文件")} (*{saveExtension})|*{saveExtension}",
            AddExtension = true,
            DefaultExt = saveExtension.TrimStart('.'),
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK)
            throw new OperationCanceledException(cancellationToken);

        var saveRoot = Path.GetFullPath(ApplicationUpdateService.DriverUpdateRoot).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(dialog.FileName).StartsWith(saveRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T(
                "Выберите другую папку: временная папка обновлений очищается при следующем запуске.",
                "Choose a different folder: the update staging folder is cleared on the next launch.",
                "请选择其他文件夹，更新暂存目录会在下次启动时清空。"));

        // Clear any leftover renamed packages from an earlier failed attempt before starting.
        if (Directory.Exists(packageDirectory))
            TryDeleteDirectory(packageDirectory);
        Directory.CreateDirectory(packageDirectory);
        var packagePath = Path.Combine(packageDirectory, "package" + extension);
        // An incomplete file must not end up under the package name: the hash check
        // would see truncated data, and .part is replaced as a whole.
        var partialPath = packagePath + ".part";
        var extractDirectory = Path.Combine(packageDirectory, "package");

        AppLog.Info($"Downloading driver {update.Component.Name} {update.Version} from {downloadUrl.Host}");
        try
        {
            HttpResponseMessage response;
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(ConnectTimeout);
                try
                {
                    response = await Http.GetAsync(
                        downloadUrl, HttpCompletionOption.ResponseHeadersRead, connect.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException(L.T(
                        "Сервер HONOR не ответил вовремя.",
                        "The HONOR server did not respond in time.",
                        "荣耀服务器连接超时。"));
                }
            }

            using (response)
            {
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                    throw new HttpRequestException(L.T(
                        "Файл драйвера больше недоступен на сервере HONOR. Обновите список драйверов.",
                        "The driver file is no longer available on the HONOR server. Refresh the driver list.",
                        "该驱动文件已无法从荣耀服务器获取。请刷新驱动列表。"),
                        null, response.StatusCode);
                response.EnsureSuccessStatusCode();
                // The final address after all redirects is checked, not the
                // original one: otherwise an official host could lead to a foreign one.
                finalHost = response.RequestMessage?.RequestUri?.Host;
                if (finalHost is null || !IsOfficialDriverHost(finalHost))
                    throw new InvalidDataException(L.T(
                        "Загрузка драйвера была перенаправлена за пределы сервера HONOR.",
                        "The driver download was redirected outside the HONOR server.",
                        "驱动下载被重定向到荣耀服务器之外。"));
                // Content-Length can be omitted by chunked responses or stripped by gzip decompression.
                long? total = response.Content.Headers.ContentLength ?? (update.Size > 0 ? update.Size : null);
                long written = 0;
                long lastReportedBytes = -1;
                progress?.Report(new DriverDownloadProgress(DriverDownloadPhase.Downloading, 0, total));
                await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var destination = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    var buffer = new byte[81920];
                    while (true)
                    {
                        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        stall.CancelAfter(DownloadStallTimeout);
                        int read;
                        try
                        {
                            read = await source.ReadAsync(buffer, stall.Token);
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            throw new TimeoutException(L.T(
                                "Загрузка драйвера остановилась и превысила время ожидания.",
                                "The driver download stalled and timed out.",
                                "驱动下载停滞并已超时。"));
                        }

                        if (read == 0)
                            break;

                        await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        written += read;
                        if (lastReportedBytes < 0 || written - lastReportedBytes >= 262_144 || (total is > 0 && written >= total.Value))
                        {
                            lastReportedBytes = written;
                            progress?.Report(new DriverDownloadProgress(DriverDownloadPhase.Downloading, written, total));
                        }
                    }
                }

                if ((total is > 0 && written != total.Value)
                    || (update.Size > 0 && written != update.Size))
                    throw new InvalidDataException(L.T(
                        "Загрузка драйвера прервалась: размер файла не совпал с ожидаемым.",
                        "The driver download was incomplete: the file size does not match.",
                        "驱动下载不完整，文件大小与预期不符。"));

                progress?.Report(new DriverDownloadProgress(DriverDownloadPhase.Verifying, written, total ?? written));
            }

            // Run post-download hashing, extraction, and Authenticode checks off the UI thread.
            var (fileToSave, verifiedPackagePath) = await Task.Run(async () =>
            {
                if (!string.IsNullOrWhiteSpace(update.Sha256))
                {
                    await using var partialStream = File.OpenRead(partialPath);
                    var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(partialStream, cancellationToken));
                    if (!actualHash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(L.T(
                            "Контрольная сумма пакета драйвера не совпадает.",
                            "The driver package checksum does not match.",
                            "驱动包校验和不匹配。"));
                }

                // Detect real file type when the URL omitted a usable extension so standalone
                // PEs get a .exe extension and always go through Authenticode verification.
                var resolvedExtension = DetectPackageExtension(partialPath) ?? extension;
                var finalPackagePath = resolvedExtension.Equals(extension, StringComparison.OrdinalIgnoreCase)
                    ? packagePath
                    : Path.Combine(packageDirectory, "package" + resolvedExtension);
                File.Move(partialPath, finalPackagePath, overwrite: true);

                var candidate = finalPackagePath;
                if (IsZipPackage(finalPackagePath))
                {
                    Directory.CreateDirectory(extractDirectory);
                    var budget = new DriverArchive.ExtractionBudget();
                    DriverArchive.Extract(finalPackagePath, extractDirectory, budget, cancellationToken);
                    ExtractNestedArchivesSafely(extractDirectory, budget, cancellationToken);
                    var installer = Directory.GetFiles(extractDirectory, "*.exe", SearchOption.AllDirectories)
                        .OrderByDescending(path => new FileInfo(path).Length)
                        .FirstOrDefault();
                    if (installer is not null)
                        candidate = installer;
                }

                var candidateExt = Path.GetExtension(candidate);
                if (candidateExt.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                    || candidateExt.Equals(".msi", StringComparison.OrdinalIgnoreCase)
                    || IsPeExecutable(candidate))
                    VerifyInstallerSignature(candidate);

                return (candidate, finalPackagePath);
            }, cancellationToken);
            packagePath = verifiedPackagePath;

            if (owner is Control control && control.IsDisposed)
                throw new OperationCanceledException(cancellationToken);

            var destinationPath = Path.ChangeExtension(dialog.FileName, Path.GetExtension(fileToSave));
            if (!destinationPath.Equals(dialog.FileName, StringComparison.OrdinalIgnoreCase)
                && File.Exists(destinationPath)
                && MessageBox.Show(
                    owner,
                    L.T($"Файл {Path.GetFileName(destinationPath)} уже существует. Заменить его?",
                        $"The file {Path.GetFileName(destinationPath)} already exists. Replace it?",
                        $"文件 {Path.GetFileName(destinationPath)} 已存在。是否替换？"),
                    dialog.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                throw new OperationCanceledException(cancellationToken);
            await Task.Run(
                () => CopyFileAtomically(fileToSave, destinationPath, cancellationToken: cancellationToken),
                cancellationToken);
            AppLog.Info($"Saved verified driver package to {destinationPath}");

            if (!destinationPath.StartsWith(
                    packageDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                TryDeleteDirectory(packageDirectory);
            return destinationPath;
        }
        catch
        {
            TryDeleteFile(partialPath);
            TryDeleteDirectory(packageDirectory);
            throw;
        }
    }

    internal static void CopyFileAtomically(
        string sourcePath,
        string destinationPath,
        Action<string, string>? copyAction = null,
        Action<string, string>? replaceAction = null,
        Action<string, string>? moveAction = null,
        CancellationToken cancellationToken = default)
    {
        var fullDestination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullDestination)
            ?? throw new IOException("Destination directory could not be determined.");
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(fullDestination)}.{Guid.NewGuid():N}.tmp");
        try
        {
            if (copyAction is not null)
                copyAction(sourcePath, tempPath);
            else
                CopyToTempWithFlush(sourcePath, tempPath, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(fullDestination))
            {
                if (replaceAction is not null)
                    replaceAction(tempPath, fullDestination);
                else
                    ReplaceExistingFile(tempPath, fullDestination);
            }
            else
            {
                if (moveAction is not null)
                    moveAction(tempPath, fullDestination);
                else
                    File.Move(tempPath, fullDestination);
            }
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static void CopyToTempWithFlush(string sourcePath, string tempPath, CancellationToken cancellationToken)
    {
        using var source = File.OpenRead(sourcePath);
        using var destination = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, read);
        }
        destination.Flush(flushToDisk: true);
    }

    private static void ReplaceExistingFile(string tempPath, string destinationPath)
    {
        try
        {
            File.Replace(tempPath, destinationPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        catch (Exception exception) when (exception is PlatformNotSupportedException or IOException)
        {
            // Fallback for filesystems (e.g. FAT/exFAT/network shares) that refuse File.Replace;
            // tempPath resides in the same directory so Move stays on the same volume.
            File.Move(tempPath, destinationPath, overwrite: true);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next launch sweeps the whole DriverUpdates root.
            AppLog.Error($"Could not remove the driver staging directory {path}", exception);
        }
    }

    private static bool IsZipPackage(string path)
    {
        Span<byte> signature = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        return stream.Read(signature) == signature.Length
            && signature[0] == (byte)'P' && signature[1] == (byte)'K';
    }

    private static bool IsPeExecutable(string path)
    {
        Span<byte> signature = stackalloc byte[2];
        using var stream = File.OpenRead(path);
        return stream.Read(signature) == signature.Length
            && signature[0] == (byte)'M' && signature[1] == (byte)'Z';
    }

    private static string? DetectPackageExtension(string path)
    {
        Span<byte> signature = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        var read = stream.Read(signature);
        if (read >= 2 && signature[0] == (byte)'M' && signature[1] == (byte)'Z')
            return ".exe";
        if (read >= 4 && signature[0] == (byte)'P' && signature[1] == (byte)'K')
            return ".zip";
        if (read >= 4 && signature[0] == 0xD0 && signature[1] == 0xCF && signature[2] == 0x11 && signature[3] == 0xE0)
            return ".msi";
        return null;
    }

    private static readonly SearchValues<char> InvalidFileNameChars =
        SearchValues.Create(Path.GetInvalidFileNameChars());

    private static string SafeFileName(string value)
    {
        var name = string.Create(value.Length, value, (span, source) =>
        {
            for (var index = 0; index < source.Length; index++)
                span[index] = InvalidFileNameChars.Contains(source[index]) ? '_' : source[index];
        }).Trim();
        return string.IsNullOrWhiteSpace(name) ? "HONOR-driver" : name;
    }

    private static string? GetOriginalPackageName(Uri downloadUrl)
    {
        var pathName = Uri.UnescapeDataString(Path.GetFileName(downloadUrl.AbsolutePath));
        var encoded = Path.GetFileNameWithoutExtension(pathName);
        if (encoded.Length is > 0 and <= 8192)
        {
            try
            {
                var base64 = encoded.Replace('-', '+').Replace('_', '/');
                base64 += new string('=', (4 - base64.Length % 4) % 4);
                using var compressed = new MemoryStream(Convert.FromBase64String(base64));
                using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
                using var document = JsonDocument.Parse(gzip);
                var fileName = Text(document.RootElement, "fileName");
                if (!string.IsNullOrWhiteSpace(fileName))
                    return SafeFileName(Path.GetFileName(fileName));
            }
            catch (Exception exception) when (exception is FormatException
                or InvalidDataException or JsonException)
            {
                // Some support links use a regular file path instead of an encoded descriptor.
            }
        }

        return string.IsNullOrWhiteSpace(Path.GetExtension(pathName)) ? null : SafeFileName(pathName);
    }

    private static List<DriverComponent> ReadInstalledComponents()
    {
        if (!TryEnumeratePnpDevices(out var drivers, out var missingDevices))
            (drivers, missingDevices) = EnumeratePnpDevicesWmi();

        var biosVersion = ReadBiosVersion();
        var biosPackageType = Convert.ToString(
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", string.Empty));
        return BuildInstalledComponents(drivers, missingDevices, biosVersion, biosPackageType);
    }

    internal static List<DriverComponent> BuildInstalledComponents(
        IReadOnlyList<PnpDriver> drivers,
        IReadOnlyList<(string? Name, string? DeviceId, string? PnpClass)> missingDevices,
        string? biosVersion,
        string? biosPackageType)
    {
        var components = new List<DriverComponent>();
        Add(components, drivers, 87, "VDisplay", "Virtual Display", d => Has(d, "virtual display"));
        Add(components, drivers, 88, "VHID", "Virtual HID", d => Has(d, "virtual hid"));
        Add(components, drivers, 12, "WDT", "Watchdog", d => Has(d, "wdtdevice") || IdHas(d, "WDT0001"));
        Add(components, drivers, 1, "Chipset", "Chipset", d =>
            Has(d, "lpc") || Has(d, "espi") || Has(d, "chipset")
            || (Has(d, "smbus") && !Has(d, "amd") && !IdHas(d, "VEN_1022")));
        Add(components, drivers, AmdI2cComponentId, "AMDI2C", "AMD I2C", d =>
            Has(d, "amd i2c") || (Has(d, "i2c") && (IdHas(d, "VEN_1022") || IdHas(d, "AMDI0010"))));
        Add(components, drivers, AmdPepComponentId, "AMDPEP", "AMD PEP", d =>
            Has(d, "amd") && Has(d, "pep"));
        Add(components, drivers, AmdPpmComponentId, "AMDPPM", "AMD PPM", d =>
            Has(d, "amd") && (Has(d, "ppm") || Has(d, "processor power management")));
        Add(components, drivers, AmdPspComponentId, "AMDPSP", "AMD PSP", d =>
            Has(d, "amd psp") || (Has(d, "psp") && IdHas(d, "VEN_1022")));
        Add(components, drivers, AmdSmbusComponentId, "AMDSMBus", "AMD SMBus", d =>
            Has(d, "amd smbus") || (Has(d, "smbus") && IdHas(d, "VEN_1022")));
        Add(components, drivers, AmdGpioComponentId, "AMDGPIO", "AMD GPIO", d =>
            Has(d, "amd gpio") || (Has(d, "gpio") && (IdHas(d, "VEN_1022") || IdHas(d, "AMDI0030"))));
        Add(components, drivers, AmdPmfComponentId, "AMDPMF", "AMD PMF", d =>
            Has(d, "amd pmf") || Has(d, "platform management framework"));
        Add(components, drivers, 2, "ME", "Intel Management Engine", d => Has(d, "management engine interface"));
        // Display adapters are matched by hardware vendor and device class instead
        // of by name: Windows localises adapter names and they differ between Arc,
        // Iris, UHD and Radeon parts.  The integrated GPU is preferred because that
        // is the one HONOR ships a package for.
        Add(components, drivers, 3, "Graphics", "Graphics",
        [
            d => IsDisplayAdapter(d, "VEN_8086"),
            d => IsDisplayAdapter(d, "VEN_1002"),
            d => IsDisplayAdapter(d, "VEN_10DE")
        ]);
        Add(components, drivers, 4, "SerialIO", "Serial IO", d => Has(d, "serial io"));
        Add(components, drivers, 6, "DPTF", "Platform framework", d =>
            Has(d, "innovation platform framework manager")
            || Has(d, "dynamic platform and thermal framework"));
        Add(components, drivers, 14, "Audio", "Audio", d =>
            IdHas(d, "FUNC_01") && Has(d, "audio"));
        Add(components, drivers, 15, "WiFi", "Wi-Fi", d =>
            ClassIs(d, "NET")
            && (d.DeviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)
                || d.DeviceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
            && (Has(d, "wi-fi") || Has(d, "wifi") || Has(d, "wireless") || Has(d, "wlan"))
            && !Has(d, "virtual")
            && !IsGenericProvider(d));
        Add(components, drivers, 16, "BT", "Bluetooth", d =>
            (ClassIs(d, "BLUETOOTH") || Has(d, "bluetooth")) && !IsGenericProvider(d));
        Add(components, drivers, 18, "EgisFingerPrint", "Fingerprint", d =>
            ClassIs(d, "BIOMETRIC") || Has(d, "fingerprint"), FingerprintPackageType);
        Add(components, drivers, 41, "Monitor", "Monitor", d =>
            (ClassIs(d, "MONITOR")
                || d.DeviceId.StartsWith("DISPLAY\\", StringComparison.OrdinalIgnoreCase)
                || d.DeviceId.StartsWith("MONITOR\\", StringComparison.OrdinalIgnoreCase))
            && !IsGenericProvider(d));
        Add(components, drivers, 52, "NFC", "NFC", d => Has(d, "nfc") || IdHas(d, "NTAG"));
        Add(components, drivers, 55, "PPM", "Intel PPM", d =>
            Has(d, "ppm provisioning") && !Has(d, "amd") && !IdHas(d, "VEN_1022"));
        Add(components, drivers, 56, "TXT", "Intel TXT", d => Has(d, "txt authenticated"));
        // Windows localises most Smart Sound endpoint names, so match the part of
        // the product name that stays in English and let the shared package version
        // of the matched devices win.
        Add(components, drivers, 65, "ISST", "Intel Smart Sound", d => Has(d, "smart sound"));
        Add(components, drivers, 73, "iPMT", "Intel PMT", d => Has(d, "platform monitoring technology"));
        // The Gaussian & Neural Accelerator of pre-Meteor Lake platforms shares the
        // ComputeAccelerator class with the NPU but is versioned separately, so
        // reporting it as the NPU would invent an update on every such machine.
        Add(components, drivers, 74, "NPU", "Intel NPU", d =>
            !Has(d, "gaussian") && !Has(d, "gna")
            && (ClassIs(d, "COMPUTEACCELERATOR") || ClassIs(d, "NEURALPROCESSOR")
                || Has(d, "npu") || Has(d, "neural processor") || Has(d, "ai boost")));
        Add(components, drivers, CameraComponentId, "LuxvisionsCameraDrv", "Camera", d =>
            (ClassIs(d, "CAMERA") || ClassIs(d, "IMAGE") || Has(d, "camera"))
            && !Has(d, "honorcamera") && !Has(d, "honor camera") && !Has(d, "asvid")
            && !IsGenericProvider(d),
            appName: "HonorCamera");
        Add(components, drivers, HonorCameraComponentId, "HonorCamera", "HONOR Camera", d =>
            (Has(d, "honorcamera") || Has(d, "honor camera") || Has(d, "asvid")) && !IsGenericProvider(d));
        Add(components, drivers, 78, "MEP", "Windows Studio Effects", d =>
            IdHas(d, "MEP_") && (Has(d, "windows camera effects") || Has(d, "windows studio effects")));

        if (!string.IsNullOrWhiteSpace(biosVersion))
            components.Add(new DriverComponent(23, "BIOS", "BIOS", biosVersion, biosPackageType ?? string.Empty));

        var missingDeviceId = -1;
        foreach (var (name, deviceId, pnpClass) in missingDevices
                     .OrderBy(device => device.DeviceId, StringComparer.OrdinalIgnoreCase))
        {
            components.Add(new DriverComponent(
                missingDeviceId--,
                "MissingDevice",
                string.IsNullOrWhiteSpace(name)
                    ? L.T("Неизвестное устройство", "Unknown device", "未知设备")
                    : name,
                "0",
                pnpClass ?? string.Empty,
                deviceId));
        }

        return components.GroupBy(component => component.Id).Select(group => group.First()).ToList();
    }

    private static string? ReadBiosVersion()
    {
        var raw = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "BIOSVersion", null);
        var fromRegistry = raw switch
        {
            string s => s,
            string[] lines => lines.FirstOrDefault(line => !string.IsNullOrWhiteSpace(line)),
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(fromRegistry))
            return fromRegistry.Trim();

        using var biosSearcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
        using var biosResults = biosSearcher.Get();
        return biosResults.Cast<ManagementObject>()
            .Select(item => Convert.ToString(item["SMBIOSBIOSVersion"]))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    // Native SetupAPI + CfgMgr32 device enumeration (~40 ms) replacing WMI Win32_PnPSignedDriver
    // + Win32_PnPEntity (~2.4 s). Reads DEVPKEY_Device_DriverDesc so component keywords remain in
    // English on localized Windows installations, matching Win32_PnPSignedDriver.DeviceName.
    private static bool TryEnumeratePnpDevices(
        out PnpDriver[] drivers,
        out List<(string? Name, string? DeviceId, string? PnpClass)> missingDevices)
    {
        drivers = [];
        missingDevices = [];

        var set = NativeMethods.SetupDiGetAllPresentDevices(
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NativeMethods.DigcfPresent | NativeMethods.DigcfAllClasses);
        if (set == new IntPtr(-1))
            return false;

        const uint bufferChars = 1024;
        const uint bufferBytes = bufferChars * 2;
        var stringBuffer = Marshal.AllocHGlobal((int)bufferBytes);
        var idBuffer = Marshal.AllocHGlobal((int)bufferBytes);
        try
        {
            var driverList = new List<PnpDriver>(256);
            var info = new NativeMethods.SpDevInfoData { Size = (uint)Marshal.SizeOf<NativeMethods.SpDevInfoData>() };
            for (uint index = 0; NativeMethods.SetupDiEnumDeviceInfo(set, index, ref info); index++)
            {
                var deviceId = NativeMethods.SetupDiGetDeviceInstanceId(
                    set, ref info, idBuffer, bufferChars, out _)
                    ? Marshal.PtrToStringUni(idBuffer) ?? string.Empty
                    : string.Empty;

                var version = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyDeviceDriverVersion, stringBuffer, bufferBytes);
                if (!string.IsNullOrWhiteSpace(version))
                {
                    var name = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyDeviceDriverDesc, stringBuffer, bufferBytes);
                    if (string.IsNullOrEmpty(name))
                        name = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyName, stringBuffer, bufferBytes);
                    var deviceClass = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyDeviceClass, stringBuffer, bufferBytes);
                    var provider = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyDeviceDriverProvider, stringBuffer, bufferBytes);
                    driverList.Add(new PnpDriver(name, deviceId, version, provider, deviceClass));
                }

                if (NativeMethods.CM_Get_DevNode_Status(out var status, out var problem, info.DevInst, 0) == 0
                    && (status & NativeMethods.DnHasProblem) != 0
                    && problem == NativeMethods.CmProbFailedInstall)
                {
                    var missingName = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyName, stringBuffer, bufferBytes);
                    if (string.IsNullOrEmpty(missingName))
                        missingName = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyDeviceDesc, stringBuffer, bufferBytes);
                    var pnpClass = ReadDeviceStringProperty(set, ref info, in NativeMethods.DevPKeyDeviceClass, stringBuffer, bufferBytes);
                    missingDevices.Add((missingName, deviceId, pnpClass));
                }
            }

            drivers = driverList.ToArray();
            return true;
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
            Marshal.FreeHGlobal(stringBuffer);
            Marshal.FreeHGlobal(idBuffer);
        }
    }

    private static string ReadDeviceStringProperty(
        IntPtr set,
        ref NativeMethods.SpDevInfoData info,
        in NativeMethods.DevPropKey key,
        IntPtr buffer,
        uint bufferBytes)
    {
        if (!NativeMethods.SetupDiGetDeviceProperty(
                set, ref info, in key, out var propertyType, buffer, bufferBytes, out var requiredBytes, 0)
            || propertyType != NativeMethods.DevPropTypeString
            || requiredBytes < 2)
            return string.Empty;

        return Marshal.PtrToStringUni(buffer) ?? string.Empty;
    }

    private static (PnpDriver[] Drivers, List<(string? Name, string? DeviceId, string? PnpClass)> Missing) EnumeratePnpDevicesWmi()
    {
        using var searcher = new ManagementObjectSearcher(
            "SELECT DeviceName, DeviceID, DeviceClass, DriverVersion, DriverProviderName "
            + "FROM Win32_PnPSignedDriver")
        {
            Options = ForwardOnly()
        };
        using var results = searcher.Get();
        var driverList = new List<PnpDriver>();
        foreach (var item in results)
        {
            using var driver = item;
            var version = Convert.ToString(driver["DriverVersion"]) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(version))
                continue;
            driverList.Add(new PnpDriver(
                Convert.ToString(driver["DeviceName"]) ?? string.Empty,
                Convert.ToString(driver["DeviceID"]) ?? string.Empty,
                version,
                Convert.ToString(driver["DriverProviderName"]) ?? string.Empty,
                Convert.ToString(driver["DeviceClass"]) ?? string.Empty));
        }

        using var missingSearcher = new ManagementObjectSearcher(
            "SELECT Name, DeviceID, PNPClass FROM Win32_PnPEntity WHERE ConfigManagerErrorCode = 28")
        {
            Options = ForwardOnly()
        };
        using var missingResults = missingSearcher.Get();
        var missingDevices = new List<(string? Name, string? DeviceId, string? PnpClass)>();
        foreach (var item in missingResults)
        {
            using var device = item;
            missingDevices.Add((
                Convert.ToString(device["Name"]),
                Convert.ToString(device["DeviceID"]),
                Convert.ToString(device["PNPClass"])));
        }

        return (driverList.ToArray(), missingDevices);
    }

    private static List<DriverComponent> AddMissingCatalogComponents(IReadOnlyCollection<DriverComponent> installed)
    {
        var result = installed.ToList();
        var installedIds = installed.Select(component => component.Id).ToHashSet();
        foreach (var item in ComponentCatalog)
        {
            if (!installedIds.Contains(item.Id))
                result.Add(new DriverComponent(
                    item.Id, item.Name, item.DisplayName, "0", string.Empty, AppName: item.AppName));
        }
        return result;
    }

    private static void Add(
        ICollection<DriverComponent> components,
        IEnumerable<PnpDriver> drivers,
        int id,
        string name,
        string displayName,
        Func<PnpDriver, bool> predicate,
        Func<PnpDriver, string>? packageType = null,
        string? appName = null)
        => Add(components, drivers, id, name, displayName, [predicate], packageType, appName);

    // Records the installed version of one HONOR component.  The predicates are
    // tried in order and the first one matching any device wins, so a precise rule
    // can be stated ahead of a broader fallback.
    private static void Add(
        ICollection<DriverComponent> components,
        IEnumerable<PnpDriver> drivers,
        int id,
        string name,
        string displayName,
        Func<PnpDriver, bool>[] predicates,
        Func<PnpDriver, string>? packageType = null,
        string? appName = null)
    {
        foreach (var predicate in predicates)
        {
            var match = SelectRepresentative(drivers.Where(predicate).ToArray());
            if (match is null)
                continue;
            components.Add(new DriverComponent(id, name, displayName, match.Version,
                packageType?.Invoke(match) ?? string.Empty, match.DeviceName, appName));
            return;
        }
    }

    // Picks the device whose driver version stands for the installed package.  A
    // HONOR package installs the same version on every device it covers, so the
    // version shared by most of the matched devices is the reliable answer; taking
    // the highest one instead used to pick an unrelated device that merely shared a
    // keyword, which made the component look out of date.
    private static PnpDriver? SelectRepresentative(IReadOnlyCollection<PnpDriver> matches)
    {
        if (matches.Count == 0)
            return null;
        var vendorMatches = matches.Where(driver => !IsGenericProvider(driver)).ToArray();
        var candidates = vendorMatches.Length > 0 ? vendorMatches : matches;
        return candidates
            .GroupBy(driver => driver.Version, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => VersionParts(group.Key), VersionPartComparer.Instance)
            .First()
            .OrderBy(driver => driver.DeviceName, StringComparer.OrdinalIgnoreCase)
            .First();
    }

    internal static bool TryParsePlatformResponse(
        JsonElement root,
        out JsonElement serverComponents,
        out string reason)
        => TryParsePlatformResponse(root, out serverComponents, out reason, out _);

    internal static bool TryParsePlatformResponse(
        JsonElement root,
        out JsonElement serverComponents,
        out string reason,
        out bool businessRejection)
    {
        serverComponents = default;
        businessRejection = false;
        if (root.ValueKind != JsonValueKind.Object)
        {
            reason = $"root={root.ValueKind}";
            return false;
        }

        if (!root.TryGetProperty("status", out var status))
        {
            reason = "missing status";
            return false;
        }

        if (status.ValueKind != JsonValueKind.String)
        {
            reason = $"status={status.GetRawText()}";
            return false;
        }

        if (status.GetString() != "0")
        {
            reason = $"status={status.GetRawText()}";
            businessRejection = true;
            return false;
        }

        if (!root.TryGetProperty("components", out serverComponents))
        {
            reason = "missing components";
            return false;
        }

        if (serverComponents.ValueKind != JsonValueKind.Array)
        {
            reason = $"components={serverComponents.ValueKind}";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    internal static (
        IReadOnlyList<DriverUpdate> Updates,
        IReadOnlyDictionary<int, string> AvailableVersions) ParseUpdates(
        JsonElement serverComponents,
        IReadOnlyList<DriverComponent> components)
    {
        var result = new List<DriverUpdate>();
        var availableVersions = new Dictionary<int, string>();

        var byId = components.ToDictionary(component => component.Id);
        foreach (var item in serverComponents.EnumerateArray())
        {
            if (!TryInt(item, "componentID", out var id) || !byId.TryGetValue(id, out var component))
                continue;
            // The platform reply carries no board evidence. Only the verified catalog may supply firmware.
            if (id == 23)
            {
                AppLog.Info("Ignoring platform BIOS without catalog board confirmation");
                continue;
            }
            var version = Text(item, "version") ?? Text(item, "name") ?? string.Empty;
            var url = Text(item, "url") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(url))
                continue;
            if (!availableVersions.TryGetValue(id, out var availableVersion)
                || CompareVersions(version, availableVersion) > 0)
                availableVersions[id] = version;
            _ = long.TryParse(Text(item, "size"), out var size);
            result.Add(new DriverUpdate(component, version, Text(item, "versionID") ?? string.Empty,
                url, size, Text(item, "sha256") ?? Text(item, "hash"),
                NormalizeReleaseDate(Text(item, "releaseDate") ?? Text(item, "updateTime") ?? Text(item, "date")),
                IsNewerVersion(version, component.CurrentVersion)));
        }
        return (result, availableVersions);
    }

    private static async Task<(
        IReadOnlyList<DriverComponent> Components,
        IReadOnlyList<DriverUpdate> Updates,
        IReadOnlyDictionary<int, string> AvailableVersions,
        DriverSupportStatus Status, string? Name, bool Blocked)> CheckSupportSiteAsync(
        MachineIdentity machine,
        IReadOnlyList<DriverComponent> components,
        CancellationToken cancellationToken,
        CatalogMatch? confirmedCatalog)
    {
        var hadFailure = false;
        var hadAmbiguous = false;
        var knownOfferings = KnownSupportOfferings(machine);
        // The catalog is localized per region, so the endpoint matching the interface
        // language is asked first and the others serve as spares. The package rows
        // themselves still come from the Chinese server (see ReadSupportPackagesAsync),
        // so a fallback region changes the category names, never where files download.
        foreach (var endpoint in confirmedCatalog is null ? PreferredSupportEndpoints() : new[] { CnEndpoint })
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                // HONOR's product-tree lookup is by far the slowest part of the
                // check and occasionally stalls.  Prefer a verified model to
                // offering mapping when one is available; package metadata is
                // still fetched live from the official catalog.
                var match = confirmedCatalog ?? (knownOfferings.Count > 0
                    ? DescribeCatalogMatch(machine, [], new(knownOfferings, false, "KnownOffering", null))
                    : await ResolveSupportOfferingsAsync(endpoint, machine, timeout.Token));
                var offerings = match.Diagnosis.Offerings;
                AppLog.Info($"HONOR support {endpoint.CountryCode}: basis={match.Diagnosis.Basis}, "
                    + $"offerings={string.Join(',', offerings)}, model={match.Name}, BIOS={match.BiosReason ?? match.Board}, "
                    + $"reason={match.Diagnosis.Reason ?? "none"}");
                if (match.Diagnosis.Ambiguous)
                {
                    hadAmbiguous = true;
                    continue;
                }
                if (offerings.Count == 0)
                    continue;

                var result = await ReadSupportPackagesAsync(
                    endpoint, offerings, components, timeout.Token);
                if (result.Ambiguous)
                {
                    hadAmbiguous = true;
                    continue;
                }
                if (result.Updates.Count > 0)
                {
                    AppLog.Info($"Official HONOR support matched {string.Join(',', offerings)}; "
                        + $"{result.Updates.Count} package(s) (incomplete={result.Incomplete})");
                    var filtered = FilterCatalogBios(result.Updates, match);
                    var blocked = result.Updates.Any(u => u.Component.Id == 23) && !filtered.Any(u => u.Component.Id == 23);
                    if (filtered.Count != result.Updates.Count)
                    {
                        var versions = result.AvailableVersions.ToDictionary();
                        versions.Remove(23);
                        if (!blocked)
                            versions[23] = SelectPreferredUpdate(filtered.Where(u => u.Component.Id == 23)).Version;
                        result.AvailableVersions = versions;
                        AppLog.Info($"Withheld BIOS for {match.Name}: {match.BiosReason ?? "package board conflict"}");
                    }
                    return (result.Components, filtered,
                        result.AvailableVersions,
                        result.Incomplete ? DriverSupportStatus.Incomplete : DriverSupportStatus.Matched,
                        match.Name, blocked);
                }
                if (result.Incomplete)
                {
                    hadFailure = true;
                    continue;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                AppLog.Info($"HONOR support catalog {endpoint.CountryCode} timed out");
                hadFailure = true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                AppLog.Error($"HONOR support catalog {endpoint.CountryCode} failed", exception);
                hadFailure = true;
            }
        }
        // Zero rows across all support endpoints means nothing was actually verified; never
        // report complete just because no transport exception was thrown.
        var outcome = ClassifySupportOutcome(hadFailure, hadAmbiguous);
        AppLog.Info($"Official HONOR support has no catalog match for {machine.DeviceName}/{machine.CVersion} "
            + $"(outcome={outcome}, hadFailure={hadFailure}, hadAmbiguous={hadAmbiguous})");
        return ([], [], new Dictionary<int, string>(), outcome, null, false);
    }

    // A verified model to offering shortcut for the machine this project is
    // developed on: HONOR MagicBook Pro 14 2026 Ultra X7-358H (ZQC-P / ZhuqueC),
    // which the support catalog knows only by its offering code.
    //
    // The match names the model and its processor, and deliberately ignores the
    // CVersion platform code: C233 covers ZhuqueC, XuanwuC and JiguangC alike, so
    // keying on it handed a MagicBook 16 2026 (JGC-N, offering OFFE00421315) the
    // Pro 14 catalog - an Audio package from another codec that never raised the
    // installed version, and a BIOS 1.10 that belongs to a different board.
    // Every other machine resolves its own offering from the product tree.
    private static IReadOnlyList<string> KnownSupportOfferings(MachineIdentity machine)
    {
        var identifiers = machine.Identifiers
            .Append(machine.DeviceName)
            .Select(NormalizeIdentity)
            .ToHashSet(StringComparer.Ordinal);
        return (identifiers.Contains("ZQCP") || identifiers.Contains("ZHUQUEC"))
            && ProcessorIdentityTokens(machine.ProcessorName).Contains("358H")
            ? ["OFFE00461151"]
            : [];
    }

    private static async Task<CatalogMatch> ResolveSupportOfferingsAsync(
        SupportEndpoint endpoint,
        MachineIdentity machine,
        CancellationToken cancellationToken)
    {
        using var seriesDocument = await GetSupportJsonAsync(endpoint,
            "/ccpc/queryNewCommodityList/1000",
            new Dictionary<string, string>
            {
                ["productLevel"] = "lv3",
                ["productId"] = LaptopProductId
            }, cancellationToken);
        if (!TryProductList(seriesDocument.RootElement, out var series))
            throw new InvalidDataException("Missing HONOR product series");

        var productIds = series.EnumerateArray()
            .Select(item => Text(item, "productId"))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .ToList();
        using var requestSlots = new SemaphoreSlim(SupportRequestConcurrency);
        var productTasks = productIds.Select(async productId =>
        {
            await requestSlots.WaitAsync(cancellationToken);
            try
            {
                using var productsDocument = await GetSupportJsonAsync(endpoint,
                    "/ccpc/queryNewCommodityList/1000",
                    new Dictionary<string, string>
                    {
                        ["productLevel"] = "lv5",
                        ["productId"] = productId
                    }, cancellationToken);
                if (!TryProductList(productsDocument.RootElement, out var productList))
                    return Array.Empty<SupportProduct>();
                return ReadProducts(productList);
            }
            finally
            {
                requestSlots.Release();
            }
        });
        var products = (await Task.WhenAll(productTasks)).SelectMany(items => items).ToList();
        var diagnosis = EvaluateSupportMatch(products, machine, message => AppLog.Info(message));
        if (diagnosis.Offerings.Count == 0)
            AppLog.Info($"HONOR support match on {endpoint.CountryCode}: basis={diagnosis.Basis}, ambiguous={diagnosis.Ambiguous}, reason={diagnosis.Reason ?? "none"}");
        return DescribeCatalogMatch(machine, products, diagnosis);
    }

    private static SupportProduct[] ReadProducts(JsonElement productList)
        => productList.EnumerateArray()
            .Select(item => new SupportProduct(
                Text(item, "offeringCode") ?? Text(item, "productId") ?? string.Empty,
                string.Join(' ', new[]
                {
                    Text(item, "displayName"), Text(item, "productName"),
                    Text(item, "backName"), Text(item, "keyword")
                }.Where(value => !string.IsNullOrWhiteSpace(value))),
                Text(item, "displayName") ?? Text(item, "productName"),
                string.Join(" ", Text(item, "displayName"), Text(item, "productName"), Text(item, "backName"))))
            .Where(product => !string.IsNullOrWhiteSpace(product.OfferingCode))
            .ToArray();

    internal sealed record CatalogMatch(SupportMatchDiagnosis Diagnosis, string? Name, string? Board, string? BiosReason);

    internal static CatalogMatch DescribeCatalogMatch(MachineIdentity machine, IReadOnlyList<SupportProduct> products,
        SupportMatchDiagnosis diagnosis)
    {
        var local = machine.BoardIdentities ?? [machine.DeviceName];
        var boards = ExtractConcreteBoardCodes(string.Join(' ', local));
        var known = diagnosis.Basis == "KnownOffering";
        var selected = products.Where(p => diagnosis.Offerings.Contains(p.OfferingCode)).ToArray();
        var names = selected.Select(p => p.Name ?? p.Description).Distinct().Select(n => n.Replace('\r', ' ').Replace('\n', ' '));
        var name = known ? "HONOR MagicBook Pro 14 2026 (ZQC-P)" : string.Join(" / ", names);
        var board = boards.Count == 1 ? boards.Single() : null;
        // Keywords can mention sibling models. Require the board in each product's own fields.
        string? reason = null;
        if (diagnosis.Ambiguous || diagnosis.Offerings.Count == 0)
            reason = "no unique match";
        else if (known)
        {
            if (boards.Any(code => code != "ZQC-P") || !local.Any(id => NormalizeIdentity(id) is "ZQCP" or "ZHUQUEC"))
                reason = "unconfirmed or conflicting known model";
        }
        else if (board is null)
            reason = "missing or conflicting local board codes";
        else if (diagnosis.Basis != "ExactHardwareCode")
            reason = "no exact catalog board";
        else if (!diagnosis.Offerings.All(id => selected.Any(p => p.OfferingCode == id))
            || selected.Any(p => !ExtractConcreteBoardCodes(p.BoardText ?? p.Description).SetEquals([board])))
            reason = "catalog board mismatch";
        return new(diagnosis, name, known ? "ZQC-P" : board, reason);
    }

    internal static IReadOnlyList<DriverUpdate> FilterCatalogBios(IReadOnlyList<DriverUpdate> updates, CatalogMatch match)
    {
        var result = new List<DriverUpdate>();
        foreach (var update in updates)
        {
            if (update.Component.Id != 23)
                result.Add(update);
            else if (match.BiosReason is null && match.Board is not null
                && ExtractConcreteBoardCodes(update.PackageTitle).All(code => code == match.Board))
                result.Add(update with { BiosVerified = true });
        }
        return result;
    }

    internal static (IReadOnlyList<string> Offerings, bool Ambiguous) MatchSupportOfferings(
        IReadOnlyList<SupportProduct> products,
        MachineIdentity machine)
        => EvaluateSupportMatch(products, machine) is var diagnosis
            ? (diagnosis.Offerings, diagnosis.Ambiguous)
            : ([], false);

    internal static SupportMatchDiagnosis EvaluateSupportMatch(
        IReadOnlyList<SupportProduct> products,
        MachineIdentity machine, Action<string>? log = null)
    {
        var machinePlatforms = ExtractProcessorPlatforms(machine.ProcessorName);
        var machineYears = ExtractModelYears(
            string.Join(' ', machine.Identifiers.Append(machine.DeviceName)));
        var known = KnownSupportOfferings(machine);
        if (known.Count > 0)
            return new SupportMatchDiagnosis(known, false, "KnownOffering", null);

        var identifiers = machine.Identifiers.Append(machine.DeviceName).ToArray();
        var placeholder = identifiers.Select(ExtractUnverifiedPlaceholderCode).FirstOrDefault(code => code is not null);
        var boards = ExtractConcreteBoardCodes(string.Join(' ', identifiers));
        if (placeholder is not null)
        {
            // Marketing names, processor and memory cannot establish a board identity.
            var family = placeholder[..3] + "-";
            boards.RemoveWhere(code => !code.StartsWith(family, StringComparison.OrdinalIgnoreCase));
            if (boards.Count == 0)
                return new SupportMatchDiagnosis([], false, "UnverifiedPlaceholder",
                    $"generic placeholder {placeholder} has no verified catalog template");
            products = products.Where(product => boards.Any(board => ContainsExactHardwareCode(product.Description, board))).ToArray();
        }

        if (log is not null)
        {
            foreach (var candidate in products.Where(p => boards.Any(b => ContainsExactHardwareCode(p.Description, b))
                         && ScoreProduct(p, machine, machinePlatforms, machineYears) < 100).Take(5))
                log($"Catalog excluded {candidate.OfferingCode}: {ExclusionReason(candidate.Description, machine, machinePlatforms, machineYears) ?? "insufficient identifier score"}");
        }
        var scored = products
            .Select(product => (Product: product, Score: ScoreProduct(product, machine, machinePlatforms, machineYears)))
            .Where(item => item.Score >= 100)
            .OrderByDescending(item => item.Score)
            .ToList();
        foreach (var candidate in scored.Take(5))
            log?.Invoke($"Catalog candidate {candidate.Product.OfferingCode}: score={candidate.Score}, "
                + $"boards={string.Join(',', ExtractConcreteBoardCodes(candidate.Product.Description))}, "
                + $"decision={(candidate.Score == scored[0].Score ? "finalist" : "lower score")}");
        if (scored.Count == 0)
            return EvaluateTemplateMatch(products, machine, machinePlatforms, machineYears);

        var bestScore = scored[0].Score;
        var topCandidates = scored.Where(item => item.Score == bestScore).ToList();
        var bestOfferings = topCandidates
            .Select(item => item.Product.OfferingCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (bestOfferings.Count > 1)
        {
            if (FindTieConflictReason(topCandidates.Select(item => item.Product).ToList()) is { } conflict)
                return new SupportMatchDiagnosis([], true, "Ambiguous", conflict);

            if (bestScore < 130)
            {
                var templateMatch = EvaluateTemplateMatch(products, machine, machinePlatforms, machineYears);
                if (templateMatch.Offerings.Count > 0 || templateMatch.Ambiguous)
                    return templateMatch;
                if (ProcessorIdentityTokens(machine.ProcessorName).Count > 0)
                    return new SupportMatchDiagnosis(
                        [], true, "Ambiguous",
                        "multiple offerings tied without an exact CPU token match");
            }
        }
        var exact = topCandidates.All(item => boards.Any(board => ContainsExactHardwareCode(item.Product.Description, board)));
        return new SupportMatchDiagnosis(bestOfferings, false, exact ? "ExactHardwareCode" : "IdentifierMatch", null);
    }

    internal static string DescribeMachineCatalogHint(
        string? model,
        string? deviceTypeEx,
        string? cVersion,
        string? processorName)
    {
        var ids = new[] { model, deviceTypeEx, cVersion }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var verifiedTemplate = ids.Select(ExtractTemplateModelPrefix).OfType<(string Family, string Series)>().FirstOrDefault();
        var placeholder = ids.Select(ExtractUnverifiedPlaceholderCode).FirstOrDefault(code => code is not null);
        var platforms = ExtractProcessorPlatforms(processorName);
        var tiers = ExtractProcessorTiers(processorName);
        var platformText = platforms.Count > 0
            ? string.Join(',', platforms.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            : "unknown";
        var tierText = tiers.Count > 0
            ? string.Join(',', tiers.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            : "unknown";
        if (placeholder is not null && !ExtractConcreteBoardCodes(string.Join(' ', ids))
            .Any(board => board.StartsWith(placeholder[..3] + "-", StringComparison.OrdinalIgnoreCase)))
            return $"basis=UnverifiedPlaceholder, placeholder={placeholder} (no prefix relaxation), platform={platformText}, cpuTier={tierText}";
        if (verifiedTemplate.Family is not null)
            return $"basis=VerifiedTemplate, template={verifiedTemplate.Family}-{verifiedTemplate.Series}XX, platform={platformText}, cpuTier={tierText}";
        var hasSku = !string.IsNullOrWhiteSpace(cVersion) && !cVersion.Equals("Unknown", StringComparison.OrdinalIgnoreCase);
        return $"basis={(hasSku ? "ExactIdentity" : "MissingSku")}, platform={platformText}, cpuTier={tierText}";
    }

    /// <summary>
    /// Controlled fallback for generic chassis model codes containing <c>XX</c> placeholders
    /// (for example <c>BRN-HXXB</c> against catalog entries carrying <c>BRN-H56</c> / <c>BRN-H76</c>).
    /// Requires a known CPU tier (e.g. R5 vs R7) and refuses mismatched or conflicting tiers so
    /// sibling SKUs cannot receive the wrong BIOS or driver set.
    /// </summary>
    internal static (IReadOnlyList<string> Offerings, bool Ambiguous) MatchTemplateOfferings(
        IReadOnlyList<SupportProduct> products,
        MachineIdentity machine)
    {
        var result = EvaluateTemplateMatch(
            products,
            machine,
            ExtractProcessorPlatforms(machine.ProcessorName),
            ExtractModelYears(string.Join(' ', machine.Identifiers.Append(machine.DeviceName))));
        return (result.Offerings, result.Ambiguous);
    }

    private static SupportMatchDiagnosis EvaluateTemplateMatch(
        IReadOnlyList<SupportProduct> products,
        MachineIdentity machine,
        HashSet<string> machinePlatforms,
        HashSet<int> machineYears)
    {
        var prefixes = machine.Identifiers
            .Select(ExtractTemplateModelPrefix)
            .OfType<(string Family, string Series)>()
            .Distinct()
            .ToList();
        if (prefixes.Count == 0)
            return new SupportMatchDiagnosis([], false, "NoMatch", null);

        var cpuTiers = ExtractProcessorTiers(machine.ProcessorName);
        if (cpuTiers.Count == 0)
            return new SupportMatchDiagnosis([], false, "MissingCpuTier", "CPU tier unknown for template fallback");

        var cpuTokens = ProcessorIdentityTokens(machine.ProcessorName);
        var candidates = new List<(SupportProduct Product, int Score, HashSet<string> ConcreteCodes)>();
        foreach (var product in products)
        {
            var concreteCodes = ExtractTemplateModelCodes(product.Description, prefixes);
            if (concreteCodes.Count == 0)
                continue;

            var productPlatforms = ExtractProcessorPlatforms(product.Description);
            if (machinePlatforms.Count > 0 && productPlatforms.Count > 0 && !productPlatforms.Overlaps(machinePlatforms))
                continue;

            var productYears = ExtractModelYears(product.Description);
            if (machineYears.Count > 0 && productYears.Count > 0 && !productYears.Overlaps(machineYears))
                continue;

            if (HasProcessorConflict(machine.ProcessorName, product.Description))
                continue;
            var productTiers = ExtractProcessorTiers(product.Description);
            if (productTiers.Count == 0 || !productTiers.SetEquals(cpuTiers))
                continue;

            var score = 100;
            var normalizedProduct = NormalizeIdentity(product.Description);
            foreach (var token in cpuTokens)
            {
                if (normalizedProduct.Contains(token, StringComparison.Ordinal))
                    score += 30;
            }
            if (machine.MemoryGb > 0
                && Regex.IsMatch(product.Description, $@"\b{machine.MemoryGb}\s*GB\b", RegexOptions.IgnoreCase))
                score += 5;
            candidates.Add((product, score, concreteCodes));
        }

        if (candidates.Count == 0)
            return new SupportMatchDiagnosis([], false, "NoMatch", null);

        var bestScore = candidates.Max(item => item.Score);
        var topCandidates = candidates.Where(item => item.Score == bestScore).ToList();
        var bestOfferings = topCandidates
            .Select(item => item.Product.OfferingCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (bestOfferings.Count > 1)
        {
            if (FindTieConflictReason(topCandidates.Select(item => item.Product).ToList()) is { } conflict)
                return new SupportMatchDiagnosis([], true, "Ambiguous", conflict);

            if (bestScore < 130)
            {
                // Different concrete board codes (e.g. BRN-H56 vs BRN-H58) tied without an exact CPU
                // token match are ambiguous upfront; identical board codes (e.g. 512GB vs 1TB) continue
                // to HasConflictingTiedOfferings, which requires identical BIOS and driver versions.
                var concreteModels = topCandidates
                    .SelectMany(item => item.ConcreteCodes)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (concreteModels.Count > 1)
                    return new SupportMatchDiagnosis(
                        [], true, "Ambiguous",
                        $"multiple concrete board codes tied: {string.Join(", ", concreteModels)}");
            }
        }
        return new SupportMatchDiagnosis(bestOfferings, false, "VerifiedTemplate", null);
    }

    internal static (string Family, string Series)? ExtractTemplateModelPrefix(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            return null;
        var match = TemplateModelPattern().Match(identifier.Trim());
        return match.Success
            ? (match.Groups[1].Value.ToUpperInvariant(), match.Groups[2].Value.ToUpperInvariant())
            : null;
    }

    internal static string? ExtractUnverifiedPlaceholderCode(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            return null;
        var match = UnverifiedPlaceholderPattern().Match(identifier.Trim());
        return match.Success
            ? $"{match.Groups[1].Value.ToUpperInvariant()}-{match.Groups[2].Value.ToUpperInvariant()}"
            : null;
    }

    internal static bool MatchesTemplateModelCode(string description, string family, string series)
        => !string.IsNullOrWhiteSpace(description)
            && Regex.IsMatch(
                description,
                $@"(?<![A-Za-z0-9]){Regex.Escape(family)}-?{Regex.Escape(series)}\d{{2,3}}(?![A-Za-z0-9])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static HashSet<string> ExtractTemplateModelCodes(
        string description,
        IReadOnlyList<(string Family, string Series)> prefixes)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(description))
            return codes;

        foreach (var prefix in prefixes)
        {
            var pattern = $@"(?<![A-Za-z0-9])({Regex.Escape(prefix.Family)})-?({Regex.Escape(prefix.Series)}\d{{2,3}})(?![A-Za-z0-9])";
            foreach (Match match in Regex.Matches(description, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                codes.Add($"{match.Groups[1].Value.ToUpperInvariant()}-{match.Groups[2].Value.ToUpperInvariant()}");
        }
        return codes;
    }

    internal static HashSet<string> ExtractProcessorPlatforms(string? text)
    {
        var platforms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
            return platforms;

        if (SnapdragonPlatformPattern().IsMatch(text))
            platforms.Add("Snapdragon");
        if (AmdPlatformPattern().IsMatch(text) || AmdTierPattern().IsMatch(text))
            platforms.Add("Amd");
        if (IntelPlatformPattern().IsMatch(text) || IntelCoreTierPattern().IsMatch(text) || IntelUltraTierPattern().IsMatch(text))
            platforms.Add("Intel");
        return platforms;
    }

    internal static HashSet<int> ExtractModelYears(string? text)
    {
        var years = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(text))
            return years;

        foreach (Match match in ModelYearPattern().Matches(text))
        {
            if (int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year))
                years.Add(year);
        }
        return years;
    }

    internal static HashSet<string> ExtractProcessorTiers(string? text)
    {
        var tiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
            return tiers;

        foreach (Match match in AmdTierPattern().Matches(text))
        {
            var digit = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            tiers.Add("R" + digit);
        }
        foreach (Match match in IntelCoreTierPattern().Matches(text))
            tiers.Add("I" + match.Groups[1].Value);
        foreach (Match match in IntelUltraTierPattern().Matches(text))
            tiers.Add("U" + match.Groups[1].Value);
        if (SnapdragonElitePattern().IsMatch(text))
            tiers.Add("XE");
        if (SnapdragonPlusPattern().IsMatch(text))
            tiers.Add("XP");
        return tiers;
    }

    private static string? FindTieConflictReason(IReadOnlyList<SupportProduct> tied)
    {
        var platforms = tied
            .Select(item => ExtractProcessorPlatforms(item.Description))
            .Where(set => set.Count > 0)
            .Select(set => string.Join(',', set.OrderBy(value => value, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (platforms.Count > 1)
            return $"conflicting CPU platforms: {string.Join(" vs ", platforms)}";

        var years = tied
            .Select(item => ExtractModelYears(item.Description))
            .Where(set => set.Count > 0)
            .Select(set => string.Join(',', set.OrderBy(value => value)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (years.Count > 1)
            return $"conflicting model years: {string.Join(" vs ", years)}";

        var tiers = tied
            .Select(item => ExtractProcessorTiers(item.Description))
            .Where(set => set.Count > 0)
            .Select(set => string.Join(',', set.OrderBy(value => value, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tiers.Count > 1)
            return $"conflicting CPU tiers: {string.Join(" vs ", tiers)}";

        return null;
    }

    private static bool ContainsExactHardwareCode(string description, string identifier)
    {
        var compact = identifier.Trim();
        if (compact.Length < 4 || string.IsNullOrWhiteSpace(description))
            return false;

        var parts = compact.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;

        var pattern = string.Join("-?", parts.Select(Regex.Escape));
        return Regex.IsMatch(
            description,
            $@"(?<![A-Za-z0-9]){pattern}(?![A-Za-z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // Only compare CPU-shaped tokens. RAM sizes, storage and board SKUs are not processors.
    [GeneratedRegex(@"(?<![A-Z0-9])(?:\d{3,5}(?:HX|HS|HK|H|U|V|Y|G\d|HQ)|1[23]\d{2}P|X1[EP]-?\d{2,3}-?\d{3})(?![A-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProcessorModelPattern();

    private static bool HasProcessorConflict(string processor, string description)
    {
        var tiers = ExtractProcessorTiers(processor);
        var offered = ExtractProcessorTiers(description);
        if (tiers.Count > 0 && offered.Count > 0 && !tiers.Overlaps(offered))
            return true;

        var models = ProcessorModelPattern().Matches(processor)
            .Select(match => NormalizeIdentity(match.Value)).ToHashSet(StringComparer.Ordinal);
        if (models.Count == 0)
            return false;
        var offeredModels = ProcessorModelPattern().Matches(description);
        return offeredModels.Count > 0 && !offeredModels.Any(match => models.Contains(NormalizeIdentity(match.Value)));
    }

    private static string? ExclusionReason(string description, MachineIdentity machine,
        HashSet<string> machinePlatforms, HashSet<int> machineYears)
    {
        var productPlatforms = ExtractProcessorPlatforms(description);
        if (machinePlatforms.Count > 0 && productPlatforms.Count > 0 && !productPlatforms.Overlaps(machinePlatforms))
            return "processor platform conflict";

        var productYears = ExtractModelYears(description);
        if (machineYears.Count > 0 && productYears.Count > 0 && !productYears.Overlaps(machineYears))
            return "model year conflict";

        if (HasProcessorConflict(machine.ProcessorName, description))
            return "processor model conflict";

        // Do not let a shared marketing name match a sibling SKU carrying a different concrete board code.
        var machineBoards = ExtractConcreteBoardCodes(string.Join(' ', machine.Identifiers.Append(machine.DeviceName)));
        var productBoards = ExtractConcreteBoardCodes(description);
        if (machineBoards.Count > 0 && productBoards.Count > 0 && !machineBoards.Overlaps(productBoards))
            return "board conflict";

        return null;
    }

    private static int ScoreProduct(
        SupportProduct product,
        MachineIdentity machine,
        HashSet<string> machinePlatforms,
        HashSet<int> machineYears)
    {
        if (ExclusionReason(product.Description, machine, machinePlatforms, machineYears) is not null)
            return 0;

        var productText = NormalizeIdentity(product.Description);
        var score = 0;
        foreach (var identifier in machine.Identifiers)
        {
            var normalized = NormalizeIdentity(identifier);
            // A shared GPU or display spec is never independent SKU evidence.
            if (normalized.Length < 4 || ComponentSpecPattern().IsMatch(identifier.Trim()))
                continue;

            var hardwareCode = !identifier.Any(char.IsWhiteSpace)
                && (identifier.Contains('-') || identifier.Any(char.IsDigit));
            var matched = hardwareCode
                ? ContainsExactHardwareCode(product.Description, identifier)
                : productText.Contains(normalized, StringComparison.Ordinal);
            if (matched)
                score = Math.Max(score, (hardwareCode ? 100 : 70) + Math.Min(normalized.Length, 20));
        }
        if (score < 70)
            return 0;

        foreach (var token in ProcessorIdentityTokens(machine.ProcessorName))
        {
            if (productText.Contains(token, StringComparison.Ordinal))
                score += 30;
        }
        if (machine.MemoryGb > 0
            && Regex.IsMatch(product.Description, $@"\b{machine.MemoryGb}\s*GB\b", RegexOptions.IgnoreCase))
            score += 5;
        return score;
    }

    private static string NormalizeIdentity(string value)
        => NonAlphanumericPattern().Replace(value, string.Empty).ToUpperInvariant();

    private static IReadOnlyList<string> ProcessorIdentityTokens(string value)
        => ProcessorTokenPattern().Matches(value)
            .Select(match => NormalizeIdentity(match.Value))
            .Where(token => token.Length >= 4 && token.Any(char.IsLetter) && token.Any(char.IsDigit))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static async Task<(
        IReadOnlyList<DriverComponent> Components,
        IReadOnlyList<DriverUpdate> Updates,
        IReadOnlyDictionary<int, string> AvailableVersions,
        bool Ambiguous,
        bool Incomplete)> ReadSupportPackagesAsync(
        SupportEndpoint endpoint,
        IReadOnlyList<string> offeringCodes,
        IReadOnlyList<DriverComponent> installedComponents,
        CancellationToken cancellationToken)
    {
        // The category tree follows the interface language so the groups read translated,
        // while the package rows are only served by the Chinese site. The two requests
        // therefore address different hosts on purpose; the category ids are the key that
        // ties them together.
        var catalogEndpoint = endpoint;
        var packageEndpoint = ChinesePackageEndpoint;
        var byId = installedComponents.ToDictionary(component => component.Id);
        var discovered = new Dictionary<int, DriverComponent>();
        var updates = new List<DriverUpdate>();
        var versions = new Dictionary<int, string>();
        var perOffering = new List<(
            string OfferingCode,
            List<DriverComponent> Discovered,
            List<DriverUpdate> Updates,
            Dictionary<int, string> Versions)>(offeringCodes.Count);
        var incomplete = 0;
        var offeringCodesCount = offeringCodes.Count;
        foreach (var offeringCode in offeringCodes)
        {
            using var catalogDocument = await GetSupportJsonAsync(catalogEndpoint,
                "/knowledgeBase/getKnowCatalog/1000",
                new Dictionary<string, string>
                {
                    ["knowTypeId"] = "63",
                    ["orderType"] = "1",
                    ["page"] = "1",
                    ["pageSize"] = "100",
                    ["offeringCode"] = offeringCode,
                    ["cflag"] = "1"
                }, cancellationToken);
            if (!catalogDocument.RootElement.TryGetProperty("responseData", out var catalogData)
                || !catalogData.TryGetProperty("catalogList", out var catalogList)
                || catalogList.ValueKind != JsonValueKind.Array)
            {
                Interlocked.Exchange(ref incomplete, 1);
                AppLog.Error($"HONOR support catalog response for offering '{offeringCode}' was missing catalogList");
                continue;
            }

            var categories = catalogList.EnumerateArray()
                .Select(category => new SupportCategory(
                    Text(category, "knowTypeId") ?? string.Empty,
                    Text(category, "knowTypeName") ?? string.Empty))
                // Category 630 holds companion applications (PCManager, SafeErase), not drivers or firmware.
                .Where(category => !string.IsNullOrWhiteSpace(category.Id) && category.Id != "630")
                .ToList();
            using var requestSlots = new SemaphoreSlim(SupportRequestConcurrency);
            var packageTasks = categories.Select(async category =>
            {
                await requestSlots.WaitAsync(cancellationToken);
                try
                {
                    using var policyDocument = await GetSupportJsonAsync(packageEndpoint,
                        "/knowledgeBase/getServicePolicy/1000",
                        new Dictionary<string, string>
                        {
                            ["knowTypeId"] = category.Id,
                            ["orderType"] = "1",
                            ["page"] = "1",
                            ["pageSize"] = "999",
                            ["offeringCode"] = offeringCode,
                            ["driverDown"] = "true",
                            ["cflag"] = "1"
                        }, cancellationToken);
                    if (!policyDocument.RootElement.TryGetProperty("responseData", out var data)
                        || !data.TryGetProperty("detailList", out var details)
                        || details.ValueKind != JsonValueKind.Array)
                    {
                        Interlocked.Exchange(ref incomplete, 1);
                        AppLog.Error($"HONOR support package list for offering '{offeringCode}' category '{category.Id}' was missing detailList");
                        return Array.Empty<SupportPackage>();
                    }
                    return details.EnumerateArray()
                        .Select(item => new SupportPackage(
                            Text(item, "resourceTitle") ?? category.Name,
                            NormalizeSupportVersion(Text(item, "versionNumber") ?? string.Empty),
                            Text(item, "downloadUrl") ?? string.Empty,
                            Text(item, "updateTime"), category.Id, category.Name))
                        .Where(package => !string.IsNullOrWhiteSpace(package.Version)
                            && !string.IsNullOrWhiteSpace(package.Url))
                        .ToArray();
                }
                finally
                {
                    requestSlots.Release();
                }
            });

            var packages = (await Task.WhenAll(packageTasks)).SelectMany(items => items).ToList();
            var (offeringDiscovered, offeringUpdates, offeringVersions) =
                MapSupportPackages(packages, byId);
            perOffering.Add((offeringCode, offeringDiscovered, offeringUpdates, offeringVersions));
        }

        if (HasConflictingTiedOfferings(perOffering.Select(item => (IReadOnlyDictionary<int, string>)item.Versions).ToList()))
        {
            AppLog.Error($"Ambiguous tied HONOR support offerings ({string.Join(", ", offeringCodes)}) disagreed on BIOS or board drivers; skipping support catalog merge");
            return ([], [], new Dictionary<int, string>(), true, false);
        }

        foreach (var offering in perOffering)
        {
            foreach (var component in offering.Discovered)
                discovered.TryAdd(component.Id, component);
            foreach (var (id, version) in offering.Versions)
            {
                if (!versions.TryGetValue(id, out var known) || CompareVersions(version, known) > 0)
                    versions[id] = version;
            }
            updates.AddRange(offering.Updates);
        }
        return (discovered.Values.ToList(), updates, versions, false,
            offeringCodesCount > 0 && Volatile.Read(ref incomplete) == 1);
    }

    internal static (
        List<DriverComponent> Discovered,
        List<DriverUpdate> Updates,
        Dictionary<int, string> Versions) MapSupportPackages(
        IReadOnlyList<SupportPackage> packages,
        IReadOnlyDictionary<int, DriverComponent> installedById)
    {
        var discovered = new List<DriverComponent>();
        var updates = new List<DriverUpdate>();
        var versions = new Dictionary<int, string>();
        foreach (var package in packages)
        {
            var id = SupportComponentId(package.Title, package.CategoryId);
            DriverComponent component;
            if (id > 0 && installedById.TryGetValue(id, out var installed))
                component = installed;
            else
            {
                if (id <= 0)
                    id = StableSupportComponentId(package.CategoryId + "|" + package.Title);
                var catalogItem = ComponentCatalog.FirstOrDefault(entry => entry.Id == id);
                component = new DriverComponent(id, catalogItem?.Name ?? package.Title,
                    catalogItem?.DisplayName ?? package.CategoryName, "0", string.Empty,
                    NormalizeSupportTitle(package.Title, package.Version), catalogItem?.AppName);
                discovered.Add(component);
            }
            if (!versions.TryGetValue(id, out var known) || CompareVersions(package.Version, known) > 0)
                versions[id] = package.Version;
            updates.Add(new DriverUpdate(component, package.Version, string.Empty, package.Url, 0, null,
                NormalizeReleaseDate(package.UpdateTime),
                IsNewerVersion(package.Version, component.CurrentVersion),
                NormalizeSupportTitle(package.Title, package.Version)));
        }
        return (discovered, updates, versions);
    }

    /// <summary>
    /// Tied top-score support offerings are safe to merge only when they represent identical
    /// motherboards (e.g., RAM/SSD/colour SKUs sharing one BIOS and driver set). If tied
    /// offerings disagree on BIOS (id 23) or any shared driver component, merging and
    /// picking the highest version could offer a sibling board's firmware or driver.
    /// </summary>
    internal static bool HasConflictingTiedOfferings(
        IReadOnlyList<IReadOnlyDictionary<int, string>> perOfferingVersions)
    {
        if (perOfferingVersions.Count <= 1)
            return false;

        string? biosVersion = null;
        var baseline = new Dictionary<int, string>();
        var conflictedComponents = new HashSet<int>();
        foreach (var offering in perOfferingVersions)
        {
            if (offering.TryGetValue(23, out var bios))
            {
                if (biosVersion is null)
                    biosVersion = bios;
                else if (CompareVersions(biosVersion, bios) != 0)
                    return true;
            }

            foreach (var (id, version) in offering)
            {
                if (id <= 0 || id == 23)
                    continue;
                if (!baseline.TryGetValue(id, out var first))
                    baseline[id] = version;
                else if (CompareVersions(first, version) != 0)
                    conflictedComponents.Add(id);
            }
        }

        return conflictedComponents.Count > 0;
    }

    private static async Task<JsonDocument> GetSupportJsonAsync(
        SupportEndpoint endpoint,
        string path,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        var allParameters = parameters.ToDictionary(item => item.Key, item => item.Value);
        allParameters["areaCode"] = endpoint.CountryCode;
        allParameters["langCode"] = endpoint.Language;
        if (!endpoint.MinimalParameters)
        {
            allParameters["channelCode"] = "HONOR";
            allParameters["countryCode"] = endpoint.CountryCode;
            allParameters["country"] = endpoint.CountryCode;
            allParameters["language"] = endpoint.Language;
            allParameters["siteCode"] = endpoint.SiteCode;
        }
        allParameters["jsonp"] = "callback";
        var query = string.Join('&', allParameters.Select(item =>
            $"{Uri.EscapeDataString(item.Key)}={Uri.EscapeDataString(item.Value)}"));
        var jsonp = await Http.GetStringAsync($"{endpoint.ApiUrl}{path}?{query}", cancellationToken);
        var start = jsonp.IndexOf('(');
        var end = jsonp.LastIndexOf(')');
        if (start < 0 || end <= start)
            throw new InvalidDataException("HONOR support returned invalid JSONP.");
        return JsonDocument.Parse(jsonp[(start + 1)..end]);
    }

    private static bool TryProductList(JsonElement root, out JsonElement productList)
    {
        productList = default;
        return Text(root, "responseCode") == "200"
            && root.TryGetProperty("responseData", out var data)
            && data.TryGetProperty("productList", out productList);
    }

    private static int StableSupportComponentId(string value)
    {
        uint hash = 2166136261;
        foreach (var character in value)
            hash = (hash ^ char.ToUpperInvariant(character)) * 16777619;
        return 1000 + (int)(hash % 1_000_000);
    }

    // Classification deliberately ignores the catalog's category name: the name is
    // localized by whichever endpoint the interface language picked, so matching on it
    // would classify the same package differently in Chinese, English, and Russian. The
    // numeric category id is language-stable, and the title always comes from the
    // Chinese package server.
    internal static int SupportComponentId(string title, string category)
    {
        // A firmware title can contain a driver keyword. The BIOS category must win.
        if (category == "6310") return 23;
        if (category == "630") return 0;
        if (title.Contains("HonorCamera", StringComparison.OrdinalIgnoreCase)
            || title.Contains("Honor Camera", StringComparison.OrdinalIgnoreCase)
            || title.Contains("ASvid", StringComparison.OrdinalIgnoreCase))
            return HonorCameraComponentId;
        if (title.Contains("Camera", StringComparison.OrdinalIgnoreCase)) return CameraComponentId;
        if (title.Contains("ISST", StringComparison.OrdinalIgnoreCase)) return 65;
        if (title.Contains("IntelME", StringComparison.OrdinalIgnoreCase)) return 2;
        if (title.Contains("Monitor", StringComparison.OrdinalIgnoreCase)) return 41;
        if (title.Contains("MEP", StringComparison.OrdinalIgnoreCase)) return 78;
        if (title.Contains("SerialIO", StringComparison.OrdinalIgnoreCase)) return 4;
        if (title.Contains("VHID", StringComparison.OrdinalIgnoreCase)) return 88;
        if (title.Contains("DPTF", StringComparison.OrdinalIgnoreCase)) return 6;
        if (title.Contains("PPM", StringComparison.OrdinalIgnoreCase)
            && !title.Contains("AMD", StringComparison.OrdinalIgnoreCase)) return 55;
        if (title.Contains("TXT", StringComparison.OrdinalIgnoreCase)) return 56;
        if (title.Contains("NPU", StringComparison.OrdinalIgnoreCase)) return 74;
        if (title.Contains("NFC", StringComparison.OrdinalIgnoreCase)) return 52;
        if (title.Contains("iPMT", StringComparison.OrdinalIgnoreCase)) return 73;
        if (title.Contains("VDisplay", StringComparison.OrdinalIgnoreCase)) return 87;
        if (title.Contains("WDT", StringComparison.OrdinalIgnoreCase)) return 12;
        if (title.Contains("Retime", StringComparison.OrdinalIgnoreCase)) return RetimeComponentId;
        if (category == "631")
        {
            if (title.Contains("AMDI2C", StringComparison.OrdinalIgnoreCase)) return AmdI2cComponentId;
            if (title.Contains("AMDPEP", StringComparison.OrdinalIgnoreCase)) return AmdPepComponentId;
            if (title.Contains("AMDPPM", StringComparison.OrdinalIgnoreCase)) return AmdPpmComponentId;
            if (title.Contains("AMDPSP", StringComparison.OrdinalIgnoreCase)) return AmdPspComponentId;
            if (title.Contains("AMDSMBus", StringComparison.OrdinalIgnoreCase)) return AmdSmbusComponentId;
            if (title.Contains("AMDGPIO", StringComparison.OrdinalIgnoreCase)) return AmdGpioComponentId;
            if (title.Contains("AMDPMF", StringComparison.OrdinalIgnoreCase)) return AmdPmfComponentId;
            // Unknown AMD chipset sub-packages must stay separate rather than merging into generic id=1.
            if (title.Contains("AMD", StringComparison.OrdinalIgnoreCase)) return 0;
            return 1;
        }
        if (category == "633") return 3;
        if (category == "634") return 15;
        if (category == "635") return 16;
        if (category == "637") return 18;
        if (category == "638") return HotkeyOsdComponentId;
        if (category == "639") return 14;
        return 0;
    }

    internal static string NormalizeSupportVersion(string value)
    {
        // A title can carry more than one dotted number ("Chipset 10.1.56.27 for
        // Win11 23.2"), so take the most detailed one instead of the last one, which
        // is usually an operating system or revision suffix.
        var dotted = DottedVersionPattern().Matches(value)
            .Select(match => match.Value)
            .OrderByDescending(match => match.Count(character => character == '.'))
            .FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(dotted))
            return dotted;
        var numeric = LongNumberPattern().Matches(value)
            .Select(match => match.Value)
            .LastOrDefault();
        return string.IsNullOrWhiteSpace(numeric) ? value.Trim() : numeric;
    }

    private static string? NormalizeReleaseDate(string? value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    private static string NormalizeSupportTitle(string title, string version)
    {
        var normalized = FirmwareSuffixPattern().Replace(title, string.Empty).Trim(' ', '_');
        if (!string.IsNullOrWhiteSpace(version))
        {
            normalized = Regex.Replace(
                normalized, @"[\s_]*" + Regex.Escape(version) + @"\s*$", string.Empty,
                RegexOptions.IgnoreCase).Trim(' ', '_');
        }
        return normalized;
    }

    private static MachineIdentity ReadMachineIdentity()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\HONOR\BIOS");
        var deviceName = NonPlaceholderIdentity(Convert.ToString(key?.GetValue("DeviceTypeEx")));
        var cVersion = NonPlaceholderIdentity(Convert.ToString(key?.GetValue("CVersion")));
        var identifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddIdentity(identifiers, deviceName);
        AddIdentity(identifiers, cVersion);

        using var systemSearcher = new ManagementObjectSearcher(
            "SELECT Model, SystemFamily, SystemSKUNumber, TotalPhysicalMemory FROM Win32_ComputerSystem");
        using var systemResults = systemSearcher.Get();
        var system = systemResults.Cast<ManagementObject>().FirstOrDefault();
        var systemModel = NonPlaceholderIdentity(Convert.ToString(system?["Model"]));
        var systemSku = NonPlaceholderIdentity(Convert.ToString(system?["SystemSKUNumber"]));
        AddIdentity(identifiers, systemModel);
        AddIdentity(identifiers, Convert.ToString(system?["SystemFamily"]));
        AddIdentity(identifiers, systemSku);

        using var productSearcher = new ManagementObjectSearcher(
            "SELECT Name, Version, SKUNumber FROM Win32_ComputerSystemProduct");
        using var productResults = productSearcher.Get();
        foreach (var product in productResults.Cast<ManagementObject>())
        {
            AddIdentity(identifiers, Convert.ToString(product["Name"]));
            AddIdentity(identifiers, Convert.ToString(product["Version"]));
            AddIdentity(identifiers, Convert.ToString(product["SKUNumber"]));
        }

        var boardIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddIdentity(boardIdentities, systemModel);
        using var boardSearcher = new ManagementObjectSearcher("SELECT Product FROM Win32_BaseBoard");
        using var boardResults = boardSearcher.Get();
        foreach (var board in boardResults.Cast<ManagementObject>())
            AddIdentity(boardIdentities, Convert.ToString(board["Product"]));
        identifiers.UnionWith(boardIdentities);

        if (string.IsNullOrWhiteSpace(deviceName))
            deviceName = systemModel ?? Convert.ToString(Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", "HONOR"));
        if (string.IsNullOrWhiteSpace(cVersion))
            cVersion = systemSku ?? Convert.ToString(Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemSKU", string.Empty));
        using var cpuSearcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
        using var cpuResults = cpuSearcher.Get();
        var processor = cpuResults.Cast<ManagementObject>()
            .Select(item => Convert.ToString(item["Name"]))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
        _ = ulong.TryParse(Convert.ToString(system?["TotalPhysicalMemory"]), out var memoryBytes);
        return new MachineIdentity(
            string.IsNullOrWhiteSpace(deviceName) ? "HONOR" : deviceName,
            cVersion ?? string.Empty,
            processor,
            (int)Math.Round(memoryBytes / 1024d / 1024d / 1024d),
            identifiers.ToList(), boardIdentities.Append(deviceName ?? string.Empty).ToArray());
    }

    internal static string? NonPlaceholderIdentity(string? value)
        => value?.Trim() is { Length: > 0 } text
            && !text.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase)
            && !text.Equals("Default string", StringComparison.OrdinalIgnoreCase) ? text : null;

    private static void AddIdentity(ISet<string> identifiers, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && !value.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase)
            && !value.Equals("Default string", StringComparison.OrdinalIgnoreCase))
            identifiers.Add(value.Trim());
    }

    internal static Uri GetDownloadUrl(string baseUrl)
    {
        var builder = new UriBuilder(baseUrl) { Scheme = Uri.UriSchemeHttps, Port = -1 };
        var extension = Path.GetExtension(builder.Path);
        // The platform hands out a package *directory* (/TDS/data/files/.../f1/), and both
        // HONOR package hosts keep the archive inside it under the same name: asking for the
        // directory itself answers 403, <directory>/full/update.zip answers 200.
        if (string.IsNullOrWhiteSpace(extension)
            && (IsHostWithin(builder.Host, "hihonorcloud.com") || IsHostWithin(builder.Host, "hihonorcdn.com")))
            builder.Path = builder.Path.TrimEnd('/') + "/full/update.zip";
        return builder.Uri;
    }

    // The platform answers with packages on its own CDN (update.hihonorcdn.com), which is
    // not one of the domains the request itself goes to. Missing it dropped every package
    // the platform offered: the check reported "0 updates" while HONOR did have them, and
    // only the slower support catalog - which hosts its files on honor.com - stayed.
    internal static bool IsOfficialDriverHost(string host)
        => IsHostWithin(host, "honor.com")
            || IsHostWithin(host, "hihonor.com")
            || IsHostWithin(host, "hihonorcloud.com")
            || IsHostWithin(host, "hihonorcdn.com");

    // The dot before the domain is the whole point: EndsWith("honor.com") would accept
    // notahonor.com, which is how an impostor host got through once.
    private static bool IsHostWithin(string host, string domain)
        => host.Equals(domain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    internal static void ExtractNestedArchivesSafely(
        string rootDirectory,
        DriverArchive.ExtractionBudget budget,
        CancellationToken cancellationToken = default)
    {
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var depth = 0; depth < 4; depth++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var archives = Directory.GetFiles(rootDirectory, "*.zip", SearchOption.AllDirectories)
                .Where(path => extracted.Add(Path.GetFullPath(path)))
                .ToArray();
            if (archives.Length == 0)
                return;
            foreach (var archive in archives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var destination = Path.Combine(Path.GetDirectoryName(archive)!,
                    Path.GetFileNameWithoutExtension(archive));
                Directory.CreateDirectory(destination);
                DriverArchive.Extract(archive, destination, budget, cancellationToken);
            }
        }
    }

    private static void VerifyInstallerSignature(string path)
    {
        if (!WinTrust.IsSignatureValid(path))
            throw new InvalidDataException(L.T(
                "Цифровая подпись установщика недействительна.",
                "The installer digital signature is invalid.",
                "安装程序数字签名无效。"));
    }

    // Matches a device name.  Short keywords are matched as whole words, because as
    // a plain substring they hit unrelated devices: "npu" occurs inside "Microsoft
    // Input Configuration Device", which used to be reported as the installed
    // neural processor and made every NPU package look like an update.
    private static bool Has(PnpDriver driver, string value)
        => value.Length <= 4 && value.All(char.IsLetterOrDigit)
            ? HasWord(driver.DeviceName, value)
            : driver.DeviceName.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static bool HasWord(string text, string value)
    {
        for (var index = text.IndexOf(value, StringComparison.OrdinalIgnoreCase);
             index >= 0;
             index = text.IndexOf(value, index + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = index + value.Length;
            if ((index == 0 || !char.IsLetterOrDigit(text[index - 1]))
                && (end == text.Length || !char.IsLetterOrDigit(text[end])))
                return true;
        }
        return false;
    }

    private static bool IdHas(PnpDriver driver, string value)
        => driver.DeviceId.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static bool ClassIs(PnpDriver driver, string value)
        => driver.DeviceClass.Equals(value, StringComparison.OrdinalIgnoreCase);

    private static bool IsGenericProvider(PnpDriver driver)
        => string.IsNullOrWhiteSpace(driver.Provider)
        || driver.Provider.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
        || driver.Provider.Contains("Standard", StringComparison.OrdinalIgnoreCase);

    private static bool IsDisplayAdapter(PnpDriver driver, string vendorId)
        => (ClassIs(driver, "DISPLAY") || Has(driver, "graphics") || Has(driver, "arc(tm)"))
        && IdHas(driver, vendorId)
        && !IsGenericProvider(driver);

    private static string FingerprintPackageType(PnpDriver driver)
    {
        var match = VidPidPattern().Match(driver.DeviceId);
        return match.Success ? match.Value.ToUpperInvariant() : string.Empty;
    }

    internal static int CompareVersions(string left, string right)
    {
        var a = VersionParts(left);
        var b = VersionParts(right);
        for (var index = 0; index < Math.Max(a.Length, b.Length); index++)
        {
            var av = index < a.Length ? a[index] : 0;
            var bv = index < b.Length ? b[index] : 0;
            if (av != bv)
                return av.CompareTo(bv);
        }
        return a.Length > 0 && b.Length > 0
            ? 0
            : string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }

    // Reports an update only when the offered version can honestly be compared with
    // what Windows reports for the installed driver.  Anything else - an undetected
    // component, a build date against a driver version, two unrelated numbering
    // schemes - is left alone rather than announced as an update that then refuses
    // to install.
    private static bool IsNewerVersion(string available, string installed)
        => IsComparableVersion(available, installed) && CompareVersions(available, installed) > 0;

    internal static bool IsComparableVersion(string available, string installed)
    {
        if (string.IsNullOrWhiteSpace(available) || string.IsNullOrWhiteSpace(installed)
            || installed == "0")
            return false;

        // The support site often exposes a package build date (for example
        // 20260619), while Windows reports the actual driver version
        // (for example 10.18.26100.3). These values are not comparable.
        if (IsDateCode(available) != IsDateCode(installed))
            return false;

        var availableParts = VersionParts(available);
        var installedParts = VersionParts(installed);
        if (availableParts.Length == 0 || installedParts.Length == 0)
            return false;

        // A package numbered "2.5" says nothing about a driver numbered
        // "10.1.19627.8492"; comparing those digit by digit only invents updates.
        return Math.Abs(availableParts.Length - installedParts.Length) <= 1;
    }

    private static bool IsDateCode(string value) => DateCodePattern().IsMatch(value);

    private static int[] VersionParts(string value)
        => NumberPattern().Matches(value)
            .Select(match => int.TryParse(match.Value, out var part) ? part : 0)
            .ToArray();

    private static System.Management.EnumerationOptions ForwardOnly() => new()
    {
        Rewindable = false,
        ReturnImmediately = true,
        BlockSize = 64
    };

    internal const int CameraComponentId = 76;
    internal const int AmdI2cComponentId = 101;
    internal const int AmdPepComponentId = 102;
    internal const int AmdPpmComponentId = 103;
    internal const int AmdPspComponentId = 104;
    internal const int AmdSmbusComponentId = 105;
    internal const int AmdGpioComponentId = 106;
    internal const int AmdPmfComponentId = 107;
    internal const int HonorCameraComponentId = 108;
    internal const int RetimeComponentId = 109;
    internal const int HotkeyOsdComponentId = 110;

    [GeneratedRegex(@"^([A-Z]{3})-([A-WY-Z])XX[A-Z]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TemplateModelPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9-])([A-Z]{3})-(XXX[A-Z]?)(?![A-Za-z0-9-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnverifiedPlaceholderPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:Snapdragon|Qualcomm|X\s+Elite|X\s+Plus|X1[EP](?:-?\d{2,3})?)(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SnapdragonPlatformPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:X\s+Elite|X1E(?:-?\d{2,3})?)(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SnapdragonElitePattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:X\s+Plus|X1P(?:-?\d{2,3})?)(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SnapdragonPlusPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])AMD(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AmdPlatformPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])Intel(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelPlatformPattern();

    // Exclude only recognizable numeric specifications. Other suffixes may be board codes.
    [GeneratedRegex(@"\A(?:(?:RTX|GTX)-[0-9]{3,4}(?:Ti|S)?|FHD-[0-9]{2,3}(?:Hz)?|PCI-[1-7])\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComponentSpecPattern();

    private static readonly HashSet<string> NonBoardPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "USB", "WIN", "DDR", "SSD", "CPU", "GPU", "AMD", "HDR", "SDR", "IPS", "LED", "NFC", "FPS", "PRO", "MAX"
    };

    internal static HashSet<string> ExtractConcreteBoardCodes(string? text)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
            return codes;

        foreach (Match match in ConcreteBoardCodePattern().Matches(text))
        {
            var prefix = match.Groups[1].Value.ToUpperInvariant();
            if (NonBoardPrefixes.Contains(prefix) || ComponentSpecPattern().IsMatch(match.Value))
                continue;
            var code = $"{prefix}-{match.Groups[2].Value.ToUpperInvariant()}";
            if (ExtractTemplateModelPrefix(code) is not null || ExtractUnverifiedPlaceholderCode(code) is not null)
                continue;
            var suffix = match.Groups[2].Value;
            if (suffix.Length == 1 || suffix.Any(char.IsDigit))
                codes.Add(code);
        }
        return codes;
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9-])([A-Z]{3})-([A-Z0-9]{1,6})(?![A-Za-z0-9-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConcreteBoardCodePattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9-])(20[2-3]\d)(?![A-Za-z0-9-])", RegexOptions.CultureInvariant)]
    private static partial Regex ModelYearPattern();

    [GeneratedRegex(@"(?:(?<![A-Za-z0-9])|(?<=(?<![0-9])20\d{2}))(?:Ryzen\s+([3579])|R([3579]))(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AmdTierPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])i([3579])(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelCoreTierPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])Ultra\s*([579])(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelUltraTierPattern();

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NonAlphanumericPattern();

    [GeneratedRegex(@"\b[A-Za-z0-9]*\d[A-Za-z0-9-]{2,}\b")]
    private static partial Regex ProcessorTokenPattern();

    [GeneratedRegex(@"\d+(?:\.\d+)+")]
    private static partial Regex DottedVersionPattern();

    [GeneratedRegex(@"\d{6,}")]
    private static partial Regex LongNumberPattern();

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^20\d{6}$")]
    private static partial Regex DateCodePattern();

    [GeneratedRegex(@"[\s_]*Firmware\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex FirmwareSuffixPattern();

    [GeneratedRegex("VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase)]
    private static partial Regex VidPidPattern();

    internal static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ToString().Trim() is { Length: > 0 } text ? text : null;

    private static bool TryInt(JsonElement element, string name, out int value)
        => int.TryParse(Text(element, name), out value);

    internal sealed record PnpDriver(
        string DeviceName,
        string DeviceId,
        string Version,
        string Provider,
        string DeviceClass);
    internal sealed record MachineIdentity(
        string DeviceName,
        string CVersion,
        string ProcessorName,
        int MemoryGb,
        IReadOnlyList<string> Identifiers,
        IReadOnlyList<string>? BoardIdentities = null);
    private sealed record SupportEndpoint(
        string ApiUrl,
        string CountryCode,
        string Language,
        string SiteCode,
        bool MinimalParameters = false);
    internal sealed record SupportProduct(string OfferingCode, string Description, string? Name = null, string? BoardText = null);
    internal sealed record SupportMatchDiagnosis(
        IReadOnlyList<string> Offerings,
        bool Ambiguous,
        string Basis,
        string? Reason);
    private sealed record SupportCategory(string Id, string Name);
    internal sealed record SupportPackage(
        string Title,
        string Version,
        string Url,
        string? UpdateTime,
        string CategoryId,
        string CategoryName);
    private sealed record CatalogItem(int Id, string Name, string DisplayName, string? AppName = null);

    // One endpoint per regional support site. The interface language decides which one is
    // asked first and which sites serve as spares; nothing else differs between them.
    // The Chinese site maps no underscore form of the language code: "zh_cn" answers
    // "mapping langCode is null" and the catalog silently falls back to another region,
    // while the hyphenated "zh-cn" returns the translated category names.
    private static readonly SupportEndpoint CnEndpoint = new(
        "https://selfservice-cn.honor.com/ccpcmd/services/dispatch/secured/CCPC/EN", "CN", "zh-cn", "zh_CN_X");

    private static readonly SupportEndpoint GbEndpoint = new(
        "https://selfservice-eu.honor.com/ccpcmd/services/dispatch/secured/CCPC/EN", "GB", "en", "en_GB_X");

    private static readonly SupportEndpoint UzEndpoint = new(
        "https://selfservice-ap.honor.com/ccpcmd/services/dispatch/secured/CCPC/EN", "UZ", "ru", "ru_UZ_X");

    // Chinese and English readers get a spare site in a language they can read; a Russian
    // interface keeps the English site as its spare, the order this had before the catalog
    // started following the interface language.
    private static SupportEndpoint[] PreferredSupportEndpoints() => L.Language switch
    {
        AppLanguage.Russian => [UzEndpoint, GbEndpoint, CnEndpoint],
        AppLanguage.Chinese => [CnEndpoint, GbEndpoint, UzEndpoint],
        _ => [GbEndpoint, CnEndpoint, UzEndpoint]
    };

    // Only the Chinese site lists the packages, and it answers a smaller parameter set.
    // Derived from CnEndpoint so the host cannot drift from the catalog endpoint above.
    private static readonly SupportEndpoint ChinesePackageEndpoint =
        CnEndpoint with { Language = "zh-cn", SiteCode = string.Empty, MinimalParameters = true };

    private static readonly CatalogItem[] ComponentCatalog =
    [
        new(1, "Chipset", "Chipset"),
        new(2, "ME", "Intel Management Engine"),
        new(3, "Graphics", "Graphics"),
        new(4, "SerialIO", "Serial IO"),
        new(6, "DPTF", "Platform framework"),
        new(12, "WDT", "Watchdog"),
        new(14, "Audio", "Audio"),
        new(15, "WiFi", "Wi-Fi"),
        new(16, "BT", "Bluetooth"),
        new(18, "EgisFingerPrint", "Fingerprint"),
        new(23, "BIOS", "BIOS"),
        new(41, "Monitor", "Monitor"),
        new(52, "NFC", "NFC"),
        new(55, "PPM", "Intel PPM"),
        new(56, "TXT", "Intel TXT"),
        new(65, "ISST", "Intel Smart Sound"),
        new(73, "iPMT", "Intel PMT"),
        new(74, "NPU", "Intel NPU"),
        new(76, "LuxvisionsCameraDrv", "Camera", "HonorCamera"),
        new(78, "MEP", "Windows Studio Effects"),
        new(87, "VDisplay", "Virtual Display"),
        new(88, "VHID", "Virtual HID")
    ];

    private sealed class VersionPartComparer : IComparer<int[]>
    {
        internal static readonly VersionPartComparer Instance = new();
        public int Compare(int[]? x, int[]? y)
        {
            x ??= [];
            y ??= [];
            for (var index = 0; index < Math.Max(x.Length, y.Length); index++)
            {
                var difference = (index < x.Length ? x[index] : 0).CompareTo(index < y.Length ? y[index] : 0);
                if (difference != 0)
                    return difference;
            }
            return 0;
        }
    }
}

internal static class WinTrust
{
    private static readonly Guid ActionGenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
    // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT (recommended over checking root CAs).
    private const uint RevocationCheckChainExcludeRoot = 0x00000080;
    private const uint RevocationCheckNone = 0x00000010;
    private const uint CacheOnlyUrlRetrieval = 0x00001000;
    private const uint CertERevocationFailure = 0x800B010E;
    private const uint CryptERevocationOffline = 0x80092013;

    internal static bool IsSignatureValid(string filePath)
    {
        var status = Verify(filePath, RevocationCheckChainExcludeRoot);
        if (status == 0)
            return true;

        // If the only problem was unreachable CRL/OCSP servers (e.g., offline or stale
        // WinINET proxy), retry with WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL
        // so valid signed installers are not blocked when revocation endpoints cannot be
        // reached. Trade-off: this offline fallback disables revocation checking on the retry
        // (including cached revocations) while still verifying the signature and chain.
        if (IsOfflineRevocationStatus(status))
        {
            var offlineStatus = Verify(filePath, RevocationCheckNone | CacheOnlyUrlRetrieval);
            if (offlineStatus == 0)
            {
                AppLog.Info($"Installer signature valid, but revocation check could not reach server (0x{status:X8}) for {Path.GetFileName(filePath)}");
                return true;
            }

            AppLog.Error($"Installer signature verification failed (0x{status:X8}, offline recheck 0x{offlineStatus:X8}) for {Path.GetFileName(filePath)}");
            return false;
        }

        AppLog.Error($"Installer signature verification failed (0x{status:X8}) for {Path.GetFileName(filePath)}");
        return false;
    }

    internal static bool IsOfflineRevocationStatus(uint status)
        => status is CertERevocationFailure or CryptERevocationOffline;

    private static uint Verify(string filePath, uint providerFlags)
    {
        var fileInfo = new WinTrustFileInfo(filePath);
        var data = new WinTrustData(fileInfo, providerFlags);
        try
        {
            return WinVerifyTrust(IntPtr.Zero, ActionGenericVerifyV2, data);
        }
        finally
        {
            data.Dispose();
            fileInfo.Dispose();
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid actionId,
        WinTrustData data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class WinTrustFileInfo : IDisposable
    {
        private readonly uint StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>();
        private IntPtr FilePath;
        private readonly IntPtr FileHandle = IntPtr.Zero;
        private readonly IntPtr KnownSubject = IntPtr.Zero;

        internal WinTrustFileInfo(string path) => FilePath = Marshal.StringToCoTaskMemUni(path);

        public void Dispose()
        {
            if (FilePath != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(FilePath);
                FilePath = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class WinTrustData : IDisposable
    {
        private readonly uint StructSize = (uint)Marshal.SizeOf<WinTrustData>();
        private readonly IntPtr PolicyCallbackData = IntPtr.Zero;
        private readonly IntPtr SIPClientData = IntPtr.Zero;
        private readonly uint UIChoice = 2;
        private readonly uint RevocationChecks = 0;
        private readonly uint UnionChoice = 1;
        private IntPtr FileInfoPtr;
        private readonly uint StateAction = 0;
        private readonly IntPtr StateData = IntPtr.Zero;
        private readonly string? URLReference = null;
        private readonly uint ProviderFlags;
        private readonly uint UIContext = 0;

        internal WinTrustData(WinTrustFileInfo fileInfo, uint providerFlags)
        {
            ProviderFlags = providerFlags;
            FileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, FileInfoPtr, false);
        }

        public void Dispose()
        {
            if (FileInfoPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(FileInfoPtr);
                FileInfoPtr = IntPtr.Zero;
            }
        }
    }
}
