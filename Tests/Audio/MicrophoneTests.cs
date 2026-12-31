namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifySenaryMicrophoneBackends()
    {
        Assert(SenaryElevocRpc.UplinkSupport("[]") is null, "Wrong response root is a query failure");
        Assert(SenaryElevocRpc.UplinkSupport("{}") is null, "Missing functions are unknown");
        Assert(SenaryElevocRpc.UplinkSupport("""{"Content":{"supported_functions":[]}}""") == false,
            "Valid empty functions explicitly exclude uplink");
        // Senary IPropertyStore decode mapping.
        AssertEqual(SenaryPropertyStore.DecodeScene(0, 0), MicrophoneScene.Ambient, "PID 11=0, PID 30=0 -> Ambient");
        AssertEqual(SenaryPropertyStore.DecodeScene(0, 1), MicrophoneScene.Ambient, "PID 11=0, PID 30=1 -> Ambient");
        AssertEqual(SenaryPropertyStore.DecodeScene(2, 0), MicrophoneScene.Group, "PID 11!=0, PID 30=0 -> Group");
        AssertEqual(SenaryPropertyStore.DecodeScene(1, 1), MicrophoneScene.Single, "PID 11!=0, PID 30=1 -> Single");
        Assert(SenaryPropertyStore.DecodeScene(2, 9) is null, "Unknown PID 30 value returns null");

        // 3.5 mm headset microphone degrades Group -> Single.
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Group, isHeadset35mm: true),
            MicrophoneScene.Single, "3.5mm headset maps Group -> Single");
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Single, isHeadset35mm: true),
            MicrophoneScene.Single, "3.5mm headset keeps Single");
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Ambient, isHeadset35mm: true),
            MicrophoneScene.Ambient, "3.5mm headset keeps Ambient");
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Group, isHeadset35mm: false),
            MicrophoneScene.Group, "Built-in array keeps Group");

        // Senary IPropertyStore write order and values.
        static void AssertWrites(IReadOnlyList<(int PropertyId, uint Value)> actual, (int, uint)[] expected, string label)
        {
            AssertEqual(actual.Count, expected.Length, label + " count");
            for (var i = 0; i < expected.Length; i++)
                AssertEqual(actual[i], expected[i], $"{label}[{i}]");
        }

        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Single, false),
            [(11, 2u), (0, 1u), (10, 25u), (30, 1u)], "Single built-in");
        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Group, false),
            [(11, 2u), (0, 1u), (10, 25u), (30, 0u)], "Group built-in");
        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Ambient, false),
            [(11, 0u), (0, 0u), (10, 0u), (30, 0u)], "Ambient built-in");
        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Group, true),
            [(11, 2u), (0, 1u), (10, 25u), (30, 1u)], "Group on 3.5mm headset");
        Assert(SenaryPropertyStore.IsOptionalEnableKey(0) && SenaryPropertyStore.IsOptionalEnableKey(10),
            "PID 0 and PID 10 are optional enable keys");
        Assert(!SenaryPropertyStore.IsOptionalEnableKey(11) && !SenaryPropertyStore.IsOptionalEnableKey(30),
            "PID 11 and PID 30 are required keys");

        // Elevoc JSON request builders.
        var ep = "{0.0.1.00000000}.{11111111-2222-3333-4444-555555555555}";
        AssertEqual(SenaryElevocRpc.BuildGetFunctionsRequest(ep),
            "{\"request\":\"GetFunctionsByEndpoint\",\"endpoint\":\"" + ep + "\"}", "GetFunctions JSON");
        AssertEqual(SenaryElevocRpc.BuildGetModeRequest(ep),
            "{\"request\":\"GetMode\",\"link\":\"app_uplink\",\"endpoint\":\"" + ep + "\"}", "GetMode JSON");
        AssertEqual(SenaryElevocRpc.BuildSetModeRequest(ep, MicrophoneScene.Single),
            "{\"request\":\"SetMode\",\"link\":\"uplink\",\"mode\":\"private\",\"CALLER\":\"SDK\",\"endpoint\":\"" + ep + "\"}",
            "SetMode private JSON");
        AssertEqual(SenaryElevocRpc.BuildSetModeRequest(ep, MicrophoneScene.Group),
            "{\"request\":\"SetMode\",\"link\":\"uplink\",\"mode\":\"shared\",\"CALLER\":\"SDK\",\"endpoint\":\"" + ep + "\"}",
            "SetMode shared JSON");
        AssertEqual(SenaryElevocRpc.BuildSetModeRequest(ep, MicrophoneScene.Ambient),
            "{\"request\":\"SetMode\",\"link\":\"uplink\",\"mode\":\"environmental\",\"CALLER\":\"SDK\",\"endpoint\":\"" + ep + "\"}",
            "SetMode environmental JSON");
        Assert(SenaryElevocRpc.BuildSetModeRequest(ep, (MicrophoneScene)999) is null, "Invalid scene rejected");

        // Elevoc JSON response parsing.
        Assert(SenaryElevocRpc.TryParseSupportsUplink("{\"Content\":{\"supported_functions\":[\"downlink\",\"uplink\"]}}"),
            "uplink capability detected");
        Assert(!SenaryElevocRpc.TryParseSupportsUplink("{\"Content\":{\"supported_functions\":[\"downlink\"]}}"),
            "missing uplink rejected");
        Assert(!SenaryElevocRpc.TryParseSupportsUplink("{\"Content\":{}}"), "missing array rejected");
        Assert(!SenaryElevocRpc.TryParseSupportsUplink("{bad json"), "malformed JSON rejected");

        Assert(SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"private\"}}", out var m1) && m1 == MicrophoneScene.Single,
            "private -> Single");
        Assert(SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"shared\"}}", out var m2) && m2 == MicrophoneScene.Group,
            "shared -> Group");
        Assert(SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"environmental\"}}", out var m3) && m3 == MicrophoneScene.Ambient,
            "environmental -> Ambient");
        Assert(SenaryElevocRpc.TryParseKnownMode("{\"Content\":{\"mode\":\"voiceid\"}}", out var km1) && km1 == "voiceid",
            "voiceid recognized as known Elevoc mode");
        Assert(SenaryElevocRpc.TryParseKnownMode("{\"Content\":{\"mode\":\"special\"}}", out var km2) && km2 == "special",
            "special recognized as known Elevoc mode");
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"voiceid\"}}", out _),
            "voiceid does not map to UI radio button");
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"special\"}}", out _),
            "special does not map to UI radio button");
        Assert(!SenaryElevocRpc.TryParseKnownMode("{\"Content\":{\"mode\":\"cinema\"}}", out _), "unknown mode rejected");
        Assert(!SenaryElevocRpc.TryParseMode("{}", out _), "missing Content rejected");
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":42}}", out _), "non-string mode rejected");
        AssertEqual(SenaryElevocRpc.FormatLogSnippet("  {\"a\":1}\r\n{\"b\":2}  "), "{\"a\":1}  {\"b\":2}",
            "Log snippet collapses newlines");
        AssertEqual(SenaryElevocRpc.FormatLogSnippet(null), "(empty)", "Null log snippet");

        // NDR 2.0 FC_C_WSTRING round-trip, MaxCount == 0x5000 (20480), alignment, and malformed input checks.
        var sample = "{\"Content\":{\"mode\":\"private\",\"note\":\"单人\"}}";
        var encoded = SenaryElevocRpc.EncodeNdrConformantWString(sample);
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(0, 4)),
            (uint)SenaryElevocRpc.MaxStringChars, "NDR MaxCount must equal 0x5000 (20480)");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(4, 4)),
            0u, "NDR Offset must be 0");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(8, 4)),
            (uint)(sample.Length + 1), "NDR ActualCount must match string length + NUL");
        AssertEqual(encoded.Length % 4, 0, "NDR payload padded to 4-byte boundary");
        Assert(SenaryElevocRpc.TryDecodeNdrConformantWString(encoded, out var decoded) && decoded == sample,
            "NDR FC_C_WSTRING round-trip");

        var oversizeThrown = false;
        try
        {
            _ = SenaryElevocRpc.EncodeNdrConformantWString(new string('a', SenaryElevocRpc.MaxStringChars));
        }
        catch (ArgumentOutOfRangeException)
        {
            oversizeThrown = true;
        }
        Assert(oversizeThrown, "NDR encoder rejects strings >= 20480 chars");

        var withReturnValue = encoded.Concat(new byte[] { 0, 0, 0, 0, 0, 0 }).ToArray();
        Assert(SenaryElevocRpc.TryDecodeNdrConformantWString(withReturnValue, out var decodedRet) && decodedRet == sample,
            "NDR FC_C_WSTRING tolerates trailing return value");

        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(encoded.AsSpan(0, 8), out _), "Short header rejected");
        var unpaddedLength = 12 + (sample.Length + 1) * 2;
        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(encoded.AsSpan(0, unpaddedLength - 2), out _),
            "Truncated payload rejected");
        var badOffset = (byte[])encoded.Clone();
        badOffset[4] = 1;
        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(badOffset, out _), "Non-zero offset rejected");
        var zeroCount = new byte[12];
        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(zeroCount, out _), "Zero actualCount rejected");
    }

    private static void VerifyForteMediaMicrophoneBackend()
    {
        var states = new List<int>();
        using (var rollback = new AudioWriteRollback())
        {
            rollback.Record(() => { states.Add(1); return true; });
            rollback.Record(() => { states.Add(2); return false; });
        }
        Assert(states.SequenceEqual([2, 1]), "Rollback continues in reverse order after a failed restore");
        using (var rollback = new AudioWriteRollback())
        {
            rollback.Record(() => { states.Clear(); return true; });
            rollback.Complete();
        }
        AssertEqual(states.Count, 2, "Successful writes stay committed");
        AssertEqual(LocalRpcClient.RpcOptCallTimeout, 12u, "RPC_C_OPT_CALL_TIMEOUT must equal 12");

        // Truth table across all 8 (beamforming, noiseReduction, bypass) combinations.
        Assert(MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(1_000, 16_000, 0),
            "Stalled background probe allows retry after threshold");
        Assert(!MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(1_000, 15_999, 0),
            "Background probe does not retry before threshold");
        Assert(!MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(0, 20_000, 0),
            "Zero start tick does not trigger retry");
        Assert(!MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(1_000, 50_000, MicrophoneSceneController.MaxStuckBackgroundProbes),
            "Background probe stops retrying after max stuck cap");
        AssertEqual(ForteMediaRpc.DecodeScene(false, false, true), MicrophoneScene.Ambient, "bypass -> Ambient");
        AssertEqual(ForteMediaRpc.DecodeScene(true, false, true), MicrophoneScene.Ambient, "bypass wins over bf");
        AssertEqual(ForteMediaRpc.DecodeScene(false, true, true), MicrophoneScene.Ambient, "bypass wins over nr");
        AssertEqual(ForteMediaRpc.DecodeScene(true, true, true), MicrophoneScene.Ambient, "bypass wins over bf+nr");
        AssertEqual(ForteMediaRpc.DecodeScene(true, true, false), MicrophoneScene.Single, "bf+nr -> Single");
        AssertEqual(ForteMediaRpc.DecodeScene(false, true, false), MicrophoneScene.Group, "!bf+nr -> Group");
        Assert(ForteMediaRpc.DecodeScene(true, false, false) is null, "bf without nr -> null");
        Assert(ForteMediaRpc.DecodeScene(false, false, false) is null, "all off -> null");

        // Ordered write sequences.
        var singleCalls = ForteMediaRpc.EncodeSetCalls(MicrophoneScene.Single);
        AssertEqual(singleCalls.Count, 3, "Single writes 3 flags");
        AssertEqual(singleCalls[0], (ForteMediaRpc.FuncByPass, 0u), "Single clears bypass first");
        AssertEqual(singleCalls[1], (ForteMediaRpc.FuncBeamforming, 1u), "Single enables beamforming");
        AssertEqual(singleCalls[2], (ForteMediaRpc.FuncNoiseReduction, 1u), "Single enables NR");

        var groupCalls = ForteMediaRpc.EncodeSetCalls(MicrophoneScene.Group);
        AssertEqual(groupCalls.Count, 3, "Group writes 3 flags");
        AssertEqual(groupCalls[1], (ForteMediaRpc.FuncBeamforming, 0u), "Group disables beamforming");

        var ambientCalls = ForteMediaRpc.EncodeSetCalls(MicrophoneScene.Ambient);
        AssertEqual(ambientCalls.Count, 1, "Ambient writes bypass only");
        AssertEqual(ambientCalls[0], (ForteMediaRpc.FuncByPass, 1u), "Ambient enables bypass");

        // Context handle validation.
        Assert(!ForteMediaRpc.IsValidContextHandle(new byte[19]), "Short context handle rejected");
        Assert(!ForteMediaRpc.IsValidContextHandle(new byte[20]), "All-zero context handle rejected");
        var ctx = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        Assert(ForteMediaRpc.IsValidContextHandle(ctx), "Non-zero 20-byte context handle accepted");

        // NDR 2.0 alignment for both odd-length and even-length device GUID strings.
        var oddGuid = "{123}"; // length=5 -> actualCount=6 -> 12+12=24 (already 4-byte aligned)
        var evenGuid = "{1234}"; // length=6 -> actualCount=7 -> 12+14=26 -> padded to 28
        var setOdd = ForteMediaRpc.EncodeSetStatusRequest(ctx, oddGuid, 6, 1);
        AssertEqual(setOdd.Length, 20 + 24 + 8, "Odd-length Proc 5 size");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(setOdd.AsSpan(20, 4)), 6u, "Standard MaxCount == actualCount");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(setOdd.AsSpan(setOdd.Length - 8, 4)), 6u, "Proc 5 funcId");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(setOdd.AsSpan(setOdd.Length - 4, 4)), 1u, "Proc 5 enable");

        var getEven = ForteMediaRpc.EncodeGetStatusRequest(ctx, evenGuid, 1);
        AssertEqual(getEven.Length, 20 + 28 + 4, "Even-length Proc 6 padded to 4-byte boundary");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(getEven.AsSpan(20, 4)), 7u, "Even MaxCount == actualCount");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(getEven.AsSpan(getEven.Length - 4, 4)), 1u, "Proc 6 funcId");

        // Response decoding and truncation guards.
        Assert(!ForteMediaRpc.TryDecodeSetStatusResponse(new byte[3], out _), "Short Proc 5 response rejected");
        Assert(ForteMediaRpc.TryDecodeSetStatusResponse(new byte[] { 1, 0, 0, 0 }, out var setRet) && setRet == 1, "Proc 5 response decoded");
        Assert(!ForteMediaRpc.TryDecodeGetStatusResponse(new byte[7], out _, out _), "Short Proc 6 response rejected");
        Assert(ForteMediaRpc.TryDecodeGetStatusResponse(new byte[] { 1, 0, 0, 0, 1, 0, 0, 0 }, out var flag, out var getRet)
            && flag && getRet == 1, "Proc 6 response decoded");

        // Built-in capture endpoint filtering prevents USB/Bluetooth/3.5mm headset hijacking.
        Assert(ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "INTELAUDIO"), "Built-in Intel audio mic allowed");
        Assert(ForteMediaRpc.IsBuiltInCaptureEndpoint(false, null, "HDAUDIO"), "Built-in HDAudio mic allowed");
        Assert(ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, null), "Unknown enumerator non-headset allowed");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(true, 4, "HDAUDIO"), "3.5mm headset mic excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 5, "INTELAUDIO"), "Headset form factor excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "USB"), "USB mic excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "BTHENUM"), "Bluetooth mic excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "BTHHFENUM"), "Bluetooth HFP mic excluded");
    }

    private static void VerifyToggleReconciliation()
    {
        // Toggle keeps success when live endpoint still matches target after delayed notification.
        Assert(MicMuteService.ShouldKeepToggleAfterSupersede(true, true), "stale notification keeps true toggle");
        Assert(!MicMuteService.ShouldKeepToggleAfterSupersede(false, true), "real external flip cancels toggle");
        Assert(!MicMuteService.ShouldKeepToggleAfterSupersede(null, true), "unreadable endpoint cancels toggle");
    }

    private static void VerifyProbeReconciliation()
    {
        // stale background probe results dropped when active probe ID has advanced.
        Assert(MicrophoneSceneController.ShouldAcceptProbeResult(2, 2, MicrophoneBackendKind.None),
            "active probe accepted when cache empty");
        Assert(!MicrophoneSceneController.ShouldAcceptProbeResult(1, 2, MicrophoneBackendKind.None),
            "stale probe rejected");
        Assert(MicrophoneSceneController.ShouldAcceptProbeResult(0, 2, MicrophoneBackendKind.None),
            "direct probe (0) accepted when cache empty");
        Assert(!MicrophoneSceneController.ShouldAcceptProbeResult(2, 2, MicrophoneBackendKind.RealtekCom),
            "probe rejected when cache already populated");

        // self-test backend reconciliation keeps cache consistent with Read/Write.
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.ForteMediaRpc, MicrophoneBackendKind.None, out var keepFlag),
            MicrophoneBackendKind.ForteMediaRpc, "failed re-probe keeps cached backend");
        Assert(!keepFlag, "failed re-probe does not replace cache");
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.ForteMediaRpc, MicrophoneBackendKind.RealtekCom, out var replaceFlag),
            MicrophoneBackendKind.RealtekCom, "new backend replaces cached backend");
        Assert(replaceFlag, "new backend marks cache replacement");
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.RealtekCom, MicrophoneBackendKind.RealtekCom, out var sameFlag),
            MicrophoneBackendKind.RealtekCom, "matching backend stays same");
        Assert(!sameFlag, "matching backend does not churn cache");

        // ReconcileSelfTestBackend does not downgrade a higher-priority cached backend.
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.RealtekCom, MicrophoneBackendKind.ForteMediaRpc, out var downgradeFlag),
            MicrophoneBackendKind.RealtekCom, "cached RealtekCom is not downgraded to ForteMediaRpc");
        Assert(!downgradeFlag, "rejected downgrade does not churn cache");
    }
}
