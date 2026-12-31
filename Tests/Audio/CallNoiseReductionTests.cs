using Downlink = HonorMagicBookHelper.CallNoiseReductionController;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyRpcRequests()
    {
        // Request builders match SenaryInterface.dll wire schema.
        var checkReq = Downlink.BuildCheckDeviceSupportRequest("{ep-1}");
        Assert(checkReq.Contains("\"request\":\"CheckDeviceSupport\"", StringComparison.Ordinal)
               && checkReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "CheckDeviceSupport request shape");

        var globalReq = Downlink.BuildGetGlobalFunctionsRequest();
        Assert(globalReq.Contains("\"request\":\"GetFunctions\"", StringComparison.Ordinal),
            "GetFunctions request shape");

        var typeReq = Downlink.BuildGetDeviceTypeRequest("{ep-1}");
        Assert(typeReq.Contains("\"request\":\"GetDeviceType\"", StringComparison.Ordinal)
               && typeReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "GetDeviceType request shape");

        var getReq = Downlink.BuildGetDownlinkModeRequest("{ep-1}");
        Assert(getReq.Contains("\"request\":\"GetMode\"", StringComparison.Ordinal)
               && getReq.Contains("\"link\":\"app_downlink\"", StringComparison.Ordinal)
               && getReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "GetMode app_downlink request shape");

        var setOnReq = Downlink.BuildSetDownlinkModeRequest("{ep-1}", true);
        Assert(setOnReq.Contains("\"request\":\"SetMode\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"link\":\"downlink\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"mode\":\"enable\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"CALLER\":\"SDK\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "SetMode downlink enable request shape");

        var setOffReq = Downlink.BuildSetDownlinkModeRequest("{ep-1}", false);
        Assert(setOffReq.Contains("\"mode\":\"disable\"", StringComparison.Ordinal),
            "SetMode downlink disable request shape");
    }

    private static void VerifyDeviceCapabilities()
    {
        // CheckDeviceSupport strictly requires JSON boolean Content.is_supported.
        Assert(Downlink.TryParseDeviceSupported("{\"Content\":{\"is_supported\":true}}", out var supTrue) && supTrue,
            "is_supported=true parses true");
        Assert(Downlink.TryParseDeviceSupported("{\"Content\":{\"is_supported\":false}}", out var supFalse) && !supFalse,
            "is_supported=false parses false");
        Assert(!Downlink.TryParseDeviceSupported("{\"Content\":{\"is_supported\":1}}", out _),
            "numeric is_supported rejected (matches nlohmann boolean check)");
        Assert(!Downlink.TryParseDeviceSupported("{\"Content\":{\"is_supported\":\"true\"}}", out _),
            "string is_supported rejected");
        Assert(!Downlink.TryParseDeviceSupported("{\"Content\":{}}", out _), "missing is_supported rejected");
        Assert(!Downlink.TryParseDeviceSupported("not-json", out _), "malformed CheckDeviceSupport JSON rejected");

        // Downlink function list distinguishes explicit absence from missing/empty fallback cases.
        AssertEqual(Downlink.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"uplink\",\"downlink\"]}}"),
            DownlinkSupportQuery.ContainsDownlink, "supported_functions containing downlink");
        AssertEqual(Downlink.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"DOWNLINK\"]}}"),
            DownlinkSupportQuery.ContainsDownlink, "supported_functions downlink case-insensitive");
        AssertEqual(Downlink.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"uplink\"]}}"),
            DownlinkSupportQuery.ExplicitlyAbsent, "non-empty supported_functions without downlink is explicitly absent");
        AssertEqual(Downlink.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[]}}"),
            DownlinkSupportQuery.MissingOrEmpty, "empty supported_functions allows conditional fallback");
        AssertEqual(Downlink.ParseSupportsDownlink("{\"Content\":{}}"),
            DownlinkSupportQuery.MissingOrEmpty, "missing supported_functions allows conditional fallback");
        AssertEqual(Downlink.ParseSupportsDownlink("bad"),
            DownlinkSupportQuery.MissingOrEmpty, "invalid JSON yields MissingOrEmpty");
        Assert(!Downlink.TryParseSupportsDownlink("bad", out _), "TryParseSupportsDownlink rejects malformed JSON");
        Assert(!Downlink.TryParseSupportsDownlink("   ", out _), "TryParseSupportsDownlink rejects blank payload");
        Assert(Downlink.TryParseSupportsDownlink("{\"Content\":{\"supported_functions\":[]}}", out var emptyDl)
               && emptyDl == DownlinkSupportQuery.MissingOrEmpty,
            "TryParseSupportsDownlink accepts valid empty list");
        Assert(Downlink.TryParseSupportsDownlink("{\"Content\":{}}", out var missingDl)
               && missingDl == DownlinkSupportQuery.MissingOrEmpty,
            "TryParseSupportsDownlink accepts valid missing supported_functions");

        // Connection type parsing and conditional global fallback guard.
        AssertEqual(Downlink.TryParseConnectionType("{\"Content\":{\"connection_type\":\"3.5mm\"}}"),
            "3.5mm", "connection_type 3.5mm parsed");
        Assert(Downlink.TryParseConnectionType("{\"Content\":{\"connection_type\":2}}") is null,
            "non-string connection_type rejected");
        Assert(Downlink.TryParseConnectionTypePayload("{\"Content\":{}}", out var absentType) && absentType is null,
            "missing connection_type parses as valid null");
        Assert(Downlink.TryParseConnectionTypePayload("{\"Content\":{\"connection_type\":null}}", out var nullFieldType) && nullFieldType is null,
            "explicit null connection_type parses as valid null");
        Assert(!Downlink.TryParseConnectionTypePayload("{\"Content\":{\"connection_type\":2}}", out _),
            "non-string connection_type payload rejected");
        Assert(!Downlink.TryParseConnectionTypePayload("{\"Content\":[]}", out _),
            "non-object Content rejected for connection_type");
    }

    private static void VerifyMalformedJson()
    {
        // Non-object valid JSON roots (null, [], 42, "str") must return false instead of throwing InvalidOperationException.
        foreach (var nonObjectJson in new[] { "null", "[]", "42", "\"text\"", "true" })
        {
            Assert(!Downlink.TryParseDeviceSupported(nonObjectJson, out _),
                $"CheckDeviceSupport rejects non-object JSON root {nonObjectJson}");
            Assert(!Downlink.TryParseSupportsDownlink(nonObjectJson, out _),
                $"TryParseSupportsDownlink rejects non-object JSON root {nonObjectJson}");
            Assert(!Downlink.TryParseConnectionTypePayload(nonObjectJson, out _),
                $"TryParseConnectionTypePayload rejects non-object JSON root {nonObjectJson}");
            Assert(Downlink.TryParseConnectionType(nonObjectJson) is null,
                $"TryParseConnectionType returns null for non-object JSON root {nonObjectJson}");
            Assert(!Downlink.TryParseDownlinkEnabled(nonObjectJson, out _),
                $"TryParseDownlinkEnabled rejects non-object JSON root {nonObjectJson}");
        }
        Assert(Downlink.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, null),
            "fallback allowed when empty and type absent");
        Assert(Downlink.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "unknown"),
            "fallback allowed when empty and type unknown");
        Assert(Downlink.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "3.5mm"),
            "fallback allowed when empty and type 3.5mm");
        Assert(!Downlink.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "bluetooth"),
            "fallback blocked for bluetooth endpoint");
        Assert(!Downlink.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "usb"),
            "fallback blocked for usb endpoint");
        Assert(!Downlink.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.ExplicitlyAbsent, "3.5mm"),
            "fallback blocked when endpoint explicitly omits downlink");
        Assert(!Downlink.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.ContainsDownlink, null),
            "fallback unnecessary when downlink already present");
    }

    private static void VerifySupportProbes()
    {
        // ResolveSenaryDownlinkSupport handles legacy GetFunctionsByEndpoint RPC failures
        // identically to empty endpoint lists without exposing USB/Bluetooth to global fallback.
        const DownlinkSupportQuery present = DownlinkSupportQuery.ContainsDownlink;
        const DownlinkSupportQuery absent = DownlinkSupportQuery.ExplicitlyAbsent;
        const DownlinkSupportQuery missing = DownlinkSupportQuery.MissingOrEmpty;
        static void Check(string? endpoint, string? device, DownlinkSupportQuery global,
            DownlinkSupportQuery expectedQuery, bool expected, int typeCalls, int globalCalls)
        {
            int types = 0, globals = 0;
            var supported = Downlink.ResolveSenaryDownlinkSupport(
                endpoint != null, endpoint, () => { types++; return device; },
                () => { globals++; return global; }, out var query);
            AssertEqual((query, supported, types, globals), (expectedQuery, expected, typeCalls, globalCalls),
                $"endpoint={endpoint}, device={device}, global={global}");
        }

        Check(null, "3.5mm", present, missing, true, 1, 1);
        Check(null, null, present, missing, true, 1, 1);
        Check(null, "unknown", absent, missing, false, 1, 1);
        Check(null, "usb", present, missing, false, 1, 0);
        Check(null, "bluetooth", present, missing, false, 1, 0);
        Check("""{"Content":{"supported_functions":["uplink"]}}""", "3.5mm", present, absent, false, 0, 0);
        Check("""{"Content":{"supported_functions":["uplink","downlink"]}}""", "usb", absent, present, true, 0, 0);
        Check("""{"Content":{"supported_functions":[]}}""", "3.5mm", present, missing, true, 1, 1);
    }

    private static void VerifyDownlinkModes()
    {
        // Downlink mode parser accepts enable plus known disabled/unset legacy driver values,
        // while rejecting uplink mode names and unexpected error strings.
        static void CheckModes(bool? expected, params string[] modes)
        {
            foreach (var mode in modes)
            {
                var json = System.Text.Json.JsonSerializer.Serialize(new { Content = new { mode } });
                var parsed = Downlink.TryParseDownlinkEnabled(json, out var enabled);
                Assert(parsed == expected.HasValue && (!parsed || enabled == expected), $"downlink mode '{mode}'");
            }
        }

        CheckModes(true, "enable", "ENABLE");
        CheckModes(false, "disable", "Disable", "", "   ", "off", "default", "none", "close");
        CheckModes(null, "private", "error");
        Assert(!Downlink.TryParseDownlinkEnabled("{\"Content\":{}}", out _), "missing mode rejected");
        Assert(!Downlink.TryParseDownlinkEnabled("bad", out _), "malformed mode JSON rejected");

        // Multi-endpoint write policies match PC Manager: Realtek fails fast if default fails
        // and treats secondary failures as warnings; Senary succeeds if at least one applied.
        AssertEqual(Downlink.EvaluateRealtekWriteOutcome(defaultFailed: true, appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Failed, "Realtek default failure fails call");
        AssertEqual(Downlink.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Applied, "Realtek secondary failure still returns Applied");
        AssertEqual(Downlink.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 0, failedCount: 1),
            CallNoiseReductionWriteStatus.Failed, "Realtek all secondary failed returns Failed");
        AssertEqual(Downlink.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 0, failedCount: 0),
            CallNoiseReductionWriteStatus.Unsupported, "Realtek no supported endpoints returns Unsupported");
        AssertEqual(Downlink.EvaluateSenaryWriteOutcome(appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Applied, "Senary partial success returns Applied");
        AssertEqual(Downlink.EvaluateSenaryWriteOutcome(appliedCount: 0, failedCount: 2),
            CallNoiseReductionWriteStatus.Failed, "Senary all failed returns Failed");
        AssertEqual(Downlink.EvaluateSenaryWriteOutcome(appliedCount: 0, failedCount: 0),
            CallNoiseReductionWriteStatus.Unsupported, "Senary no supported endpoints returns Unsupported");

        // PC Manager registry mirror only runs for Applied writes when the key already exists.
        Assert(Downlink.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Applied),
            "mirror allowed when PC Manager key exists and write applied");
        Assert(!Downlink.ShouldMirrorPcManagerCallNoiseStatus(false, CallNoiseReductionWriteStatus.Applied),
            "mirror skipped when PC Manager key absent");
        Assert(!Downlink.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Failed),
            "mirror skipped when write failed");
        Assert(!Downlink.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Unsupported),
            "mirror skipped when write unsupported");

        // Device-change hot-plug triggers on active render endpoints and multimedia or
        // communications render default switches.
        Assert(CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}", CoreAudio.DeviceStateActive),
            "active render endpoint triggers call noise sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.1.00000000}.{11111111-1111-1111-1111-111111111111}", CoreAudio.DeviceStateActive),
            "capture endpoint does not trigger call noise sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}", 2),
            "disabled render endpoint does not trigger call noise sync");
        foreach (var role in new[] { CoreAudio.RoleMultimedia, CoreAudio.RoleCommunications, CoreAudio.RoleConsole })
        {
            foreach (var flow in new[] { CoreAudio.DataFlowRender, CoreAudio.DataFlowCapture })
            {
                var expected = flow == CoreAudio.DataFlowRender && role != CoreAudio.RoleConsole;
                AssertEqual(CallNoiseSyncService.ShouldTriggerForDefaultChange(flow, role, "{ep-1}"), expected,
                    $"default endpoint flow={flow}, role={role}");
                Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(flow, role, ""), "empty endpoint id");
            }
        }
    }

    private static void VerifyProbeClassification()
    {
        // CheckDeviceSupport distinguishes explicit false from RPC or JSON parse failures.
        AssertEqual(Downlink.ClassifyCheckDeviceSupport(false, null, 1722, out var checkRpcErr),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport RPC error classifies Failed");
        AssertEqual(checkRpcErr, 1722, "CheckDeviceSupport preserves RPC error status");
        AssertEqual(
            Downlink.ClassifyCheckDeviceSupport(true, "not-json", LocalRpcClient.RpcSuccess, out var checkParseErr),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport malformed JSON classifies Failed");
        AssertEqual(checkParseErr, LocalRpcClient.RpcSuccess, "CheckDeviceSupport parse failure keeps RpcSuccess");
        AssertEqual(
            Downlink.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":1}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport non-boolean field classifies Failed");
        AssertEqual(
            Downlink.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":false}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Unsupported, "CheckDeviceSupport false classifies Unsupported");
        AssertEqual(
            Downlink.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":true}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Supported, "CheckDeviceSupport true classifies Supported");

        // ClassifySenaryDownlinkSupport keeps legacy USB/Bluetooth blocks Unsupported and reports
        // global GetFunctions RPC failures as Failed without conflating them.
        AssertEqual(
            Downlink.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "usb", LocalRpcClient.RpcSuccess),
                () => throw new InvalidOperationException("global must not be called for usb"),
                out _, out var usbStatus),
            SenaryEndpointSupportStatus.Unsupported,
            "failed GetFunctionsByEndpoint with USB stays Unsupported");
        AssertEqual(usbStatus, LocalRpcClient.RpcSuccess, "USB block does not leak endpoint RPC error");
        AssertEqual(
            Downlink.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "bluetooth", LocalRpcClient.RpcSuccess),
                () => throw new InvalidOperationException("global must not be called for bluetooth"),
                out _, out var btStatus),
            SenaryEndpointSupportStatus.Unsupported,
            "failed GetFunctionsByEndpoint with Bluetooth stays Unsupported");
        AssertEqual(btStatus, LocalRpcClient.RpcSuccess, "Bluetooth block does not leak endpoint RPC error");
        AssertEqual(
            Downlink.ClassifySenaryDownlinkSupport(
                false, null,
                () => (false, null, 1726),
                () => throw new InvalidOperationException("global must not be called when GetDeviceType fails"),
                out _, out var typeFailStatus),
            SenaryEndpointSupportStatus.Failed,
            "failed GetDeviceType classifies Failed without falling back to global");
        AssertEqual(typeFailStatus, 1726, "GetDeviceType failure preserves RPC status");
        AssertEqual(
            Downlink.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "3.5mm", LocalRpcClient.RpcSuccess),
                () => (false, DownlinkSupportQuery.MissingOrEmpty, 1722),
                out _, out var globalFailStatus),
            SenaryEndpointSupportStatus.Failed,
            "failed global GetFunctions classifies Failed");
        AssertEqual(globalFailStatus, 1722, "global GetFunctions failure preserves RPC status");
        AssertEqual(
            Downlink.ClassifySenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[]}}",
                () => (true, "3.5mm", LocalRpcClient.RpcSuccess),
                () => (true, DownlinkSupportQuery.ContainsDownlink, LocalRpcClient.RpcSuccess),
                out _, out _),
            SenaryEndpointSupportStatus.Supported,
            "empty endpoint list with 3.5mm and global downlink classifies Supported");
    }

    private static void VerifyReadSharing()
    {
        // SingleFlightBoolReader shares an in-flight read with tray menu clicks instead of
        // returning null prematurely, while ReadOrCached stays non-blocking during ReadSharedAsync.
        var reader = new Downlink.SingleFlightBoolReader();
        var started = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        var readCalls = 0;
        var bgRead = Task.Run(() => reader.ReadOrCached(() =>
        {
            Interlocked.Increment(ref readCalls);
            started.Set();
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "single-flight release timed out");
            return true;
        }, () => null));
        Assert(started.Wait(TimeSpan.FromSeconds(5)), "first read did not start");
        var sharedTask = reader.ReadSharedAsync(() =>
        {
            Interlocked.Increment(ref readCalls);
            return false;
        });
        release.Set();
        AssertEqual(bgRead.GetAwaiter().GetResult(), (bool?)true, "owner read returns live state");
        AssertEqual(sharedTask.GetAwaiter().GetResult(), (bool?)true, "shared read awaits owner live state");
        AssertEqual(readCalls, 1, "shared read does not invoke duplicate backend read");

        started.Reset();
        release.Reset();
        var sharedSecond = reader.ReadSharedAsync(() =>
        {
            Interlocked.Increment(ref readCalls);
            started.Set();
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "second release timed out");
            return false;
        });
        Assert(started.Wait(TimeSpan.FromSeconds(5)), "shared owner read did not start");
        AssertEqual(reader.ReadOrCached(() => true, () => null), (bool?)null,
            "ReadOrCached returns fallback while shared read is in flight");
        release.Set();
        AssertEqual(sharedSecond.GetAwaiter().GetResult(), (bool?)false, "second shared read completes cleanly");
        AssertEqual(readCalls, 2, "ReadOrCached does not run duplicate read while shared read active");

        // CallNoiseStateCache generation guard + SingleFlightBoolReader.Invalidate prevent stale reads
        // from overwriting newer writes or being returned by subsequent ReadSharedAsync calls.
        var stateCache = new Downlink.CallNoiseStateCache();
        var genBeforeWrite = stateCache.CaptureGeneration();
        Assert(stateCache.TryCommitRead(genBeforeWrite, false), "initial read commits before write");
        AssertEqual(stateCache.CachedValue, (bool?)false, "cache holds initial false");
        var staleReadGen = stateCache.CaptureGeneration();
        var writeGen = stateCache.BeginWrite();
        var midWriteReadGen = stateCache.CaptureGeneration();
        AssertEqual(midWriteReadGen, writeGen, "mid-write read captures BeginWrite generation");
        stateCache.CommitWrite(true);
        Assert(!stateCache.TryCommitRead(staleReadGen, false), "pre-write stale read cannot overwrite write");
        Assert(!stateCache.TryCommitRead(midWriteReadGen, false), "mid-write stale read cannot overwrite committed write");
        AssertEqual(stateCache.CachedValue, (bool?)true, "cache preserves committed true");
        var freshReadGen = stateCache.CaptureGeneration();
        Assert(stateCache.TryCommitRead(freshReadGen, false), "fresh post-write read commits");
        AssertEqual(stateCache.CachedValue, (bool?)false, "cache updates on fresh post-write read");
        var genBeforeFailedWrite = stateCache.CaptureGeneration();
        _ = stateCache.BeginWrite();
        Assert(!stateCache.TryCommitRead(genBeforeFailedWrite, true), "pre-write read rejected even when write fails");
        AssertEqual(stateCache.CachedValue, (bool?)false, "failed write keeps last confirmed value");
        stateCache.CommitWrite(null);
        AssertEqual(stateCache.CachedValue, (bool?)null, "Unsupported write clears cache");

        started.Reset();
        release.Reset();
        var nativeStarts = 0;
        var invalidatedFirst = reader.ReadSharedAsync(() =>
        {
            Interlocked.Increment(ref nativeStarts);
            started.Set();
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "invalidated read release timed out");
            return false;
        });
        try
        {
            Assert(started.Wait(TimeSpan.FromSeconds(5)), "invalidated read did not start");
            reader.Invalidate();
            AssertEqual(invalidatedFirst.GetAwaiter().GetResult(), (bool?)null, "invalidated waiters receive unknown");
            for (var i = 0; i < 5; i++)
            {
                var pending = reader.ReadSharedAsync(() =>
                {
                    Interlocked.Increment(ref nativeStarts);
                    return false;
                });
                Assert(!pending.IsCompleted, "a replacement read waits for the native call to exit");
                reader.Invalidate();
                AssertEqual(pending.GetAwaiter().GetResult(), (bool?)null, "another invalidation discards the queued read");
            }

            var fresh = reader.ReadSharedAsync(() =>
            {
                Interlocked.Increment(ref nativeStarts);
                return true;
            });
            Assert(ReferenceEquals(fresh, reader.ReadSharedAsync(() => throw new Exception("duplicate read"))),
                "fresh callers share the queued read");
            AssertEqual(reader.ReadOrCached(() => throw new Exception("duplicate synchronous read"), () => false),
                (bool?)false, "nonblocking callers can use the cache while the native slot is occupied");
            AssertEqual(nativeStarts, 1, "repeated invalidation cannot accumulate native reads");
            release.Set();
            AssertEqual(fresh.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(), (bool?)true,
                "only the latest read runs after the obsolete call exits");
            AssertEqual(nativeStarts, 2, "one active read and one follow-up ran");
        }
        finally
        {
            release.Set();
        }
    }

    private static void VerifyProbeRetries()
    {
        // Probe retry, generation guard, and backend priority reconciliation.
        Assert(!Downlink.ShouldAllowBackgroundProbeRetry(0, 20_000, 0), "unstarted probe does not retry");
        Assert(!Downlink.ShouldAllowBackgroundProbeRetry(1_000, 10_000, 0),
            "probe below stuck threshold does not retry");
        Assert(Downlink.ShouldAllowBackgroundProbeRetry(1_000, 16_000, 0), "stalled probe retries under cap");
        Assert(!Downlink.ShouldAllowBackgroundProbeRetry(1_000, 40_000, Downlink.MaxStuckBackgroundProbes),
            "stalled probe stops after max retries");
        Assert(Downlink.ShouldAcceptProbeResult(2, 2, CallNoiseReductionBackendKind.None),
            "matching active probe accepted");
        Assert(!Downlink.ShouldAcceptProbeResult(1, 2, CallNoiseReductionBackendKind.None),
            "stale superseded probe rejected");
        Assert(!Downlink.ShouldAcceptProbeResult(2, 2, CallNoiseReductionBackendKind.RealtekCom),
            "resolved backend is not overwritten");
        AssertEqual(
            Downlink.ReconcileSelfTestBackend(
                CallNoiseReductionBackendKind.RealtekCom, CallNoiseReductionBackendKind.SenaryElevocRpc, out var downgrade),
            CallNoiseReductionBackendKind.RealtekCom,
            "self-test does not downgrade RealtekCom to SenaryElevocRpc");
        Assert(!downgrade, "rejected downgrade does not replace cache");
        AssertEqual(
            Downlink.ReconcileSelfTestBackend(
                CallNoiseReductionBackendKind.SenaryElevocRpc, CallNoiseReductionBackendKind.RealtekCom, out var upgrade),
            CallNoiseReductionBackendKind.RealtekCom,
            "self-test upgrades SenaryElevocRpc to RealtekCom");
        Assert(upgrade, "accepted upgrade replaces cache");

        // Timeout maps to Busy (unconfirmed), other exceptions map to Failed.
        var timeoutMapped = AudioController.MapCallNoiseWriteException(new TimeoutException());
        AssertEqual(timeoutMapped.Outcome, HardwareApplyOutcome.Busy, "CallNoise timeout maps to Busy");
        var failedMapped = AudioController.MapCallNoiseWriteException(new InvalidOperationException("boom"));
        AssertEqual(failedMapped.Outcome, HardwareApplyOutcome.Failed, "CallNoise error maps to Failed");
    }
}
