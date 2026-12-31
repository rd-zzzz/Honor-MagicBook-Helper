using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal enum PixelTransformationOutcome
{
    Applied,
    Unavailable,
    Rejected
}

internal readonly record struct PixelTransformationResult(
    PixelTransformationOutcome Outcome, double Error);

/// <summary>
/// The 3D LUT of the Intel pixel-transformation pipeline, driven through the driver's own
/// ControlLib.dll (IGCL).
///
/// This is the only way to desaturate the whole desktop: the gamma ramp scales each channel
/// on its own and cannot mix them, so a colour to grayscale conversion needs this block. PC
/// Manager uses the same one for its ebook and comfort modes.
///
/// The memory layout is reverse-engineered, not a published header: verified on this model
/// (Intel Arc B370, driver 32.0.101.9175) - 17 samples per channel, a 144-byte block whose
/// type 2 is the 3D LUT, a 272-byte request for reading and a 32-byte one for writing. Every
/// call checks its result and the caller degrades to "unavailable" rather than guessing.
/// </summary>
internal static class PixelTransformation
{
    private const string Library = @"C:\Windows\System32\ControlLib.dll";
    private const int Samples = 17;
    private const int BlockSize = 144;
    private const int ReadRequestSize = 272;
    private const int WriteRequestSize = 32;
    private const int EncoderPropertiesSize = 112;
    private const int EncoderOsIdOffset = 8;
    private const int EncoderConfigFlagsOffset = 36;
    private const uint EncoderFlagInternalDisplay = 0x00000001;
    private const int BlockTypeOneDLut = 1;
    private const int BlockTypeLut = 2;
    private const int OneDLutConfigSize = 40;
    private const int OneDLutChannelsRgb = 3;
    private const double QuantizationTolerance = 2.0 / 1024.0 + 0.00001;

    // This driver answers 0x4800000F for a block that still holds its factory default.
    private const uint InvalidData = 0x4800000F;

    private delegate uint Enumerator(IntPtr handle, ref uint count, IntPtr result);

    internal static int SampleCount => Samples;
    internal static int ValueCount => Samples * Samples * Samples * 3;

    private static readonly Lock ProbeGate = new();
    private static bool? _lutAvailable;
    private static long _lutLastFalseTick;
    private static int _lutProbeGeneration;
    private static bool? _oneDLutAvailable;
    private static long _oneDLutLastFalseTick;
    private static int _oneDLutProbeGeneration;
    private const long FalseProbeCooldownMilliseconds = 5_000;

    internal static bool ProbeUncached() => ProbeBlock(BlockTypeLut, "Pixel transformation probe failed");
    internal static bool ProbeOneDLutUncached() => ProbeBlock(BlockTypeOneDLut, "1D-LUT probe failed");

    /// <summary>True when an Intel 3D-LUT block is present. False anywhere else, silently.</summary>
    internal static bool IsAvailable()
    {
        int generation;
        lock (ProbeGate)
        {
            if (_lutAvailable == true)
                return true;
            if (_lutAvailable == false
                && Environment.TickCount64 - _lutLastFalseTick < FalseProbeCooldownMilliseconds)
                return false;
            generation = _lutProbeGeneration;
        }

        var available = ProbeBlock(BlockTypeLut, "Pixel transformation probe failed");
        lock (ProbeGate)
        {
            if (available)
            {
                _lutAvailable = true;
                _lutProbeGeneration++;
            }
            else if (_lutAvailable != true && generation == _lutProbeGeneration)
            {
                _lutAvailable = false;
                _lutLastFalseTick = Environment.TickCount64;
            }
        }
        return available;
    }

    /// <summary>True when an Intel 3-channel 1D-LUT block (1D LUT B) is present.</summary>
    internal static bool IsOneDLutAvailable()
    {
        int generation;
        lock (ProbeGate)
        {
            if (_oneDLutAvailable == true)
                return true;
            if (_oneDLutAvailable == false
                && Environment.TickCount64 - _oneDLutLastFalseTick < FalseProbeCooldownMilliseconds)
                return false;
            generation = _oneDLutProbeGeneration;
        }

        var available = ProbeBlock(BlockTypeOneDLut, "1D-LUT probe failed");
        lock (ProbeGate)
        {
            if (available)
            {
                _oneDLutAvailable = true;
                _oneDLutProbeGeneration++;
            }
            else if (_oneDLutAvailable != true && generation == _oneDLutProbeGeneration)
            {
                _oneDLutAvailable = false;
                _oneDLutLastFalseTick = Environment.TickCount64;
            }
        }
        return available;
    }

    private static bool ProbeBlock(int blockType, string failureContext)
    {
        try
        {
            using var session = Session.Open(blockType);
            return session is not null;
        }
        catch (Exception exception)
        {
            AppLog.Error(failureContext, exception);
            return false;
        }
    }

    internal enum LutReadStatus
    {
        Default,
        Custom,
        Failed
    }

    internal readonly record struct LutReadResult(LutReadStatus Status, double[]? Values);

    /// <summary>
    /// Reads the LUT currently in the block, distinguishing the driver default
    /// (<see cref="LutReadStatus.Default"/>) from an unavailable session or read failure
    /// (<see cref="LutReadStatus.Failed"/>).
    /// </summary>
    internal static LutReadResult Read()
    {
        using var session = Session.Open(BlockTypeLut);
        return session?.Read() ?? new LutReadResult(LutReadStatus.Failed, null);
    }

    internal static bool RestoreNative()
    {
        using var session = Session.Open(BlockTypeLut);
        return session?.RestoreNative() == true;
    }

    internal static bool RestoreOneDLutNative()
    {
        using var session = Session.Open(BlockTypeOneDLut);
        return session?.RestoreNative() == true;
    }

    /// <summary>Writes the LUT and reads it back; the readback is what decides "applied".</summary>
    internal static PixelTransformationResult Apply(double[] lut)
    {
        if (lut.Length != ValueCount)
            throw new ArgumentException("The LUT does not have 17 points per channel.", nameof(lut));

        using var session = Session.Open(BlockTypeLut);
        if (session is null)
            return new PixelTransformationResult(PixelTransformationOutcome.Unavailable, double.NaN);

        var previous = session.Read();
        if (previous.Status == LutReadStatus.Failed)
            return new PixelTransformationResult(PixelTransformationOutcome.Rejected, double.NaN);

        void RollBack()
        {
            if (previous.Status == LutReadStatus.Default)
            {
                if (!session.RestoreNative())
                    AppLog.Error("Could not restore native LUT after a rejected write");
                return;
            }
            if (previous.Values is not { } original || !session.Write(original)
                || session.Read().Values is not { } actual || !MatchesLut(original, actual))
                AppLog.Error("Could not restore the previous custom LUT after a rejected write");
        }

        if (!session.Write(lut))
            return new PixelTransformationResult(PixelTransformationOutcome.Rejected, double.NaN);

        var readback = session.Read();
        if (readback.Status != LutReadStatus.Custom || readback.Values is null)
        {
            // HB-F01: roll back accepted writes whose readback failed so the panel is not left tinted.
            RollBack();
            return new PixelTransformationResult(PixelTransformationOutcome.Rejected, double.NaN);
        }

        var error = 0.0;
        for (var i = 0; i < lut.Length; i++)
            error = Math.Max(error, Math.Abs(readback.Values[i] - lut[i]));

        if (error <= QuantizationTolerance)
            return new PixelTransformationResult(PixelTransformationOutcome.Applied, error);

        RollBack();
        return new PixelTransformationResult(PixelTransformationOutcome.Rejected, error);
    }

    internal static bool MatchesLut(double[] expected, double[] actual)
        => expected.Length == actual.Length && expected.Zip(actual)
            .All(pair => Math.Abs(pair.First - pair.Second) <= QuantizationTolerance);

    /// <summary>
    /// Writes a 3-channel 1D LUT (R array, then G, then B) into the internal display's RGB 1D
    /// LUT block (used by PC Manager for eye comfort and comfort display) and verifies readback.
    /// </summary>
    internal static PixelTransformationResult ApplyOneDLut(
        Func<double, (double Red, double Green, double Blue)> evaluate)
    {
        using var session = Session.Open(BlockTypeOneDLut);
        if (session is null || session.OneDLutSamples < 2)
            return new PixelTransformationResult(PixelTransformationOutcome.Unavailable, double.NaN);

        var samples = session.OneDLutSamples;
        var lut = new double[samples * OneDLutChannelsRgb];
        var denom = samples - 1.0;
        for (var i = 0; i < samples; i++)
        {
            var (r, g, b) = evaluate(i / denom);
            lut[i] = Math.Clamp(r, 0.0, 1.0);
            lut[samples + i] = Math.Clamp(g, 0.0, 1.0);
            lut[samples * 2 + i] = Math.Clamp(b, 0.0, 1.0);
        }

        // A rejected write must put the previous 1D table back, not silently return the
        // block to the driver native table: the caller may still consider an earlier tone
        // mode active and its cached state would otherwise point at the wrong curve.
        var previous = session.ReadOneDLut();
        void RollBack()
        {
            if (previous is null)
            {
                if (!session.RestoreNative(verifyDefault: false))
                    AppLog.Error("Could not restore the 1D tone block after a rejected write");
                return;
            }
            if (!session.WriteOneDLut(previous)
                || session.ReadOneDLut() is not { } actual
                || !MatchesLut(previous, actual))
                AppLog.Error("Could not restore the previous 1D tone table after a rejected write");
        }

        if (!session.WriteOneDLut(lut))
            return new PixelTransformationResult(PixelTransformationOutcome.Rejected, double.NaN);

        var readback = session.ReadOneDLut();
        if (readback is null || readback.Length != lut.Length)
        {
            RollBack();
            return new PixelTransformationResult(PixelTransformationOutcome.Rejected, double.NaN);
        }

        var error = 0.0;
        for (var i = 0; i < lut.Length; i++)
            error = Math.Max(error, Math.Abs(readback[i] - lut[i]));

        if (error <= QuantizationTolerance)
            return new PixelTransformationResult(PixelTransformationOutcome.Applied, error);

        RollBack();
        return new PixelTransformationResult(PixelTransformationOutcome.Rejected, error);
    }

    private sealed class Session : IDisposable
    {
        private IntPtr _api;
        private IntPtr _display;
        private IntPtr _block;

        internal int OneDLutSamples { get; }

        private Session(IntPtr api, IntPtr display, IntPtr block, int oneDLutSamples)
        {
            _api = api;
            _display = display;
            _block = block;
            OneDLutSamples = oneDLutSamples;
        }

        /// <summary>
        /// Opens the driver and finds the internal panel's requested pixel-transformation block
        /// (3D LUT or 3-channel 1D LUT B). External displays attached to the Intel GPU can expose
        /// their own LUT blocks, so outputs reported as non-internal by IGCL are skipped rather
        /// than programmed with the laptop panel's calibration. If the encoder query itself is
        /// unavailable on an older driver, falls back to the first output with a matching block.
        /// </summary>
        internal static Session? Open(int blockType)
        {
            var init = Alloc(36);
            IntPtr api = IntPtr.Zero;
            var owned = false;
            try
            {
                Put(init, 0, 36);
                Put(init, 8, 0x00010000);
                if (ctlInit(init, out api) != 0)
                    return null;

                var internalTargetId = DisplayTopology.FindInternalPath()?.TargetId;
                var encoderQuerySupported = false;
                IntPtr fallbackDisplay = IntPtr.Zero;
                IntPtr fallbackBlock = IntPtr.Zero;
                var fallbackSamples = 0;

                try
                {
                    foreach (var device in Enumerate(ctlEnumerateDevices, api))
                    foreach (var display in Enumerate(ctlEnumerateDisplayOutputs, device))
                    {
                        var queried = TryReadEncoderProperties(display, out var osId, out var encoderFlags);
                        if (queried)
                        {
                            encoderQuerySupported = true;
                            var isInternal = (encoderFlags & EncoderFlagInternalDisplay) != 0
                                || (internalTargetId is { } target && osId == target);
                            if (!isInternal)
                                continue;
                        }

                        var block = FindBlock(display, blockType, out var oneDLutSamples);
                        if (block == IntPtr.Zero)
                            continue;

                        if (queried)
                        {
                            owned = true;
                            return new Session(api, display, block, oneDLutSamples);
                        }

                        if (fallbackBlock == IntPtr.Zero)
                        {
                            fallbackDisplay = display;
                            fallbackBlock = block;
                            fallbackSamples = oneDLutSamples;
                        }
                        else
                        {
                            Marshal.FreeHGlobal(block);
                        }
                    }

                    if (!encoderQuerySupported && fallbackBlock != IntPtr.Zero)
                    {
                        var block = fallbackBlock;
                        fallbackBlock = IntPtr.Zero;
                        owned = true;
                        return new Session(api, fallbackDisplay, block, fallbackSamples);
                    }

                    return null;
                }
                finally
                {
                    if (fallbackBlock != IntPtr.Zero)
                        Marshal.FreeHGlobal(fallbackBlock);
                }
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                return null;
            }
            finally
            {
                if (!owned && api != IntPtr.Zero)
                    ctlClose(api);
                Marshal.FreeHGlobal(init);
            }
        }

        private static bool TryReadEncoderProperties(IntPtr display, out uint osId, out uint encoderFlags)
        {
            osId = 0;
            encoderFlags = 0;
            var properties = Alloc(EncoderPropertiesSize);
            try
            {
                Put(properties, 0, EncoderPropertiesSize);
                if (ctlGetAdaperDisplayEncoderProperties(display, properties) != 0)
                    return false;

                osId = (uint)Int(properties, EncoderOsIdOffset);
                encoderFlags = (uint)Int(properties, EncoderConfigFlagsOffset);
                return true;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(properties);
            }
        }

        private static IntPtr FindBlock(IntPtr display, int blockType, out int oneDLutSamples)
        {
            oneDLutSamples = 0;
            var request = Alloc(ReadRequestSize);
            try
            {
                Put(request, 0, ReadRequestSize);
                if (ctlPixelTransformationGetConfig(display, request) != 0)
                    return IntPtr.Zero;

                var count = Int(request, 256);
                if (count <= 0 || count > 64)
                    return IntPtr.Zero;

                var blocks = Alloc(count * BlockSize);
                try
                {
                    for (var index = 0; index < count; index++)
                        Put(blocks, index * BlockSize, BlockSize);
                    Marshal.WriteIntPtr(request, 264, blocks);
                    if (ctlPixelTransformationGetConfig(display, request) != 0)
                        return IntPtr.Zero;

                    for (var index = 0; index < count; index++)
                    {
                        var offset = index * BlockSize;
                        if (Int(blocks, offset + 12) != blockType)
                            continue;

                        if (blockType == BlockTypeLut)
                        {
                            // If the driver reports a non-zero 3D LUT sample count that differs
                            // from our 17-point table, skip rather than writing a mismatched LUT.
                            var reportedSamples = Int(blocks, offset + 24);
                            if (reportedSamples > 0 && reportedSamples != Samples)
                                continue;
                        }
                        else if (blockType == BlockTypeOneDLut)
                        {
                            // Intel exposes two 1D LUT blocks: a 1-channel degamma block (1D LUT A)
                            // and a 3-channel RGB block (1D LUT B). Eye comfort and comfort display
                            // require independent R/G/B scaling, so only the 3-channel block fits.
                            var samples = Int(blocks, offset + 28);
                            var channels = Int(blocks, offset + 32);
                            if (channels != OneDLutChannelsRgb || samples is < 2 or > 65536)
                                continue;
                            oneDLutSamples = samples;
                        }

                        var block = Alloc(BlockSize);
                        var bytes = new byte[BlockSize];
                        Marshal.Copy(IntPtr.Add(blocks, offset), bytes, 0, BlockSize);
                        Marshal.Copy(bytes, 0, block, BlockSize);
                        return block;
                    }

                    return IntPtr.Zero;
                }
                finally
                {
                    Marshal.FreeHGlobal(blocks);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(request);
            }
        }

        internal LutReadResult Read()
        {
            var data = Alloc(ValueCount * 8);
            var request = Alloc(ReadRequestSize);
            try
            {
                Put(request, 0, ReadRequestSize);
                Put(request, 8, 1);
                Put(request, 256, 1);
                Marshal.WriteIntPtr(request, 264, _block);
                PrepareBlock(data);
                var result = ctlPixelTransformationGetConfig(_display, request);
                if (result == InvalidData)
                    return new LutReadResult(LutReadStatus.Default, null);
                if (result != 0)
                {
                    AppLog.Error($"IGCL 3D LUT read failed (0x{result:X8})");
                    return new LutReadResult(LutReadStatus.Failed, null);
                }

                var values = new double[ValueCount];
                Marshal.Copy(data, values, 0, ValueCount);
                return new LutReadResult(LutReadStatus.Custom, values);
            }
            finally
            {
                Marshal.WriteIntPtr(_block, 32, IntPtr.Zero);
                Marshal.FreeHGlobal(request);
                Marshal.FreeHGlobal(data);
            }
        }

        internal bool Write(double[] values)
        {
            var data = Alloc(values.Length * 8);
            var request = Alloc(WriteRequestSize);
            try
            {
                Marshal.Copy(values, 0, data, values.Length);
                PrepareBlock(data);
                Put(request, 0, WriteRequestSize);
                Put(request, 8, 2);
                Put(request, 16, 1);
                Marshal.WriteIntPtr(request, 24, _block);
                return ctlPixelTransformationSetConfig(_display, request) == 0;
            }
            finally
            {
                Marshal.WriteIntPtr(_block, 32, IntPtr.Zero);
                Marshal.FreeHGlobal(request);
                Marshal.FreeHGlobal(data);
            }
        }

        /// <summary>
        /// The block descriptor is filled before every call: the driver rewrites parts of it
        /// during a query, and a stale field makes the next call fail with INVALID_DATA.
        /// </summary>
        private void PrepareBlock(IntPtr data)
        {
            Put(_block, 0, BlockSize);
            Put(_block, 16, 24);
            Put(_block, 24, Samples);
            Marshal.WriteIntPtr(_block, 32, data);
        }

        internal double[]? ReadOneDLut()
        {
            var count = OneDLutSamples * OneDLutChannelsRgb;
            var data = Alloc(count * 8);
            var request = Alloc(ReadRequestSize);
            try
            {
                Put(request, 0, ReadRequestSize);
                Put(request, 8, 1);
                Put(request, 256, 1);
                Marshal.WriteIntPtr(request, 264, _block);
                PrepareOneDLutBlock(data);
                if (ctlPixelTransformationGetConfig(_display, request) != 0)
                    return null;

                var values = new double[count];
                Marshal.Copy(data, values, 0, count);
                return values;
            }
            finally
            {
                Marshal.WriteIntPtr(_block, 40, IntPtr.Zero);
                Marshal.WriteIntPtr(_block, 48, IntPtr.Zero);
                Marshal.FreeHGlobal(request);
                Marshal.FreeHGlobal(data);
            }
        }

        internal bool WriteOneDLut(double[] values)
        {
            var data = Alloc(values.Length * 8);
            var request = Alloc(WriteRequestSize);
            try
            {
                Marshal.Copy(values, 0, data, values.Length);
                PrepareOneDLutBlock(data);
                Put(request, 0, WriteRequestSize);
                Put(request, 8, 2);
                Put(request, 16, 1);
                Marshal.WriteIntPtr(request, 24, _block);
                return ctlPixelTransformationSetConfig(_display, request) == 0;
            }
            finally
            {
                Marshal.WriteIntPtr(_block, 40, IntPtr.Zero);
                Marshal.WriteIntPtr(_block, 48, IntPtr.Zero);
                Marshal.FreeHGlobal(request);
                Marshal.FreeHGlobal(data);
            }
        }

        private void PrepareOneDLutBlock(IntPtr data)
        {
            Put(_block, 0, BlockSize);
            Put(_block, 16, OneDLutConfigSize);
            Put(_block, 24, 0); // CTL_PIXTX_LUT_SAMPLING_TYPE_UNIFORM
            Put(_block, 28, OneDLutSamples);
            Put(_block, 32, OneDLutChannelsRgb);
            Marshal.WriteIntPtr(_block, 40, data);
            Marshal.WriteIntPtr(_block, 48, IntPtr.Zero);
        }

        /// <summary>Drops our data and hands the block back to the driver's own table.</summary>
        internal bool RestoreNative(bool verifyDefault = true)
        {
            var request = Alloc(WriteRequestSize);
            try
            {
                Put(request, 0, WriteRequestSize);
                Put(request, 8, 1);
                Put(request, 16, 1);
                Marshal.WriteIntPtr(request, 24, _block);
                if (ctlPixelTransformationSetConfig(_display, request) != 0)
                    return false;
            }
            finally
            {
                Marshal.FreeHGlobal(request);
            }

            if (!verifyDefault || OneDLutSamples > 0)
                return true;

            // HB-F02: confirm the driver actually dropped the custom 3D LUT before deleting backup.
            var readback = Read();
            return readback.Status == LutReadStatus.Default;
        }

        public void Dispose()
        {
            if (_block != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_block);
                _block = IntPtr.Zero;
            }

            if (_api != IntPtr.Zero)
            {
                ctlClose(_api);
                _api = IntPtr.Zero;
            }
        }

        private static IntPtr Alloc(int size)
        {
            var pointer = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, pointer, size);
            return pointer;
        }

        private static void Put(IntPtr pointer, int offset, int value) =>
            Marshal.WriteInt32(pointer, offset, value);

        private static int Int(IntPtr pointer, int offset) => Marshal.ReadInt32(pointer, offset);
    }

    private static List<IntPtr> Enumerate(Enumerator call, IntPtr handle)
    {
        uint count = 0;
        if (call(handle, ref count, IntPtr.Zero) != 0 || count is 0 or > 64)
            return [];

        var buffer = Marshal.AllocHGlobal((int)count * 8);
        try
        {
            Marshal.Copy(new byte[(int)count * 8], 0, buffer, (int)count * 8);
            if (call(handle, ref count, buffer) != 0)
                return [];

            var handles = new List<IntPtr>((int)count);
            for (var index = 0; index < count; index++)
                handles.Add(Marshal.ReadIntPtr(buffer, index * 8));
            return handles;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ctlInit(IntPtr args, out IntPtr api);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ctlClose(IntPtr api);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ctlEnumerateDevices(IntPtr api, ref uint count, IntPtr devices);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ctlEnumerateDisplayOutputs(IntPtr device, ref uint count, IntPtr displays);

    // Intel's IGCL export omits the second 't' in "Adapter" by specification.
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ctlGetAdaperDisplayEncoderProperties(IntPtr display, IntPtr properties);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ctlPixelTransformationGetConfig(IntPtr display, IntPtr config);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ctlPixelTransformationSetConfig(IntPtr display, IntPtr config);
}
