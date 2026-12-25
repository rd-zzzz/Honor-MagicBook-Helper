using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace HonorMagicBookHelper;

/// <summary>
/// Shared minimal local RPC (<c>ncalrpc</c>) transport built on <c>I_RpcGetBuffer</c> /
/// <c>I_RpcSendReceive</c> / <c>I_RpcFreeBuffer</c> with explicit DCE NDR 2.0 wire encoding.
///
/// Using the raw <c>I_Rpc*</c> runtime functions instead of <c>NdrClientCall3</c> avoids
/// uncatchable native Win32 SEH exceptions in .NET when a vendor audio service is stopped,
/// and removes fragile <c>MIDL_STUB_DESC</c> / <c>midl_user_allocate</c> callback wiring.
/// </summary>
internal static class LocalRpcClient
{
    internal const string ProtocolSequence = "ncalrpc";
    internal const uint NdrLocalDataRepresentation = 0x00000010;
    // rpcdce.h: #define RPC_C_OPT_CALL_TIMEOUT 12 (previous code mistakenly passed 5).
    // Note: per Microsoft Docs, RPC_C_OPT_CALL_TIMEOUT is ignored on ncalrpc and only governs
    // connection-oriented remote calls (ncacn_*), so callers must not assume it cancels a
    // deadlocked local service.
    internal const uint RpcOptCallTimeout = 12;
    internal const int RpcSuccess = 0;
    internal const int RpcAccessDenied = 5;
    internal const int DefaultMaxResponseBytes = 1024 * 1024;

    private static readonly Guid Ndr20TransferSyntaxUuid = new("8A885D04-1CEB-11C9-9FE8-08002B104860");
    private const ushort Ndr20MajorVersion = 2;
    private const ushort Ndr20MinorVersion = 0;

    internal static RpcSyntaxIdentifier CreateNdr20TransferSyntax() => new()
    {
        SyntaxGuid = Ndr20TransferSyntaxUuid,
        MajorVersion = Ndr20MajorVersion,
        MinorVersion = Ndr20MinorVersion
    };

    internal static RpcClientInterface CreateClientInterface(
        Guid interfaceUuid,
        ushort majorVersion,
        ushort minorVersion,
        RpcSyntaxIdentifier transferSyntax) => new()
    {
        Length = (uint)Marshal.SizeOf<RpcClientInterface>(),
        InterfaceId = new RpcSyntaxIdentifier
        {
            SyntaxGuid = interfaceUuid,
            MajorVersion = majorVersion,
            MinorVersion = minorVersion
        },
        TransferSyntax = transferSyntax
    };

    /// <summary>
    /// Opens an <c>ncalrpc</c> binding handle. When <paramref name="endpoint"/> is <c>null</c>
    /// (dynamic endpoint), resolves it through the RPC Endpoint Mapper using
    /// <paramref name="interfaceUuid"/> / version.
    /// </summary>
    internal static bool TryOpenBinding(
        string? endpoint,
        Guid interfaceUuid,
        ushort majorVersion,
        ushort minorVersion,
        int callTimeoutMs,
        out IntPtr binding,
        out int status)
    {
        binding = IntPtr.Zero;
        var stringBinding = IntPtr.Zero;
        status = RpcStringBindingComposeW(null, ProtocolSequence, null, endpoint, null, out stringBinding);
        if (status != RpcSuccess)
            return false;

        var owned = false;
        try
        {
            status = RpcBindingFromStringBindingW(stringBinding, out binding);
            if (status != RpcSuccess)
            {
                binding = IntPtr.Zero;
                return false;
            }

            if (endpoint is null)
            {
                var transferSyntax = CreateNdr20TransferSyntax();
                var clientInterface = CreateClientInterface(interfaceUuid, majorVersion, minorVersion, transferSyntax);
                status = RpcEpResolveBinding(binding, ref clientInterface);
                if (status != RpcSuccess)
                    return false;
            }

            if (callTimeoutMs > 0)
            {
                var optionStatus = RpcBindingSetOption(binding, RpcOptCallTimeout, (UIntPtr)callTimeoutMs);
                if (optionStatus != RpcSuccess)
                    AppLog.Info($"RpcBindingSetOption(RPC_C_OPT_CALL_TIMEOUT) returned status {optionStatus} on {endpoint ?? "dynamic"}");
            }

            owned = true;
            return true;
        }
        finally
        {
            if (!owned && binding != IntPtr.Zero)
            {
                _ = RpcBindingFree(ref binding);
                binding = IntPtr.Zero;
            }

            if (stringBinding != IntPtr.Zero)
                _ = RpcStringFreeW(ref stringBinding);
        }
    }

    internal static int CheckServerListening(IntPtr binding) => RpcMgmtIsServerListening(binding);

    internal static void FreeBinding(ref IntPtr binding)
    {
        if (binding != IntPtr.Zero)
            _ = RpcBindingFree(ref binding);
        binding = IntPtr.Zero;
    }

    /// <summary>
    /// Executes one synchronous RPC procedure and returns the copied response payload bytes.
    /// </summary>
    internal static unsafe bool TryCall(
        IntPtr binding,
        Guid interfaceUuid,
        ushort majorVersion,
        ushort minorVersion,
        uint procNum,
        ReadOnlySpan<byte> requestPayload,
        int maxResponseBytes,
        out byte[] responsePayload,
        out int status)
    {
        responsePayload = [];
        var transferSyntax = CreateNdr20TransferSyntax();
        var clientInterface = CreateClientInterface(interfaceUuid, majorVersion, minorVersion, transferSyntax);

        var message = new RpcMessage
        {
            Handle = binding,
            DataRepresentation = NdrLocalDataRepresentation,
            BufferLength = (uint)requestPayload.Length,
            ProcNum = procNum,
            TransferSyntax = (IntPtr)(&transferSyntax),
            RpcInterfaceInformation = (IntPtr)(&clientInterface)
        };

        status = I_RpcGetBuffer(ref message);
        if (status != RpcSuccess)
            return false;

        var sendSucceeded = false;
        try
        {
            if (requestPayload.Length > 0)
            {
                if (message.Buffer == IntPtr.Zero)
                {
                    status = 14; // ERROR_OUTOFMEMORY
                    return false;
                }

                requestPayload.CopyTo(new Span<byte>((void*)message.Buffer, requestPayload.Length));
            }

            status = I_RpcSendReceive(ref message);
            if (status != RpcSuccess)
                return false;

            sendSucceeded = true;
            if (message.BufferLength == 0)
                return true;

            if (message.Buffer == IntPtr.Zero || message.BufferLength > maxResponseBytes)
                return false;

            responsePayload = new byte[message.BufferLength];
            new ReadOnlySpan<byte>((void*)message.Buffer, (int)message.BufferLength).CopyTo(responsePayload);
            return true;
        }
        finally
        {
            if (sendSucceeded && message.Buffer != IntPtr.Zero)
                _ = I_RpcFreeBuffer(ref message);
        }
    }

    /// <summary>
    /// Encodes a UTF-16 string as an NDR 2.0 conformant varying wide string (<c>FC_C_WSTRING</c>),
    /// padded to a 4-byte boundary. When <paramref name="fixedMaxCount"/> is supplied (such as
    /// Elevoc's <c>[size_is(20480)]</c>), it is written as <c>MaxCount</c> instead of
    /// <c>text.Length + 1</c>.
    /// </summary>
    internal static byte[] EncodeConformantWString(string text, uint? fixedMaxCount = null)
    {
        var actualCount = checked(text.Length + 1);
        var maxCount = fixedMaxCount ?? (uint)actualCount;
        if (actualCount > maxCount)
            throw new ArgumentOutOfRangeException(nameof(text), $"RPC string exceeds {maxCount} UTF-16 characters.");

        var unpaddedLength = 12 + actualCount * 2;
        var paddedLength = (unpaddedLength + 3) & ~3;
        var buffer = new byte[paddedLength];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0, 4), maxCount);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4, 4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8, 4), (uint)actualCount);
        Encoding.Unicode.GetBytes(text.AsSpan(), buffer.AsSpan(12, text.Length * 2));
        return buffer;
    }

    internal static bool TryDecodeConformantWString(
        ReadOnlySpan<byte> payload,
        int maxResponseBytes,
        out string text)
    {
        text = string.Empty;
        if (payload.Length < 12)
            return false;

        var offset = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4, 4));
        var actualCount = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(8, 4));
        if (offset != 0 || actualCount == 0)
            return false;

        var byteLength = (long)actualCount * 2;
        if (byteLength > maxResponseBytes || 12L + byteLength > payload.Length)
            return false;

        var raw = Encoding.Unicode.GetString(payload.Slice(12, (int)byteLength));
        var nullIndex = raw.IndexOf('\0');
        text = nullIndex >= 0 ? raw[..nullIndex] : raw;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RpcSyntaxIdentifier
    {
        public Guid SyntaxGuid;
        public ushort MajorVersion;
        public ushort MinorVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RpcClientInterface
    {
        public uint Length;
        public RpcSyntaxIdentifier InterfaceId;
        public RpcSyntaxIdentifier TransferSyntax;
        public IntPtr DispatchTable;
        public uint RpcProtseqEndpointCount;
        public IntPtr RpcProtseqEndpoint;
        public UIntPtr Reserved;
        public IntPtr InterpreterInfo;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RpcMessage
    {
        public IntPtr Handle;
        public uint DataRepresentation;
        public IntPtr Buffer;
        public uint BufferLength;
        public uint ProcNum;
        public IntPtr TransferSyntax;
        public IntPtr RpcInterfaceInformation;
        public IntPtr ReservedForRuntime;
        public IntPtr ManagerEpv;
        public IntPtr ImportContext;
        public uint RpcFlags;
    }

    [DllImport("rpcrt4.dll", CharSet = CharSet.Unicode)]
    private static extern int RpcStringBindingComposeW(
        string? objUuid,
        string protseq,
        string? networkAddr,
        string? endpoint,
        string? options,
        out IntPtr stringBinding);

    [DllImport("rpcrt4.dll", CharSet = CharSet.Unicode)]
    private static extern int RpcBindingFromStringBindingW(
        IntPtr stringBinding,
        out IntPtr binding);

    [DllImport("rpcrt4.dll")]
    private static extern int RpcEpResolveBinding(
        IntPtr binding,
        ref RpcClientInterface ifSpec);

    [DllImport("rpcrt4.dll")]
    private static extern int RpcBindingSetOption(
        IntPtr binding,
        uint option,
        UIntPtr optionValue);

    [DllImport("rpcrt4.dll")]
    private static extern int RpcMgmtIsServerListening(IntPtr binding);

    [DllImport("rpcrt4.dll")]
    private static extern int RpcStringFreeW(ref IntPtr stringPtr);

    [DllImport("rpcrt4.dll")]
    private static extern int RpcBindingFree(ref IntPtr binding);

    [DllImport("rpcrt4.dll")]
    private static extern int I_RpcGetBuffer(ref RpcMessage message);

    [DllImport("rpcrt4.dll")]
    private static extern int I_RpcSendReceive(ref RpcMessage message);

    [DllImport("rpcrt4.dll")]
    private static extern int I_RpcFreeBuffer(ref RpcMessage message);
}
