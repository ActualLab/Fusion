using ActualLab.Internal;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization.Internal;

namespace ActualLab.Rpc.Serialization;

#pragma warning disable MA0069

/// <summary>
/// V3 JSON-based text message serializer that uses <see cref="Internal.JsonRpcMessage"/> for the message envelope.
/// </summary>
public class RpcTextMessageSerializerV3(RpcPeer peer) : RpcTextMessageSerializer(peer)
{
    private static readonly byte Delimiter = (byte)'\n';

    public const int MaxMethodRefSize = RpcMethodRef.MaxUtf8NameLength;
    public const int MaxHeaderCount = 31;
    public const int MaxHeaderKeySize = byte.MaxValue;
    public const int MaxHeaderValueSize = RpcByteMessageSerializer.MaxHeaderSize;
    public const int MaxJsonEncodedByteExpansion = 6;
    public const int MaxEnvelopeSyntaxSize = 259;
    public const int MaxEnvelopeSize = MaxEnvelopeSyntaxSize
        + MaxJsonEncodedByteExpansion
        * (MaxMethodRefSize + MaxHeaderCount * (MaxHeaderKeySize + MaxHeaderValueSize)); // 244,297

    public int MaxArgumentDataSize { get; init; } = Defaults.MaxArgumentDataSize;
    protected virtual int EnvelopeSizeLimit => MaxEnvelopeSize;

    public static int GetMaxMessageSize(int maxArgumentDataSize)
        => checked(MaxEnvelopeSize + 1 + maxArgumentDataSize);

    public override RpcInboundMessage Read(
        ReadOnlyMemory<byte> data, RpcInboundMessage? previousMessage, out int readLength)
    {
        var isTruncated = data.Length > EnvelopeSizeLimit;
        var reader = new Utf8JsonReader(isTruncated ? data.Span[..EnvelopeSizeLimit] : data.Span);
        (byte, long, string, RpcHeader[]?) envelope;
        try {
            envelope = ReadEnvelope(ref reader);
        }
        catch (JsonException) when (isTruncated) {
            throw Errors.SizeLimitExceeded();
        }

        var (callTypeId, relatedId, method, headers) = envelope;

        var methodRef = ServerMethodResolver[method]?.Ref ?? new RpcMethodRef(method);

        var tail = data.Slice((int)reader.BytesConsumed).Span;
        if (tail[0] == Delimiter)
            tail = tail[1..];
        if (tail.Length > MaxArgumentDataSize)
            throw Errors.SizeLimitExceeded();

        var argumentData = (ReadOnlyMemory<byte>)tail.ToArray();
        readLength = data.Length;
        return new RpcInboundMessage(
            callTypeId,
            relatedId,
            methodRef,
            argumentData,
            headers);
    }

    public override void Write(
        ArrayPoolBuffer<byte> buffer, RpcOutboundMessage message, RpcOutboundMessage? previousMessage)
    {
        ValidateOutboundEnvelope(message);
        var messageStartOffset = buffer.WrittenCount;

        // ArrayPoolBuffer<byte> implements IBufferWriter<byte>
        var writer = new Utf8JsonWriter(buffer);
        WriteEnvelope(writer, message);
        writer.Flush();
        if (buffer.WrittenCount - messageStartOffset > EnvelopeSizeLimit) {
            buffer.Position = messageStartOffset;
            throw Errors.SizeLimitExceeded();
        }

        // Write delimiter + arguments (zero-copy into the provided buffer)
        var startOffset = buffer.WrittenCount;
        buffer.GetSpan(1)[0] = Delimiter;
        buffer.Advance(1);
        var argsStartOffset = buffer.WrittenCount;

        var argumentData = message.ArgumentData;
        if (!argumentData.IsEmpty) {
            if (argumentData.Length > MaxArgumentDataSize)
                throw Errors.SizeLimitExceeded();
            var span = buffer.GetSpan(argumentData.Length);
            argumentData.Span.CopyTo(span);
            buffer.Advance(argumentData.Length);
        }
        else {
            // Set context for types that need it during serialization (e.g., RpcStream)
            var oldContext = RpcOutboundContext.Current;
            RpcOutboundContext.Current = message.Context;
            try {
                message.ArgumentListSerializer.Serialize(message.Arguments!, message.NeedsPolymorphism, buffer);
            }
            finally {
                RpcOutboundContext.Current = oldContext;
            }
            if (buffer.WrittenCount - argsStartOffset > MaxArgumentDataSize) {
                buffer.Position = startOffset;
                throw Errors.SizeLimitExceeded();
            }
        }
    }

    // Protected methods

    protected virtual (byte CallTypeId, long RelatedId, string Method, RpcHeader[]? Headers) ReadEnvelope(
        ref Utf8JsonReader reader)
    {
        var m = (JsonRpcMessage)JsonSerializer
            .Deserialize(ref reader, typeof(JsonRpcMessage), JsonRpcMessageContext.Default)!;
        ValidateInboundEnvelope(m);
        return (m.CallType, m.RelatedId, m.Method ?? "", m.ParseHeaders());
    }

    protected virtual void WriteEnvelope(Utf8JsonWriter writer, RpcOutboundMessage message)
        => JsonSerializer.Serialize(
            writer, new JsonRpcMessage(message), typeof(JsonRpcMessage), JsonRpcMessageContext.Default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static bool IsUtf8SizeExceeded(string value, int maxSize)
        => value.Length > maxSize / 3
            && (value.Length > maxSize || EncodingExt.Utf8NoBom.GetByteCount(value) > maxSize);

    protected void ValidateHeader(in RpcHeader header)
    {
        var isValueSizeExceeded = SupportsBinaryHeaders && header.Format == DataFormat.Bytes
            ? header.Length > MaxHeaderValueSize
            : IsUtf8SizeExceeded(header.AsText(), MaxHeaderValueSize);
        if (isValueSizeExceeded || header.Key.Utf8Name.Length > MaxHeaderKeySize)
            throw Errors.SizeLimitExceeded();
    }

    // Private methods

    private static void ValidateInboundEnvelope(JsonRpcMessage message)
    {
        if (IsUtf8SizeExceeded(message.Method ?? "", MaxMethodRefSize))
            throw Errors.SizeLimitExceeded();

        var headers = message.Headers;
        if (headers is null)
            return;
        if ((headers.Count & 1) != 0 || headers.Count > 2 * MaxHeaderCount)
            throw Errors.SizeLimitExceeded();
        for (var i = 0; i < headers.Count; i += 2) {
            if (IsUtf8SizeExceeded(headers[i], MaxHeaderKeySize)
                || IsUtf8SizeExceeded(headers[i + 1], MaxHeaderValueSize))
                throw Errors.SizeLimitExceeded();
        }
    }

    private void ValidateOutboundEnvelope(RpcOutboundMessage message)
    {
        if (message.MethodDef.Ref.Utf8Name.Length > MaxMethodRefSize)
            throw Errors.SizeLimitExceeded();

        var headers = message.Headers;
        if (headers is null)
            return;
        if (headers.Length > MaxHeaderCount)
            throw Errors.SizeLimitExceeded();
        foreach (var header in headers)
            ValidateHeader(header);
    }
}
