using ActualLab.Compression;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Rpc.Compression;

/// <summary>
/// Compresses a connection's outbound frames and applies the reset policy.
/// Exists only when the wire format compresses the outbound direction.
/// </summary>
/// <remarks>
/// A frame is <c>[int32 length|flags][body]</c> - the two flags ride in the header word's top
/// bits rather than in a byte of their own, so a stored frame needs no buffer and no copy: its
/// header is written straight into the length prefix the transport already reserved.
/// Only the transport's writer loop calls this, so it isn't thread-safe.
/// </remarks>
public sealed class RpcFrameEncoder(
    ByteEncoder encoder,
    RpcCompressionOptions settings,
    int bufferSize,
    int maxBufferSize
    ) : IDisposable
{
    private const int Int32Size = sizeof(int);

    private readonly ArrayPoolBuffer<byte> _buffer = new(ArrayPools.SharedBytePool, bufferSize, mustClear: false);
    private long _bytesSinceReset;
    private int _framesSinceReset;
    private bool _isFirstFrameEncoded;

    public RpcCompressionOptions Settings { get; } = settings;

    public void Dispose()
    {
        encoder.Dispose();
        _buffer.Dispose();
    }

    // frame is [int32 length placeholder][payload]; the result is [int32 length|flags][body]
    public ReadOnlyMemory<byte> Encode(Memory<byte> frame)
    {
        var payload = frame.Span[Int32Size..];
        // Stored vs. compressed has to be decided before the codec sees the bytes: feeding them in
        // and then sending the frame stored would advance our dictionary but not the peer's.
        // The first frame carries the handshake with the reconnect secret. The secret must not share
        // the compression context with other data, otherwise the frame sizes may expose it.
        var mustCompress = _isFirstFrameEncoded && payload.Length >= Settings.MinCompressedFrameSize;
        _isFirstFrameEncoded = true;
        var flags = 0;
        if (mustCompress && (_framesSinceReset >= Settings.ContextResetFrames
            || _bytesSinceReset >= Settings.ContextResetBytes)) {
            encoder.Reset();
            _bytesSinceReset = 0;
            _framesSinceReset = 0;
            flags = RpcFrameCodec.ContextResetFrameFlag;
        }

        if (!mustCompress) {
            // Zero-copy: the payload stays where the serializer wrote it
            frame.Span.WriteLittleEndian(payload.Length | flags);
            return frame;
        }

        _buffer.Renew(maxBufferSize);
        _buffer.GetSpan(Int32Size);
        _buffer.Advance(Int32Size);
        encoder.Encode(payload, _buffer);
        _bytesSinceReset += payload.Length;
        _framesSinceReset++;

        var length = _buffer.WrittenCount - Int32Size;
        _buffer.Array.AsSpan().WriteLittleEndian(length | flags | RpcFrameCodec.CompressedFrameFlag);
        return _buffer.WritableWrittenMemory;
    }

    // A compressed frame can come out larger than its input, so the sender caps what it feeds in.
    // The bound comes from the codec: worst-case expansion is a property of its block geometry,
    // not a constant, so a fixed allowance would be wrong for any codec but one.
    public int GetMaxPayloadSize(int maxFrameSize)
        => encoder.GetMaxSourceLength(maxFrameSize);
}
