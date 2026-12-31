namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyProxyRoute()
    {
        var api = new Uri("https://api.github.com/repos/rd-zzzz/Honor-MagicBook-Helper/releases/latest");
        var plain = new Uri("http://example.com/file");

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
}
