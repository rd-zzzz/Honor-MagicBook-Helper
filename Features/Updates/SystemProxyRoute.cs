using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Which route the self-update traffic takes: the proxy the user configured in Windows, or a
/// direct connection.
///
/// The driver catalog keeps <c>UseProxy = false</c>: the HONOR hosts answer without a proxy,
/// and a proxy client that died leaves a <c>127.0.0.1:port</c> in the settings that would hang
/// every request. GitHub is the opposite problem - it is unreachable from mainland China
/// without a tunnel, and the common tunnel mode is the Windows system proxy rather than a
/// routing VPN. So the update path reads what Windows is configured with and uses it, and
/// drops back to a direct connection when that proxy cannot carry the request.
///
/// Only the decisions live here - no HTTP client, no sockets beyond one loopback probe - so
/// <c>verify.ps1</c> can exercise them without a network.
/// </summary>
internal sealed class SystemProxyRoute : IWebProxy
{
    internal const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    private readonly Uri _proxy;
    private readonly string? _overrides;

    internal SystemProxyRoute(Uri proxy, string? overrides)
    {
        _proxy = proxy;
        _overrides = overrides;
    }

    public ICredentials? Credentials { get; set; }
    internal Uri Proxy => _proxy;
    internal string? Overrides => _overrides;

    public Uri? GetProxy(Uri destination) => IsBypassed(destination) ? destination : _proxy;

    public bool IsBypassed(Uri host) => IsBypassed(_overrides, host);

    /// <summary>The proxy settings for all hops, or null when the system proxy is disabled/PAC/SOCKS.</summary>
    internal static SystemProxyRoute? ReadSettings(Uri sampleTarget)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey);
            if (key is null)
                return null;

            // A PAC script is out of reach for a plain WebProxy: the file would have to be
            // fetched and evaluated, and guessing its answer would be worse than not using it.
            if (key.GetValue("AutoConfigURL") is string pac && !string.IsNullOrWhiteSpace(pac))
            {
                AppLog.Info($"The system proxy is a PAC script ({pac}); update requests connect directly");
                return null;
            }

            if (key.GetValue("ProxyEnable") is not { } enabled || !IsEnabledValue(enabled))
                return null;

            var proxy = ParseProxyServer(key.GetValue("ProxyServer") as string, sampleTarget);
            if (proxy is null)
                return null;

            return new SystemProxyRoute(proxy, key.GetValue("ProxyOverride") as string);
        }
        catch (Exception exception)
        {
            // A locked-down registry is not a reason to fail the check: connect directly.
            AppLog.Info($"Could not read the system proxy settings: {exception.Message}");
            return null;
        }
    }

    /// <summary>The proxy to use for this target, or null when the request should go direct.</summary>
    internal static Uri? Read(Uri target)
    {
        var settings = ReadSettings(target);
        return settings is null || settings.IsBypassed(target) ? null : settings.Proxy;
    }

    /// <summary>
    /// The WinINET "ProxyServer" value in its usual forms: "host:port", a scheme-prefixed
    /// address, or the "http=...;https=..." per-protocol list. HTTPS goes through the HTTP
    /// proxy as a tunnel, so the https entry wins and the http entry stands in for it.
    /// </summary>
    internal static Uri? ParseProxyServer(string? server, Uri target)
    {
        if (string.IsNullOrWhiteSpace(server))
            return null;

        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in server.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0)
            {
                entries["http"] = part;
                entries["https"] = part;
                continue;
            }

            entries[part[..separator].Trim()] = part[(separator + 1)..].Trim();
        }

        var address = target.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? entries.GetValueOrDefault("https") ?? entries.GetValueOrDefault("http")
            : entries.GetValueOrDefault("http") ?? entries.GetValueOrDefault("https");
        return NormalizeProxyAddress(address);
    }

    /// <summary>
    /// True when Windows is told to skip the proxy for the target: "*", a host or domain
    /// pattern ("github.com", "*.github.com", ".github.com"), or "&lt;local&gt;" for intranet
    /// names.
    /// </summary>
    internal static bool IsBypassed(string? overrides, Uri target)
    {
        if (string.IsNullOrWhiteSpace(overrides))
            return false;

        var host = target.Host;
        foreach (var part in overrides.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part == "*")
                return true;

            if (part.Equals("<local>", StringComparison.OrdinalIgnoreCase))
            {
                if (!host.Contains('.', StringComparison.Ordinal) || IsLoopbackHost(host))
                    return true;
                continue;
            }

            var pattern = part.TrimStart('*').TrimStart('.');
            if (pattern.Length == 0)
                continue;

            if (host.Equals(pattern, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + pattern, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    internal static bool IsLoopbackHost(string host)
        => host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host is "127.0.0.1" or "::1" or "[::1]";

    /// <summary>
    /// Whether anything listens on a loopback proxy. A proxy client that died leaves its port
    /// in the settings; without this probe every request would wait out its deadline before
    /// falling back. Remote proxies are not probed - that would add a connection attempt to
    /// every request for a case the fallback already covers.
    /// </summary>
    internal static async Task<bool> IsListeningAsync(Uri proxy, TimeSpan timeout)
    {
        if (!IsLoopbackHost(proxy.Host))
            return true;

        try
        {
            using var client = new TcpClient();
            using var deadline = new CancellationTokenSource(timeout);
            await client.ConnectAsync(proxy.DnsSafeHost, proxy.Port, deadline.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The attempt reached no server: the proxy refused, black-holed, or rejected the tunnel.
    /// HTTP status codes never arrive here - a 403 or a 502 is an answer, and repeating it
    /// directly would only spend the request twice.
    /// </summary>
    internal static bool IsConnectionFailure(Exception exception, CancellationToken cancellationToken)
        => !cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or OperationCanceledException;

    /// <summary>The registry keeps ProxyEnable as a DWORD, but hand-edited copies use strings.</summary>
    private static bool IsEnabledValue(object value)
        => value switch
        {
            int number => number != 0,
            long number => number != 0,
            string text => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                && number != 0,
            _ => false
        };

    private static Uri? NormalizeProxyAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;

        var text = address.Trim();
        if (text.StartsWith("socks", StringComparison.OrdinalIgnoreCase))
        {
            // WebProxy only speaks HTTP CONNECT; a SOCKS-only setup has to stay direct.
            AppLog.Info($"The system proxy {text} is a SOCKS server; update requests connect directly");
            return null;
        }

        var scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
            text = text[(scheme + 3)..];
        text = text.TrimEnd('/');
        if (text.Length == 0)
            return null;

        if (!HasPort(text))
        {
            if (text.Count(character => character == ':') > 0 && !text.StartsWith('['))
                return null;
            text += ":80";
        }

        return Uri.TryCreate("http://" + text, UriKind.Absolute, out var uri)
            && !string.IsNullOrEmpty(uri.Host)
            && uri.Port > 0
            ? uri
            : null;
    }

    private static bool HasPort(string text)
    {
        var colon = text.LastIndexOf(':');
        if (colon < 0)
            return false;
        // "[::1]:7890" ends its literal with ']'; a bare "::1" has no port at all.
        if (text[..colon].EndsWith(']') || text.Count(character => character == ':') == 1)
            return int.TryParse(text[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
        return false;
    }
}
