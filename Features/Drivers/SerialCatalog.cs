using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HonorMagicBookHelper;

internal sealed partial class DriverUpdateService
{
    internal static bool CanMatchSerial(string serial)
        => serial.Length is >= 8 and <= 32 && serial.All(char.IsAsciiLetterOrDigit)
            && serial.Any(char.IsAsciiDigit) && serial.Distinct().Count() > 2
            && serial is not ("12345678" or "123456789" or "1234567890" or "0123456789");

    internal enum SerialFailure { None, Verification, Rejected, NoProduct, MultipleFamilies, InvalidProduct, InvalidResponse }

    // Keep the serial out of URLs, shared clients, redirects, retries and scan caches.
    internal sealed class SerialChallenge : IDisposable
    {
        private readonly HttpClient _client;
        private string? _session;
        internal SerialFailure Failure { get; private set; }
        internal int HttpStatus { get; private set; }
        internal byte[] Picture { get; private set; } = [];

        internal SerialChallenge(HttpMessageHandler? handler = null)
        {
            _client = new HttpClient(handler ?? new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseProxy = false, UseCookies = true,
                // HONOR sets a session cookie while issuing the challenge. Never share it across clicks.
                CookieContainer = new CookieContainer(),
                ConnectTimeout = TimeSpan.FromSeconds(8),
                PooledConnectionLifetime = TimeSpan.Zero,
                AutomaticDecompression = DecompressionMethods.All
            })
            {
                Timeout = TimeSpan.FromSeconds(15),
                MaxResponseContentBufferSize = 512 * 1024
            };
        }

        internal async Task LoadAsync(CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            token = timeout.Token;
            var url = CnEndpoint.ApiUrl + "/ccpc/queryPicVerifyCode/1000?areaCode=CN&langCode=zh-cn&jsonp=callback&_="
                + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var text = await _client.GetStringAsync(url, token);
            var end = text.LastIndexOf(')');
            if (!text.StartsWith("callback(", StringComparison.Ordinal) || end <= 9)
                throw new InvalidDataException();
            using var json = JsonDocument.Parse(text[9..end]);
            var data = json.RootElement.GetProperty("responseData");
            var session = Text(data, "sessionId");
            if (string.IsNullOrWhiteSpace(session) || !Uri.TryCreate(Text(data, "picUrl"), UriKind.Absolute, out var image)
                || image.Scheme != "https" || !image.IsDefaultPort || image.UserInfo.Length != 0
                || image.Host is not ("selfservice-cn.hihonor.com" or "selfservice-cn.honor.com")
                || !image.AbsolutePath.EndsWith("/ccpc/queryPictureOrSoundVerifyCode/1000", StringComparison.Ordinal))
                throw new InvalidDataException();
            if (!image.Query.Split(['?', '&']).Any(part => part == "sessionId=" + Uri.EscapeDataString(session)))
                throw new InvalidDataException();
            Picture = await _client.GetByteArrayAsync(image.AbsoluteUri + "&" + Random.Shared.Next(), token);
            _session = session;
        }

        internal async Task<string?> SubmitAsync(string serial, string answer, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var session = Interlocked.Exchange(ref _session, null);
            if (session is null || !CanMatchSerial(serial) || string.IsNullOrWhiteSpace(answer))
                return null;
            using var request = new HttpRequestMessage(HttpMethod.Post, CnEndpoint.ApiUrl + "/ccpc/queryNewCommodityListBySn/1000")
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = JsonContent.Create(new
                {
                    sn = serial, verifyCode = answer, sessionId = session, productLevel = "lv4",
                    channelCode = "MYHONORWEB", countryCode = "CN", country = "CN",
                    language = "zh-cn", langCode = "zh-cn", siteCode = CnEndpoint.SiteCode
                })
            };
            await request.Content.LoadIntoBufferAsync();
            using var response = await _client.SendAsync(request, token);
            HttpStatus = (int)response.StatusCode;
            Failure = SerialFailure.Rejected;
            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            Failure = SerialFailure.InvalidResponse;
            try
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return null;
                if (Text(root, "responseCode") != "200")
                {
                    Failure = Text(root, "responseDesc") == "Check verifyCode failed"
                        ? SerialFailure.Verification : SerialFailure.Rejected;
                    return null;
                }
                if (!root.TryGetProperty("responseData", out var data) || data.ValueKind != JsonValueKind.Object
                    || !data.TryGetProperty("productList", out var products) || products.ValueKind != JsonValueKind.Array)
                    return null;
                Failure = SerialFailure.NoProduct;
                string? family = null;
                foreach (var item in products.EnumerateArray())
                {
                    var id = item.ValueKind == JsonValueKind.Object ? Text(item, "productId") : null;
                    if (id is null || !Regex.IsMatch(id, @"\ASPCG[0-9]{6,12}\z") || id.Contains(serial, StringComparison.OrdinalIgnoreCase))
                    {
                        Failure = SerialFailure.InvalidProduct;
                        return null;
                    }
                    if (family is not null && family != id)
                    {
                        Failure = SerialFailure.MultipleFamilies;
                        return null;
                    }
                    family = id;
                }
                if (family is not null)
                    Failure = SerialFailure.None;
                return family;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public void Dispose() => _client.Dispose();
    }

    // The website makes a second SN request for the SKU. Resolve the family anonymously instead.
    internal static async Task<CatalogMatch?> ResolveFamilyAsync(string productId, CancellationToken token)
    {
        using var doc = await ReadFamilyAsync(productId, token);
        return TryProductList(doc.RootElement, out var products)
            ? MatchFamily(ReadProducts(products), ReadMachineIdentity()) : null;
    }

    // Retry only the public catalog GET. No session, answer or serial enters this method.
    private static async Task<JsonDocument> ReadFamilyAsync(string productId, CancellationToken token)
    {
        var query = new Dictionary<string, string> { ["productLevel"] = "lv5", ["productId"] = productId };
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                return await GetSupportJsonAsync(CnEndpoint, "/ccpc/queryNewCommodityList/1000", query, timeout.Token);
            }
            catch (Exception error) when (attempt == 0 && !token.IsCancellationRequested &&
                (error is OperationCanceledException || error is HttpRequestException { StatusCode: null }))
            {
                AppLog.Info("Retrying anonymous HONOR family lookup after a connection failure");
            }
        }
    }

    internal static CatalogMatch? MatchFamily(IReadOnlyList<SupportProduct> products, MachineIdentity machine)
    {
        var diagnosis = EvaluateSupportMatch(products, machine);
        if (diagnosis.Ambiguous || diagnosis.Offerings.Count != 1 ||
            !products.Any(p => p.OfferingCode == diagnosis.Offerings[0]))
            return null;
        var match = DescribeCatalogMatch(machine, products, diagnosis);
        return match.BiosReason is null ? match : null;
    }
}
