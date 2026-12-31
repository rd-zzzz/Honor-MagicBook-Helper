namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyProxyRoute()
    {
        var api = new Uri("https://api.github.com/repos/rd-zzzz/Honor-MagicBook-Helper/releases/latest");
        var plain = new Uri("http://example.com/file");
        Assert(ApplicationUpdateService.IsVersionedBackup("app.exe", "app.exe.3.3.0-abc.old"), "Owned backup");
        Assert(!ApplicationUpdateService.IsVersionedBackup("app.exe", "app.exe.mine.old"), "Keep unrelated file");
        var first = ApplicationUpdateWatcher.BeginCheck();
        var newer = ApplicationUpdateWatcher.BeginCheck();
        var asset = new ApplicationUpdate(new Version(3, 4, 0), api, api, 32, "x");
        Assert(ApplicationUpdateWatcher.Publish(newer, asset), "Accept new check");
        Assert(!ApplicationUpdateWatcher.Publish(first, null), "Reject late old answer");
        var replaced = asset with { Sha256 = "y", Size = 33 };
        ApplicationUpdateWatcher.Publish(ApplicationUpdateWatcher.BeginCheck(), replaced);
        AssertEqual(ApplicationUpdateWatcher.Available, replaced, "Update same-version metadata");
        ApplicationUpdateWatcher.Publish(ApplicationUpdateWatcher.BeginCheck(), null);

        // The WinINET "ProxyServer" value in the forms the tools actually write.
        AssertEqual(SystemProxyRoute.ParseProxyServer("127.0.0.1:7890", api)?.Port, 7890, "host:port");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http://127.0.0.1:7890/", api)?.Port, 7890, "scheme form");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http=127.0.0.1:7890;https=127.0.0.1:7891", api)?.Port, 7891,
            "https entry wins for an https target");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http=127.0.0.1:7890;https=127.0.0.1:7891", plain)?.Port, 7890,
            "http entry wins for an http target");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http=127.0.0.1:7890", api)?.Port, 7890,
            "http entry carries https when it is the only one");
        AssertEqual(SystemProxyRoute.ParseProxyServer("[::1]:7890", api)?.Port, 7890, "bracketed IPv6");
        AssertEqual(SystemProxyRoute.ParseProxyServer("proxy.local", api)?.Port, 80, "missing port defaults to 80");
        Assert(SystemProxyRoute.ParseProxyServer(null, api) is null, "no proxy server");
        Assert(SystemProxyRoute.ParseProxyServer("  ", api) is null, "blank proxy server");
        Assert(SystemProxyRoute.ParseProxyServer("socks=127.0.0.1:7891", api) is null, "SOCKS is not usable");
        Assert(SystemProxyRoute.ParseProxyServer("::1", api) is null, "bare IPv6 without a port");

        // The proxy override list: "*", a host or domain, and the intranet marker.
        Assert(SystemProxyRoute.IsBypassed("*", api), "wildcard override");
        Assert(SystemProxyRoute.IsBypassed("github.com", api), "domain override matches the apex");
        Assert(SystemProxyRoute.IsBypassed("*.github.com", api), "wildcard domain override");
        Assert(SystemProxyRoute.IsBypassed(".github.com", api), "dotted domain override");
        Assert(!SystemProxyRoute.IsBypassed("example.com", api), "unrelated override");
        Assert(!SystemProxyRoute.IsBypassed(null, api), "no override list");
        Assert(SystemProxyRoute.IsBypassed("<local>", new Uri("http://intranet/")), "<local> covers intranet names");
        Assert(!SystemProxyRoute.IsBypassed("<local>", api), "<local> leaves public names alone");

        // Only a request that reached no server sends the update down the direct route again.
        Assert(SystemProxyRoute.IsConnectionFailure(new HttpRequestException("refused"), CancellationToken.None),
            "connection failure");
        Assert(SystemProxyRoute.IsConnectionFailure(new OperationCanceledException(), CancellationToken.None),
            "proxy attempt timed out");
        Assert(!SystemProxyRoute.IsConnectionFailure(new HttpRequestException("refused"), new CancellationToken(true)),
            "the caller cancelled");
        Assert(!SystemProxyRoute.IsConnectionFailure(new InvalidDataException("jsonp"), CancellationToken.None),
            "unrelated failure");
    }

    private static void VerifyRateLimit()
    {
        Assert(ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.Forbidden, "0"),
            "primary limit answers 403 with no quota left");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.Forbidden, "42"),
            "403 with quota left is not the rate limit");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.Forbidden, null),
            "403 without the header is not the rate limit");
        Assert(ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.TooManyRequests, null),
            "secondary limit answers 429");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.BadGateway, null),
            "a proxy 502 stays a plain failure");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.OK, "0"),
            "a successful answer is never a limit");
    }

    private static void VerifyOfflineRevocation()
    {
        // WinTrust offline revocation classification (never accepts CERT_E_REVOKED).
        Assert(WinTrust.IsOfflineRevocationStatus(0x800B010E), "CERT_E_REVOCATION_FAILURE is offline status");
        Assert(WinTrust.IsOfflineRevocationStatus(0x80092013), "CRYPT_E_REVOCATION_OFFLINE is offline status");
        Assert(!WinTrust.IsOfflineRevocationStatus(0x800B010C), "CERT_E_REVOKED must not be treated as offline");
        Assert(!WinTrust.IsOfflineRevocationStatus(0x800B0100), "TRUST_E_NOSIGNATURE must not be treated as offline");
    }

    private static void VerifyReleaseAssets()
    {
        const string hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string tag = "v2.24.0";
        const string asset = "HonorMagicBookHelper.exe";
        const string releases = "https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/download";
        static bool Valid(string version = tag, string urlVersion = tag, int size = 1024 * 1024, string? digest = hash)
            => ApplicationUpdateService.IsValidReleaseAsset(version, asset, $"{releases}/{urlVersion}/{asset}", size, digest);

        Assert(Valid(), "exact release asset URL with valid size and hash");
        Assert(!Valid(urlVersion: "v1.0.0"), "mismatched tag URL rejected");
        Assert(!Valid(size: 0), "zero asset size rejected");
        Assert(!Valid(digest: null), "missing sha256 rejected");
        Assert(!Valid("v2.24.0/../evil", "v2.24.0/../evil"), "path traversal tag rejected");
    }

    private static void VerifyUninstallGuards()
    {
        using (var download = MaintenanceGate.TryEnter())
        {
            Assert(download is not null && MaintenanceGate.Busy, "Download owns the process lifetime");
            Assert(MaintenanceGate.TryEnter(cleanup: true) is null, "Cannot uninstall during download");
            Assert(MaintenanceGate.TryEnter() is null, "Cannot update during transfer");
        }
        using (var cleanup = MaintenanceGate.TryEnter(cleanup: true))
        {
            Assert(MaintenanceGate.CleaningUp, "Block commands during elevation");
            Assert(MaintenanceGate.TryEnter() is null, "Cannot start update during cleanup");
        }
        Assert(!MaintenanceGate.Busy, "Declined cleanup releases ownership");

        // uninstall cleanup refuses when any in-flight work is active.
        Assert(!UninstallService.HasInFlightWork(false, false, false), "SV: idle allows uninstall");
        Assert(UninstallService.HasInFlightWork(true, false, false), "pending command blocks uninstall");
        Assert(UninstallService.HasInFlightWork(false, true, false), "applying update blocks uninstall");
        Assert(UninstallService.HasInFlightWork(false, false, true), "active transfer blocks uninstall");
    }

    private static void VerifyRestoreCandidates()
    {
        // restore candidate discovery runs before deleting backups.
        var target = @"C:\Apps\Honor.exe";
        var defOld = @"C:\Apps\Honor.exe.3.1.0.old";
        var uniqOld = @"C:\Apps\Honor.exe.3.1.0-abc.old";
        AssertEqual(ApplicationUpdateService.FindRestoreCandidate(target, defOld, p => p == target || p == defOld, _ => [defOld]),
            (string?)null, "existing target needs no restore");
        AssertEqual(ApplicationUpdateService.FindRestoreCandidate(target, defOld, p => p == defOld, _ => [uniqOld]),
            defOld, "missing target prefers default .old");
        AssertEqual(ApplicationUpdateService.FindRestoreCandidate(target, defOld, p => p == uniqOld, _ => [uniqOld]),
            uniqOld, "missing target falls back to unique .old");

        var deletedPaths = new List<string>();
        var keptOnMissing = ApplicationUpdateService.SelectBackupPath(
            target, "3.1.0", "ff", targetExists: false,
            tryDelete: p => { deletedPaths.Add(p); return true; },
            exists: p => p == defOld);
        AssertEqual(deletedPaths.Count, 0, "missing target must never delete default backup");
        AssertEqual(keptOnMissing, @"C:\Apps\Honor.exe.3.1.0-ff.old", "missing target picks unique backup name");

        var chosenNormal = ApplicationUpdateService.SelectBackupPath(
            target, "3.1.0", "ff", targetExists: true,
            tryDelete: p => { deletedPaths.Add(p); return true; },
            exists: _ => false);
        AssertEqual(deletedPaths.Count, 1, "existing target cleans old default backup");
        AssertEqual(chosenNormal, defOld, "existing target reuses default backup name");

        var chosenLocked = ApplicationUpdateService.SelectBackupPath(
            target, "3.1.0", "ff", targetExists: true,
            tryDelete: _ => false,
            exists: p => p == defOld);
        AssertEqual(chosenLocked, @"C:\Apps\Honor.exe.3.1.0-ff.old", "locked default backup picks unique name");
    }

    private static void VerifyRedirectBypass()
    {
        // SystemProxyRoute evaluates bypass rules per redirect hop.
        var route = new SystemProxyRoute(new Uri("http://127.0.0.1:7890"), "github.com");
        Assert(route.IsBypassed(new Uri("https://github.com/releases")), "first hop bypassed");
        Assert(!route.IsBypassed(new Uri("https://release-assets.githubusercontent.com/asset")), "redirected asset hop NOT bypassed");
        AssertEqual(route.GetProxy(new Uri("https://release-assets.githubusercontent.com/asset")),
            new Uri("http://127.0.0.1:7890"), "redirected hop gets proxy");
    }
}
