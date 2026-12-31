using ActualLab.IO.Internal;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;
using Errors = ActualLab.Internal.Errors;

namespace ActualLab.Rpc.Serialization;

#pragma warning disable MA0069

/// <summary>
/// V7 binary message serializer: sends RelatedId as a difference from the previous message in the frame,
/// omits the method if it's the same as in the previous message and the arguments if there are none,
/// supports binary headers, and uses 1-byte codes for well-known ones.
/// The compact variant sends method references as hash codes only.
/// </summary>
public sealed class RpcByteMessageSerializerV7(RpcPeer peer, bool isCompact = false) : RpcByteMessageSerializer(peer)
{
    // The first byte: bits 0-2 store CallTypeId, 3-4 - the flags, 5-7 - the header count.
    // ExtendedHeaderCount there means that the next byte stores the header count.
    private const int CallTypeIdMask = 0x07;
    private const int NoArgumentsFlag = 0x08;
    private const int SameMethodFlag = 0x10;
    private const int HeaderCountShift = 5;
    private const int ExtendedHeaderCount = 7;
    private const int MaxHeaderCount = 31;
    private const int MaxHeaderKeySize = byte.MaxValue;
    // CallTypeId + flags + header count, RelatedId, method hash or name length, argument data size
    private const int MaxFixedPartSize = 2 + 10 + 5 + 5;
    private const int MaxHeaderSizePrefixSize = 2 * 5; // Key and value

    // Codes of well-known headers. Some of them stand for a binary value of a certain size, so only the value follows.
    // They're a part of the wire format, and a reader can't skip an unknown one: adding a code requires a new format.
    // 0..32 is a hash of that many bytes
    private const int HashCode = 33;
    private const int FixedSizeTraceParentCode = 34;
    private const int TraceParentCode = 35;
    private const int TraceStateCode = 36;

    public int MaxArgumentDataSize { get; init; } = Defaults.MaxArgumentDataSize;
    public bool IsCompact { get; } = isCompact;
    public override bool SupportsBinaryHeaders => true;

    public override RpcInboundMessage Read(
        ReadOnlyMemory<byte> data, RpcInboundMessage? previousMessage, out int readLength)
    {
        var reader = new MemoryReader(data);

        // CallTypeId, flags, and headerCount
        var prefix = reader.Remaining[0];
        reader.Advance(1);
        var callTypeId = (byte)(prefix & CallTypeIdMask);
        var headerCount = prefix >> HeaderCountShift;
        if (headerCount == ExtendedHeaderCount) {
            headerCount = reader.Remaining[0];
            reader.Advance(1);
            if (headerCount > MaxHeaderCount)
                throw Errors.SizeLimitExceeded();
        }

        // RelatedId
        var relatedId = unchecked((previousMessage?.RelatedId ?? 0) + reader.ReadVarInt64());

        // MethodRef
        RpcMethodRef methodRef;
        if ((prefix & SameMethodFlag) != 0) {
            if (previousMessage is null)
                throw Errors.Format("The first message in a frame must specify its method.");

            methodRef = previousMessage.MethodRef;
        }
        else if (IsCompact) {
            var hashCode = (int)reader.ReadUInt32();
            methodRef = ServerMethodResolver[hashCode]?.Ref ?? new RpcMethodRef(default, hashCode);
        }
        else {
            var utf8Name = reader.ReadLVarMemory(MaxMethodRefSize);
            methodRef = new RpcMethodRef(utf8Name);
            methodRef = ServerMethodResolver[methodRef]?.Ref
                ?? new RpcMethodRef(utf8Name.ToArray(), methodRef.HashCode);
        }

        // ArgumentData - zero-copy projection into the buffer
        var argumentData = (prefix & NoArgumentsFlag) == 0
            ? reader.ReadLVarMemory(MaxArgumentDataSize)
            : default;

        // Headers
        RpcHeader[]? headers = null;
        if (headerCount > 0) {
            headers = new RpcHeader[headerCount];
            for (var i = 0; i < headers.Length; i++)
                headers[i] = ReadHeader(ref reader);
        }

        readLength = reader.Offset;
        return new RpcInboundMessage(callTypeId, relatedId, methodRef, argumentData, headers);
    }

    public override void Write(
        ArrayPoolBuffer<byte> buffer, RpcOutboundMessage message, RpcOutboundMessage? previousMessage)
    {
        var headers = message.Headers ?? RpcHeadersExt.Empty;
        if (headers.Length > MaxHeaderCount)
            throw Errors.Format($"Header count must not exceed {MaxHeaderCount}.");
        if (message.CallTypeId > CallTypeIdMask)
            throw Errors.Format($"CallTypeId must not exceed {CallTypeIdMask}.");

        var argumentData = message.ArgumentData;
        if (argumentData.Length > MaxArgumentDataSize)
            throw Errors.SizeLimitExceeded();

        var methodRef = message.MethodDef.Ref;
        var isSameMethod = ReferenceEquals(message.MethodDef, previousMessage?.MethodDef);
        var utf8Name = IsCompact || isSameMethod ? default : methodRef.Utf8Name.Span;
        var prefixOffset = buffer.WrittenCount;
        var writer = new SpanWriter(buffer.GetSpan(MaxFixedPartSize + utf8Name.Length + argumentData.Length));

        // CallTypeId, flags, and headerCount; WriteArguments adds NoArgumentsFlag
        var hasExtendedHeaderCount = headers.Length >= ExtendedHeaderCount;
        writer.Remaining[0] = (byte)(message.CallTypeId
            | (isSameMethod ? SameMethodFlag : 0)
            | ((hasExtendedHeaderCount ? ExtendedHeaderCount : headers.Length) << HeaderCountShift));
        writer.Advance(1);
        if (hasExtendedHeaderCount) {
            writer.Remaining[0] = (byte)headers.Length;
            writer.Advance(1);
        }

        // RelatedId
        writer.WriteVarInt64(unchecked(message.RelatedId - (previousMessage?.RelatedId ?? 0)));

        // MethodRef
        if (isSameMethod) {
            // Intended: SameMethodFlag is all the reader needs
        }
        else if (IsCompact)
            writer.WriteUInt32((uint)methodRef.HashCode);
        else
            writer.WriteLVarSpan(utf8Name);

        // ArgumentData
        if (argumentData.IsEmpty) {
            buffer.Advance(writer.Position);
            WriteArguments(buffer, message, prefixOffset);
        }
        else {
            writer.WriteLVarSpan(argumentData.Span);
            buffer.Advance(writer.Position);
        }

        // Headers
        foreach (var header in headers)
            WriteHeader(buffer, header);
    }

    // Private methods

    private void WriteArguments(ArrayPoolBuffer<byte> buffer, RpcOutboundMessage message, int prefixOffset)
    {
        // The size is unknown until the arguments are written, so we reserve 1 byte for it
        // and shift the arguments if it needs more
        var sizeOffset = buffer.WrittenCount;
        buffer.GetSpan(1);
        buffer.Advance(1);

        var oldContext = RpcOutboundContext.Current;
        RpcOutboundContext.Current = message.Context;
        try {
            message.ArgumentListSerializer.Serialize(message.Arguments!, message.NeedsPolymorphism, buffer);
        }
        finally {
            RpcOutboundContext.Current = oldContext;
        }

        var size = buffer.WrittenCount - sizeOffset - 1;
        if (size > MaxArgumentDataSize)
            throw Errors.SizeLimitExceeded();

        if (size == 0) {
            buffer.Array[prefixOffset] |= NoArgumentsFlag;
            buffer.Position = sizeOffset;
            return;
        }
        if (size < 0x80) {
            buffer.Array[sizeOffset] = (byte)size;
            return;
        }

        var sizePrefix = (Span<byte>)stackalloc byte[5];
        sizePrefix = sizePrefix[..sizePrefix.WriteVarUInt32((uint)size)];
        var shift = sizePrefix.Length - 1;
        buffer.GetSpan(shift);
        buffer.Advance(shift);
        var span = buffer.Array.AsSpan(sizeOffset);
        span.Slice(1, size).CopyTo(span[sizePrefix.Length..]);
        sizePrefix.CopyTo(span);
    }

    // Key and value both start with a signed varint:
    // - Key: a non-negative one is the size of the UTF-8 name that follows, a negative one is ~(well-known header code)
    // - Value: a non-negative one is the size of the UTF-8 text that follows, a negative one is ~(size of the bytes).
    //   It's omitted when the code already determines it.

    private static RpcHeader ReadHeader(ref MemoryReader reader)
    {
        RpcHeaderKey key;
        var keySize = reader.ReadVarInt32();
        if (keySize < 0) {
            var code = ~keySize;
            switch (code) {
                case < HashCode:
                    return new RpcHeader(WellKnownRpcHeaders.Hash, ReadBytes(ref reader, code));
                case FixedSizeTraceParentCode:
                    return new RpcHeader(
                        WellKnownRpcHeaders.W3CTraceParent,
                        ReadBytes(ref reader, RpcActivityInjector.BinaryTraceParentSize));
                case HashCode:
                    key = WellKnownRpcHeaders.Hash;
                    break;
                case TraceParentCode:
                    key = WellKnownRpcHeaders.W3CTraceParent;
                    break;
                case TraceStateCode:
                    key = WellKnownRpcHeaders.W3CTraceState;
                    break;
                default:
                    throw Rpc.Internal.Errors.UnknownHeaderCode(code);
            }
        }
        else {
            if (keySize > MaxHeaderKeySize)
                throw Errors.SizeLimitExceeded();

            key = new RpcHeaderKey(reader.ReadMemory(keySize));
        }

        var valueSize = reader.ReadVarInt32();
        var isText = valueSize >= 0;
        if (!isText)
            valueSize = ~valueSize;
        if (valueSize > MaxHeaderSize)
            throw Errors.SizeLimitExceeded();

        return isText
            ? new RpcHeader(key, new ByteString(reader.ReadMemory(valueSize)).ToStringAsUtf8())
            : new RpcHeader(key, ReadBytes(ref reader, valueSize));
    }

    // The buffer is reused once the message is processed, so the bytes must be copied
    private static byte[] ReadBytes(ref MemoryReader reader, int size)
        => size == 0 ? ByteString.EmptyBytes : reader.ReadMemory(size).ToArray();

    private static void WriteHeader(ArrayPoolBuffer<byte> buffer, in RpcHeader header)
    {
        var isText = header.Format == DataFormat.Text;
        // The reader rejects a message with an oversized header, so the call would never complete
        if (header.Length > MaxHeaderSize)
            throw Errors.SizeLimitExceeded("Header");

#if !NETSTANDARD2_0
        var valueSize = isText ? EncodingExt.Utf8NoBom.GetByteCount(header.Text) : header.Length;
#else
        var utf8Text = isText ? EncodingExt.Utf8NoBom.GetBytes(header.AsText()) : null;
        var valueSize = utf8Text?.Length ?? header.Length;
#endif
        if (valueSize > MaxHeaderSize)
            throw Errors.SizeLimitExceeded("Header");

        var utf8Name = header.Key.Utf8Name.Span;
        var writer = new SpanWriter(buffer.GetSpan(MaxHeaderSizePrefixSize + utf8Name.Length + valueSize));

        // Key
        var code = GetCode(header, out var hasFixedSize);
        if (code >= 0)
            writer.WriteVarInt32(~code);
        else {
            if (utf8Name.Length > MaxHeaderKeySize)
                throw Errors.SizeLimitExceeded("Header");

            writer.WriteVarInt32(utf8Name.Length);
            utf8Name.CopyTo(writer.Remaining);
            writer.Advance(utf8Name.Length);
        }

        // Value
        if (!hasFixedSize)
            writer.WriteVarInt32(isText ? valueSize : ~valueSize);
        if (!isText)
            header.Bytes.CopyTo(writer.Remaining);
        else {
#if !NETSTANDARD2_0
            EncodingExt.Utf8NoBom.GetBytes(header.Text, writer.Remaining);
#else
            utf8Text.CopyTo(writer.Remaining);
#endif
        }
        writer.Advance(valueSize);
        buffer.Advance(writer.Position);
    }

    // Returns -1 if the header must be sent by its name. Names are compared by reference: this misses a key
    // that has a well-known name, but wasn't resolved to it, and the reader resolves such a key by its name.
    private static int GetCode(in RpcHeader header, out bool hasFixedSize)
    {
        var name = header.Key.Name;
        var isBytes = header.Format == DataFormat.Bytes;
        if (ReferenceEquals(name, WellKnownRpcHeaders.Hash.Name)) {
            hasFixedSize = isBytes && header.Length < HashCode;
            return hasFixedSize ? header.Length : HashCode;
        }
        if (ReferenceEquals(name, WellKnownRpcHeaders.W3CTraceParent.Name)) {
            hasFixedSize = isBytes && header.Length == RpcActivityInjector.BinaryTraceParentSize;
            return hasFixedSize ? FixedSizeTraceParentCode : TraceParentCode;
        }

        hasFixedSize = false;
        return ReferenceEquals(name, WellKnownRpcHeaders.W3CTraceState.Name) ? TraceStateCode : -1;
    }
}
