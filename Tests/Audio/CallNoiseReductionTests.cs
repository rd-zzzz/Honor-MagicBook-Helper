namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyCallNoiseReductionBackends()
    {
        // Request builders match SenaryInterface.dll wire schema.
        var checkReq = CallNoiseReductionController.BuildCheckDeviceSupportRequest("{ep-1}");
        Assert(checkReq.Contains("\"request\":\"CheckDeviceSupport\"", StringComparison.Ordinal)
               && checkReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "CheckDeviceSupport request shape");

        var globalReq = CallNoiseReductionController.BuildGetGlobalFunctionsRequest();
        Assert(globalReq.Contains("\"request\":\"GetFunctions\"", StringComparison.Ordinal),
            "GetFunctions request shape");

        var typeReq = CallNoiseReductionController.BuildGetDeviceTypeRequest("{ep-1}");
        Assert(typeReq.Contains("\"request\":\"GetDeviceType\"", StringComparison.Ordinal)
               && typeReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "GetDeviceType request shape");

        var getReq = CallNoiseReductionController.BuildGetDownlinkModeRequest("{ep-1}");
        Assert(getReq.Contains("\"request\":\"GetMode\"", StringComparison.Ordinal)
               && getReq.Contains("\"link\":\"app_downlink\"", StringComparison.Ordinal)
               && getReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "GetMode app_downlink request shape");

        var setOnReq = CallNoiseReductionController.BuildSetDownlinkModeRequest("{ep-1}", true);
        Assert(setOnReq.Contains("\"request\":\"SetMode\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"link\":\"downlink\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"mode\":\"enable\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"CALLER\":\"SDK\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "SetMode downlink enable request shape");

        var setOffReq = CallNoiseReductionController.BuildSetDownlinkModeRequest("{ep-1}", false);
        Assert(setOffReq.Contains("\"mode\":\"disable\"", StringComparison.Ordinal),
            "SetMode downlink disable request shape");

        // CheckDeviceSupport strictly requires JSON boolean Content.is_supported.
        Assert(CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":true}}", out var supTrue) && supTrue,
            "is_supported=true parses true");
        Assert(CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":false}}", out var supFalse) && !supFalse,
            "is_supported=false parses false");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":1}}", out _),
            "numeric is_supported rejected (matches nlohmann boolean check)");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":\"true\"}}", out _),
            "string is_supported rejected");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{}}", out _),
            "missing is_supported rejected");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("not-json", out _),
            "malformed CheckDeviceSupport JSON rejected");

        // Downlink function list distinguishes explicit absence from missing/empty fallback cases.
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"uplink\",\"downlink\"]}}"),
            DownlinkSupportQuery.ContainsDownlink, "supported_functions containing downlink");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"DOWNLINK\"]}}"),
            DownlinkSupportQuery.ContainsDownlink, "supported_functions downlink case-insensitive");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"uplink\"]}}"),
            DownlinkSupportQuery.ExplicitlyAbsent, "non-empty supported_functions without downlink is explicitly absent");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[]}}"),
            DownlinkSupportQuery.MissingOrEmpty, "empty supported_functions allows conditional fallback");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{}}"),
            DownlinkSupportQuery.MissingOrEmpty, "missing supported_functions allows conditional fallback");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("bad"),
            DownlinkSupportQuery.MissingOrEmpty, "invalid JSON yields MissingOrEmpty");
        Assert(!CallNoiseReductionController.TryParseSupportsDownlink("bad", out _),
            "TryParseSupportsDownlink rejects malformed JSON");
        Assert(!CallNoiseReductionController.TryParseSupportsDownlink("   ", out _),
            "TryParseSupportsDownlink rejects blank payload");
        Assert(CallNoiseReductionController.TryParseSupportsDownlink("{\"Content\":{\"supported_functions\":[]}}", out var emptyDl)
               && emptyDl == DownlinkSupportQuery.MissingOrEmpty,
            "TryParseSupportsDownlink accepts valid empty list");
        Assert(CallNoiseReductionController.TryParseSupportsDownlink("{\"Content\":{}}", out var missingDl)
               && missingDl == DownlinkSupportQuery.MissingOrEmpty,
            "TryParseSupportsDownlink accepts valid missing supported_functions");

        // Connection type parsing and conditional global fallback guard.
        AssertEqual(
            CallNoiseReductionController.TryParseConnectionType("{\"Content\":{\"connection_type\":\"3.5mm\"}}"),
            "3.5mm", "connection_type 3.5mm parsed");
        Assert(CallNoiseReductionController.TryParseConnectionType("{\"Content\":{\"connection_type\":2}}") is null,
            "non-string connection_type rejected");
        Assert(CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":{}}", out var absentType) && absentType is null,
            "missing connection_type parses as valid null");
        Assert(CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":{\"connection_type\":null}}", out var nullFieldType) && nullFieldType is null,
            "explicit null connection_type parses as valid null");
        Assert(!CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":{\"connection_type\":2}}", out _),
            "non-string connection_type payload rejected");
        Assert(!CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":[]}", out _),
            "non-object Content rejected for connection_type");

        // Non-object valid JSON roots (null, [], 42, "str") must return false instead of throwing InvalidOperationException.
        foreach (var nonObjectJson in new[] { "null", "[]", "42", "\"text\"", "true" })
        {
            Assert(!CallNoiseReductionController.TryParseDeviceSupported(nonObjectJson, out _),
                $"CheckDeviceSupport rejects non-object JSON root {nonObjectJson}");
            Assert(!CallNoiseReductionController.TryParseSupportsDownlink(nonObjectJson, out _),
                $"TryParseSupportsDownlink rejects non-object JSON root {nonObjectJson}");
            Assert(!CallNoiseReductionController.TryParseConnectionTypePayload(nonObjectJson, out _),
                $"TryParseConnectionTypePayload rejects non-object JSON root {nonObjectJson}");
            Assert(CallNoiseReductionController.TryParseConnectionType(nonObjectJson) is null,
                $"TryParseConnectionType returns null for non-object JSON root {nonObjectJson}");
            Assert(!CallNoiseReductionController.TryParseDownlinkEnabled(nonObjectJson, out _),
                $"TryParseDownlinkEnabled rejects non-object JSON root {nonObjectJson}");
        }
        Assert(CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, null),
            "fallback allowed when empty and type absent");
        Assert(CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "unknown"),
            "fallback allowed when empty and type unknown");
        Assert(CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "3.5mm"),
            "fallback allowed when empty and type 3.5mm");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "bluetooth"),
            "fallback blocked for bluetooth endpoint");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "usb"),
            "fallback blocked for usb endpoint");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.ExplicitlyAbsent, "3.5mm"),
            "fallback blocked when endpoint explicitly omits downlink");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.ContainsDownlink, null),
            "fallback unnecessary when downlink already present");

        // ResolveSenaryDownlinkSupport handles legacy GetFunctionsByEndpoint RPC failures
        // identically to empty endpoint lists without exposing USB/Bluetooth to global fallback.
        var typeCalls = 0;
        var globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "3.5mm"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out var failEpRes)
               && failEpRes == DownlinkSupportQuery.MissingOrEmpty
               && typeCalls == 1 && globalCalls == 1,
            "failed GetFunctionsByEndpoint falls back on 3.5mm");

        typeCalls = 0; globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return null; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 1,
            "failed GetFunctionsByEndpoint and failed GetDeviceType still falls back");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "unknown"; },
                () => { globalCalls++; return DownlinkSupportQuery.ExplicitlyAbsent; }, out _)
               && typeCalls == 1 && globalCalls == 1,
            "failed GetFunctionsByEndpoint returns false when global lacks downlink");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "usb"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 0,
            "failed GetFunctionsByEndpoint still blocks global fallback for usb");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "bluetooth"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 0,
            "failed GetFunctionsByEndpoint still blocks global fallback for bluetooth");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[\"uplink\"]}}",
                () => { typeCalls++; return "3.5mm"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out var absRes)
               && absRes == DownlinkSupportQuery.ExplicitlyAbsent
               && typeCalls == 0 && globalCalls == 0,
            "explicit endpoint absence skips GetDeviceType and global fallback");

        typeCalls = 0; globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[\"uplink\",\"downlink\"]}}",
                () => { typeCalls++; return "usb"; },
                () => { globalCalls++; return DownlinkSupportQuery.ExplicitlyAbsent; }, out var hitRes)
               && hitRes == DownlinkSupportQuery.ContainsDownlink
               && typeCalls == 0 && globalCalls == 0,
            "explicit endpoint downlink skips extra RPC calls");

        typeCalls = 0; globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[]}}",
                () => { typeCalls++; return "3.5mm"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 1,
            "empty endpoint list falls back on 3.5mm");

        // Downlink mode parser accepts enable plus known disabled/unset legacy driver values,
        // while rejecting uplink mode names and unexpected error strings.
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"enable\"}}", out var dlOn) && dlOn,
            "downlink enable parsed true");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"ENABLE\"}}", out var dlOnUpper) && dlOnUpper,
            "downlink ENABLE parsed true");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"disable\"}}", out var dlOff) && !dlOff,
            "downlink disable parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"Disable\"}}", out var dlOffMix) && !dlOffMix,
            "downlink Disable parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"\"}}", out var dlEmpty) && !dlEmpty,
            "empty downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"   \"}}", out var dlSpace) && !dlSpace,
            "whitespace downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"off\"}}", out var dlWordOff) && !dlWordOff,
            "off downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"default\"}}", out var dlDefault) && !dlDefault,
            "default downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"none\"}}", out var dlNone) && !dlNone,
            "none downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"close\"}}", out var dlClose) && !dlClose,
            "close downlink mode parsed false");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"private\"}}", out _),
            "uplink mode name rejected for downlink");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"error\"}}", out _),
            "error string rejected for downlink");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{}}", out _),
            "missing mode rejected");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("bad", out _),
            "malformed mode JSON rejected");

        // Multi-endpoint write policies match PC Manager: Realtek fails fast if default fails
        // and treats secondary failures as warnings; Senary succeeds if at least one applied.
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: true, appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Failed, "Realtek default failure fails call");
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Applied, "Realtek secondary failure still returns Applied");
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 0, failedCount: 1),
            CallNoiseReductionWriteStatus.Failed, "Realtek all secondary failed returns Failed");
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 0, failedCount: 0),
            CallNoiseReductionWriteStatus.Unsupported, "Realtek no supported endpoints returns Unsupported");
        AssertEqual(
            CallNoiseReductionController.EvaluateSenaryWriteOutcome(appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Applied, "Senary partial success returns Applied");
        AssertEqual(
            CallNoiseReductionController.EvaluateSenaryWriteOutcome(appliedCount: 0, failedCount: 2),
            CallNoiseReductionWriteStatus.Failed, "Senary all failed returns Failed");
        AssertEqual(
            CallNoiseReductionController.EvaluateSenaryWriteOutcome(appliedCount: 0, failedCount: 0),
            CallNoiseReductionWriteStatus.Unsupported, "Senary no supported endpoints returns Unsupported");

        // PC Manager registry mirror only runs for Applied writes when the key already exists.
        Assert(CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Applied),
            "mirror allowed when PC Manager key exists and write applied");
        Assert(!CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(false, CallNoiseReductionWriteStatus.Applied),
            "mirror skipped when PC Manager key absent");
        Assert(!CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Failed),
            "mirror skipped when write failed");
        Assert(!CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Unsupported),
            "mirror skipped when write unsupported");

        // Device-change hot-plug triggers on active render endpoints and multimedia or
        // communications render default switches.
        Assert(CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}", CoreAudio.DeviceStateActive),
            "active render endpoint triggers call noise sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.1.00000000}.{11111111-1111-1111-1111-111111111111}", CoreAudio.DeviceStateActive),
            "capture endpoint does not trigger call noise sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}", 2),
            "disabled render endpoint does not trigger call noise sync");
        Assert(CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleMultimedia, "{ep-1}"),
            "default multimedia render switch triggers sync");
        Assert(CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleCommunications, "{ep-1}"),
            "default communications render switch triggers sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowCapture, CoreAudio.RoleMultimedia, "{ep-1}"),
            "default capture switch does not trigger sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowCapture, CoreAudio.RoleCommunications, "{ep-1}"),
            "default capture communications switch does not trigger sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleConsole, "{ep-1}"),
            "console-only role switch does not trigger sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleMultimedia, ""),
            "empty default endpoint id does not trigger sync");

        // CheckDeviceSupport distinguishes explicit false from RPC or JSON parse failures.
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(false, null, 1722, out var checkRpcErr),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport RPC error classifies Failed");
        AssertEqual(checkRpcErr, 1722, "CheckDeviceSupport preserves RPC error status");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "not-json", LocalRpcClient.RpcSuccess, out var checkParseErr),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport malformed JSON classifies Failed");
        AssertEqual(checkParseErr, LocalRpcClient.RpcSuccess, "CheckDeviceSupport parse failure keeps RpcSuccess");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":1}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport non-boolean field classifies Failed");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":false}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Unsupported, "CheckDeviceSupport false classifies Unsupported");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":true}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Supported, "CheckDeviceSupport true classifies Supported");

        // ClassifySenaryDownlinkSupport keeps legacy USB/Bluetooth blocks Unsupported and reports
        // global GetFunctions RPC failures as Failed without conflating them.
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "usb", LocalRpcClient.RpcSuccess),
                () => throw new InvalidOperationException("global must not be called for usb"),
                out _, out var usbStatus),
            SenaryEndpointSupportStatus.Unsupported,
            "failed GetFunctionsByEndpoint with USB stays Unsupported");
        AssertEqual(usbStatus, LocalRpcClient.RpcSuccess, "USB block does not leak endpoint RPC error");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "bluetooth", LocalRpcClient.RpcSuccess),
                () => throw new InvalidOperationException("global must not be called for bluetooth"),
                out _, out var btStatus),
            SenaryEndpointSupportStatus.Unsupported,
            "failed GetFunctionsByEndpoint with Bluetooth stays Unsupported");
        AssertEqual(btStatus, LocalRpcClient.RpcSuccess, "Bluetooth block does not leak endpoint RPC error");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (false, null, 1726),
                () => throw new InvalidOperationException("global must not be called when GetDeviceType fails"),
                out _, out var typeFailStatus),
            SenaryEndpointSupportStatus.Failed,
            "failed GetDeviceType classifies Failed without falling back to global");
        AssertEqual(typeFailStatus, 1726, "GetDeviceType failure preserves RPC status");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "3.5mm", LocalRpcClient.RpcSuccess),
                () => (false, DownlinkSupportQuery.MissingOrEmpty, 1722),
                out _, out var globalFailStatus),
            SenaryEndpointSupportStatus.Failed,
            "failed global GetFunctions classifies Failed");
        AssertEqual(globalFailStatus, 1722, "global GetFunctions failure preserves RPC status");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[]}}",
                () => (true, "3.5mm", LocalRpcClient.RpcSuccess),
                () => (true, DownlinkSupportQuery.ContainsDownlink, LocalRpcClient.RpcSuccess),
                out _, out _),
            SenaryEndpointSupportStatus.Supported,
            "empty endpoint list with 3.5mm and global downlink classifies Supported");

        // SingleFlightBoolReader shares an in-flight read with tray menu clicks instead of
        // returning null prematurely, while ReadOrCached stays non-blocking during ReadSharedAsync.
        var reader = new CallNoiseReductionController.SingleFlightBoolReader();
        var started = new System.Threading.ManualResetEventSlim(false);
        var release = new System.Threading.ManualResetEventSlim(false);
        var readCalls = 0;
        var bgRead = System.Threading.Tasks.Task.Run(() => reader.ReadOrCached(() =>
        {
            System.Threading.Interlocked.Increment(ref readCalls);
            started.Set();
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "single-flight release timed out");
            return true;
        }, () => null));
        Assert(started.Wait(TimeSpan.FromSeconds(5)), "first read did not start");
        var sharedTask = reader.ReadSharedAsync(() =>
        {
            System.Threading.Interlocked.Increment(ref readCalls);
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
            System.Threading.Interlocked.Increment(ref readCalls);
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
        var stateCache = new CallNoiseReductionController.CallNoiseStateCache();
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
            System.Threading.Interlocked.Increment(ref nativeStarts);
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
                    System.Threading.Interlocked.Increment(ref nativeStarts);
                    return false;
                });
                Assert(!pending.IsCompleted, "a replacement read waits for the native call to exit");
                reader.Invalidate();
                AssertEqual(pending.GetAwaiter().GetResult(), (bool?)null, "another invalidation discards the queued read");
            }

            var fresh = reader.ReadSharedAsync(() =>
            {
                System.Threading.Interlocked.Increment(ref nativeStarts);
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

        // Multi-step in-memory persistence & sync matrix:
        // fresh install -> explicit Applied on -> failed off -> simulated reboot (None -> resolved)
        // -> explicit Applied off -> external overwrite (2 / null) -> explicit clear.
        int? rawPref = null;
        var backendKind = CallNoiseReductionBackendKind.None;
        var writeInFlight = false;
        var probeCount = 0;
        var syncedValues = new List<bool>();
        var completedEvents = new List<(bool Target, CallNoiseReductionWriteStatus Status)>();
        var syncErrors = new List<string>();
        CallNoiseSyncOutcome RunMatrixSync(string reason)
            => AudioController.SyncCallNoiseForDeviceChangeCore(
                reason,
                () => backendKind,
                () => HardwareSettings.DecodeCallNoiseReductionPreferred(rawPref),
                () =>
                {
                    probeCount++;
                    return (CallNoiseProbeScheduleStatus.Started, 0);
                },
                () =>
                {
                    if (writeInFlight)
                        return false;
                    writeInFlight = true;
                    return true;
                },
                _ => { },
                target =>
                {
                    syncedValues.Add(target);
                    return CallNoiseReductionWriteStatus.Applied;
                },
                () => writeInFlight = false,
                (target, status) => completedEvents.Add((target, status)),
                _ => { },
                (msg, _) => syncErrors.Add(msg));

        // Fresh install: never probes, never writes.
        AssertEqual(RunMatrixSync("fresh").Result, CallNoiseSyncAttemptResult.SkippedNoPreference,
            "fresh install skips device-change sync");
        AssertEqual(probeCount, 0, "fresh install does not trigger background probe");
        AssertEqual(syncedValues.Count, 0, "fresh install does not sync hardware");

        // User enables -> Applied persists 1; subsequent failed disable leaves 1 intact.
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(true);
        AssertEqual(rawPref, (int?)1, "preferred true encodes to 1");
        // Simulated reboot where boot probe returned None -> device change requests probe & defers.
        var noBackendOutcome = RunMatrixSync("after-reboot-none");
        AssertEqual(noBackendOutcome.Result, CallNoiseSyncAttemptResult.DeferredNoBackend,
            "missing backend with saved preference defers and requests probe");
        AssertEqual(noBackendOutcome.ProbeStatus, CallNoiseProbeScheduleStatus.Started,
            "missing backend reports Started probe status");
        AssertEqual(probeCount, 1, "missing backend with saved preference triggers probe");
        // Backend resolves -> busy write defers cleanly.
        backendKind = CallNoiseReductionBackendKind.RealtekCom;
        writeInFlight = true;
        AssertEqual(RunMatrixSync("while-busy").Result, CallNoiseSyncAttemptResult.DeferredBusy,
            "in-flight write defers device-change sync");
        AssertEqual(syncedValues.Count, 0, "busy write prevents overlapping sync");
        // Write exits -> replay applies true and emits completion event.
        writeInFlight = false;
        AssertEqual(RunMatrixSync("retry-after-busy").Result, CallNoiseSyncAttemptResult.Completed,
            "retry after write finishes completes sync");
        AssertEqual(syncedValues.Count, 1, "replayed sync writes once");
        Assert(syncedValues[0], "replayed sync applies saved true preference");
        AssertEqual(completedEvents.Count, 1, "replayed sync notifies listeners");

        // Explicit disable applied -> encodes 0; replay switches to false.
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(false);
        AssertEqual(rawPref, (int?)0, "preferred false encodes to 0");
        AssertEqual(RunMatrixSync("after-off").Result, CallNoiseSyncAttemptResult.Completed,
            "sync after disable completes");
        Assert(!syncedValues[1], "replayed sync applies saved false preference");

        // External overwrite to non-zero 2 decodes as true; external deletion (null) stops sync.
        rawPref = 2;
        AssertEqual(HardwareSettings.DecodeCallNoiseReductionPreferred(rawPref), (bool?)true,
            "non-zero external registry value decodes as true");
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(null);
        AssertEqual(rawPref, (int?)null, "clearing preference writes null");
        AssertEqual(RunMatrixSync("after-clear").Result, CallNoiseSyncAttemptResult.SkippedNoPreference,
            "deleted preference stops device-change sync");

        // Preference read exception returns DeferredReadError for bounded retry instead of dropping.
        var throwResult = AudioController.SyncCallNoiseForDeviceChangeCore(
            "reg-error",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () => throw new InvalidOperationException("registry denied"),
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () => true,
            _ => { },
            _ => CallNoiseReductionWriteStatus.Applied,
            () => { },
            (_, _) => { },
            _ => { },
            (msg, _) => syncErrors.Add(msg));
        AssertEqual(throwResult.Result, CallNoiseSyncAttemptResult.DeferredReadError,
            "preference read error returns DeferredReadError");
        AssertEqual(syncErrors.Count, 1, "preference read error is logged");

        // Ordering & concurrency: SyncCallNoiseForDeviceChangeCore must acquire the write lock
        // before reading preference (prevents stale replay AND catches fresh-install first write).
        var callOrder = new List<string>();
        bool? racedPref = false;
        var racedLockAcquired = false;
        var racedLockReleased = 0;
        var racedWritten = new List<bool>();
        var staleReplayResult = AudioController.SyncCallNoiseForDeviceChangeCore(
            "race-stale",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () =>
            {
                callOrder.Add("read");
                Assert(racedLockAcquired, "preference must be read while holding write lock");
                return racedPref;
            },
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () =>
            {
                callOrder.Add("lock");
                // Simulate an interactive write completing right before sync acquires the lock.
                racedPref = true;
                racedLockAcquired = true;
                return true;
            },
            _ => { },
            target =>
            {
                callOrder.Add("sync");
                racedWritten.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () =>
            {
                callOrder.Add("unlock");
                racedLockAcquired = false;
                racedLockReleased++;
            },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(staleReplayResult.Result, CallNoiseSyncAttemptResult.Completed, "stale-race sync completes");
        Assert(callOrder.SequenceEqual(new[] { "lock", "read", "sync", "unlock" }),
            "sync acquires lock before reading preference and releases after sync");
        AssertEqual(racedWritten.Count, 1, "stale-race sync writes once");
        Assert(racedWritten[0], "stale-race sync applies latest true preference instead of stale false");
        AssertEqual(racedLockReleased, 1, "stale-race sync releases write lock exactly once");

        // Fresh install while first interactive write is in flight: defers as DeferredBusy,
        // then replays once the write saves preference and releases the lock.
        bool? firstWritePref = null;
        var firstWriteInFlight = true;
        var firstWriteSynced = new List<bool>();
        var firstWriteDefer = AudioController.SyncCallNoiseForDeviceChangeCore(
            "fresh-in-flight",
            () => CallNoiseReductionBackendKind.None,
            () => firstWritePref,
            () => throw new InvalidOperationException("must not probe while write is in flight"),
            () => !firstWriteInFlight,
            _ => { },
            target =>
            {
                firstWriteSynced.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () => { },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(firstWriteDefer.Result, CallNoiseSyncAttemptResult.DeferredBusy,
            "fresh-install device change during in-flight write returns DeferredBusy");
        firstWritePref = true;
        firstWriteInFlight = false;
        var firstWriteReplay = AudioController.SyncCallNoiseForDeviceChangeCore(
            "fresh-replay",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () => firstWritePref,
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () => true,
            _ => { },
            target =>
            {
                firstWriteSynced.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () => { },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(firstWriteReplay.Result, CallNoiseSyncAttemptResult.Completed,
            "fresh-install replay after first write completes");
        AssertEqual(firstWriteSynced.Count, 1, "fresh-install replay writes once");
        Assert(firstWriteSynced[0], "fresh-install replay applies newly saved true preference");

        // DeferredNoBackend must release the write lock exactly once before starting the probe.
        var noBackendUnlocks = 0;
        var probeSawLockHeld = false;
        var noBackendLockHeld = false;
        var noBackendRes = AudioController.SyncCallNoiseForDeviceChangeCore(
            "no-backend-unlock",
            () => CallNoiseReductionBackendKind.None,
            () => true,
            () =>
            {
                probeSawLockHeld = noBackendLockHeld;
                return (CallNoiseProbeScheduleStatus.Started, 0);
            },
            () => { noBackendLockHeld = true; return true; },
            _ => { },
            _ => CallNoiseReductionWriteStatus.Applied,
            () => { noBackendLockHeld = false; noBackendUnlocks++; },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(noBackendRes.Result, CallNoiseSyncAttemptResult.DeferredNoBackend,
            "no-backend path returns DeferredNoBackend");
        Assert(!probeSawLockHeld, "write lock is released before scheduling background probe");
        AssertEqual(noBackendUnlocks, 1, "no-backend path releases write lock exactly once");

        // Probe retry, generation guard, and backend priority reconciliation.
        Assert(!CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(0, 20_000, 0),
            "unstarted probe does not retry");
        Assert(!CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(1_000, 10_000, 0),
            "probe below stuck threshold does not retry");
        Assert(CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(1_000, 16_000, 0),
            "stalled probe retries under cap");
        Assert(!CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(1_000, 40_000, CallNoiseReductionController.MaxStuckBackgroundProbes),
            "stalled probe stops after max retries");
        Assert(CallNoiseReductionController.ShouldAcceptProbeResult(2, 2, CallNoiseReductionBackendKind.None),
            "matching active probe accepted");
        Assert(!CallNoiseReductionController.ShouldAcceptProbeResult(1, 2, CallNoiseReductionBackendKind.None),
            "stale superseded probe rejected");
        Assert(!CallNoiseReductionController.ShouldAcceptProbeResult(2, 2, CallNoiseReductionBackendKind.RealtekCom),
            "resolved backend is not overwritten");
        AssertEqual(
            CallNoiseReductionController.ReconcileSelfTestBackend(
                CallNoiseReductionBackendKind.RealtekCom, CallNoiseReductionBackendKind.SenaryElevocRpc, out var downgrade),
            CallNoiseReductionBackendKind.RealtekCom,
            "self-test does not downgrade RealtekCom to SenaryElevocRpc");
        Assert(!downgrade, "rejected downgrade does not replace cache");
        AssertEqual(
            CallNoiseReductionController.ReconcileSelfTestBackend(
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
