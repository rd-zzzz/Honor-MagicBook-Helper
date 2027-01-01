using System.Net;
using System.Text.Json;
using Catalog = HonorMagicBookHelper.DriverUpdateService;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private sealed class SerialSite(HttpStatusCode status, string json, bool mismatched = false) : HttpMessageHandler
    {
        internal int Posts;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            const string sample = "ABC123456789";
            var uri = request.RequestUri!;
            Assert(!uri.ToString().Contains(sample), "Serial is never sent in a URL");
            if (request.Method == HttpMethod.Get)
                return new(HttpStatusCode.OK) { Content = new StringContent("""
                    callback({"responseCode":"200","responseData":{"sessionId":"test","picUrl":"https://selfservice-cn.hihonor.com/ccpc/queryPictureOrSoundVerifyCode/1000?sessionId=test"}})
                    """.Replace("?sessionId=test", mismatched ? "?sessionId=other" : "?sessionId=test")) };
            Posts++;
            Assert(request.Method == HttpMethod.Post && uri.Host == "selfservice-cn.honor.com", "Fixed SN endpoint");
            using var data = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(token));
            Assert(data.RootElement.GetProperty("sn").GetString() == sample &&
                data.RootElement.GetProperty("verifyCode").GetString() == "demo", "Confirmed request");
            return new(status) { Content = new StringContent(json) };
        }
    }

    private static void VerifySerialSummary()
    {
        var partial = new DriverCheckResult([], [], new Dictionary<int, string>(), IsComplete: false,
            SupportStatus: DriverSupportStatus.Incomplete, SerialMatched: true, DownloadCheckIncomplete: true);
        string Summary(DriverCheckResult result, int count = 0) =>
            DriverManagerForm.ScanSummary(result, Catalog.ClassifyUiStatus(result, true), count);
        var actual = Summary(partial);
        Assert(actual.StartsWith(L.T("Модель подтверждена по номеру", "Serial match confirmed", "精确匹配成功"))
            && actual.Contains("0") && actual.Contains(L.T("ссылок", "download links", "下载链接")),
            "Serial confirmation survives incomplete link checks");
        Assert(Summary(partial with { SerialMatched = false }).StartsWith(L.T("Обычная проверка", "Standard check", "普通检查")),
            "An anonymous refresh showing the same catalog never inherits serial confirmation");
        Assert(Summary(partial, 3).Contains("3"), "Partial scans still count updates");
        Assert(!Summary(partial with { DownloadCheckIncomplete = false }).Contains(L.T("ссылок", "download links", "下载链接")),
            "Do not infer link failures from missing version data");
        Assert(Summary(partial with { BiosBlocked = true }).Contains("BIOS"), "Preserve firmware warning");
        Assert(Summary(partial with { DownloadCheckIncomplete = false, IsComplete = true,
            SupportStatus = DriverSupportStatus.Matched }).Contains(L.T("Нет обновлений", "No updates", "暂无更新")),
            "Only a complete scan can claim no updates");
    }

    private static void VerifySerialCatalog()
    {
        const string ok = """{"responseCode":"200","responseData":{"productList":[{"productId":"SPCG00017319"}]}}""";
        const string serial = "ABC123456789";
        foreach (var invalid in new[] { "", "—", "Default string", "0000000000", "1234567890", "System Serial Number" })
            Assert(!Catalog.CanMatchSerial(invalid), "Do not offer a placeholder");
        void Check(HttpStatusCode code, string json, string? expected, Catalog.SerialFailure? reason = null)
        {
            var site = new SerialSite(code, json);
            using var session = new Catalog.SerialChallenge(site);
            session.LoadAsync(default).GetAwaiter().GetResult();
            Assert(site.Posts == 0, "Opening and cancelling the dialog does not post");
            var actual = session.SubmitAsync(serial, "demo", default).GetAwaiter().GetResult();
            Assert(reason is null || session.Failure == reason, "Report the actual rejection reason");
            Assert(actual == expected, "Only one valid family can be selected");
            Assert(session.SubmitAsync(serial, "demo", default).GetAwaiter().GetResult() is null
                && site.Posts == 1, "Confirmation consumed even on failure");
        }
        using (var cancelled = new Catalog.SerialChallenge(new SerialSite(HttpStatusCode.OK, ok)))
        {
            cancelled.LoadAsync(default).GetAwaiter().GetResult();
            try
            {
                cancelled.SubmitAsync(serial, "demo", new CancellationToken(true)).GetAwaiter().GetResult();
                throw new InvalidOperationException("Cancelled request was not stopped");
            }
            catch (OperationCanceledException) { }
        }
        var mismatch = new SerialSite(HttpStatusCode.OK, ok, mismatched: true);
        using (var challenge = new Catalog.SerialChallenge(mismatch))
        {
            try
            {
                challenge.LoadAsync(default).GetAwaiter().GetResult();
                throw new InvalidOperationException("Mismatched picture session accepted");
            }
            catch (InvalidDataException) { }
            Assert(challenge.SubmitAsync(serial, "demo", default).GetAwaiter().GetResult() is null && mismatch.Posts == 0,
                "No submission without a valid picture session");
        }
        Check(HttpStatusCode.OK, ok, "SPCG00017319");
        Check(HttpStatusCode.TemporaryRedirect, ok, null, Catalog.SerialFailure.Rejected);
        Check(HttpStatusCode.OK, """{"responseCode":"500","responseDesc":"Check verifyCode failed"}""", null, Catalog.SerialFailure.Verification);
        Check(HttpStatusCode.OK, """{"responseCode":200,"responseData":{"productList":[]}}""", null, Catalog.SerialFailure.NoProduct);
        Check(HttpStatusCode.OK, """{"responseCode":"200","responseData":{"productList":[{"productId":"SPCG00017319"},{"productId":"SPCG00017319"}]}}""", "SPCG00017319");
        Check(HttpStatusCode.OK, "bad JSON", null, Catalog.SerialFailure.InvalidResponse);
        Check(HttpStatusCode.OK, """{"responseCode":"500"}""", null);
        Check(HttpStatusCode.OK, ok.Replace("SPCG00017319", serial), null);
        Check(HttpStatusCode.OK, ok.Replace("}]", "},{\"productId\":\"SPCG00012345\"}]"), null);
        var machine = new Catalog.MachineIdentity("ZQC-P", "C233", "Intel Core Ultra X7 358H", 32, ["ZQC-P"]);
        Assert(Catalog.MatchFamily([new("different", "ZQC-P")], machine) is null, "No shortcut across families");
        Assert(Catalog.MatchFamily([new("OFFE00461151", "MagicBook Pro 14 (ZQC-P)")], machine)?.Board == "ZQC-P",
            "Verified mapping must appear in the returned family");
    }
}
