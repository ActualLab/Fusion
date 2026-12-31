using System.Text;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc.Serialization;

// previousMessage is the previous message in the same frame. It's null for the first one,
// and always null for text formats and the ones with PersistsMessageSize = true.

/// <summary>
/// Delegate that reads an <see cref="RpcInboundMessage"/> from serialized byte data.
/// </summary>
public delegate RpcInboundMessage RpcMessageSerializerReadFunc(
    ReadOnlyMemory<byte> data, RpcInboundMessage? previousMessage, out int readLength);

/// <summary>
/// Delegate that writes an <see cref="RpcOutboundMessage"/> into a byte buffer.
/// </summary>
public delegate void RpcMessageSerializerWriteFunc(
    ArrayPoolBuffer<byte> buffer, RpcOutboundMessage message, RpcOutboundMessage? previousMessage);

/// <summary>
/// Base class for serializers that read and write complete RPC messages including headers and arguments.
/// </summary>
public abstract class RpcMessageSerializer(RpcPeer peer)
{
    // Delegates for ReadXxx and WriteXxx

    [ThreadStatic] private static Encoder? _utf8Encoder;
    [ThreadStatic] private static Decoder? _utf8Decoder;
    [ThreadStatic] private static ArrayPoolBuffer<byte>? _utf8EncodeBuffer;
    [ThreadStatic] private static ArrayPoolBuffer<char>? _utf8DecodeBuffer;

    public static int Utf8BufferCapacity { get; set; } = 512; // In bytes and characters, used only for header values
    public static int Utf8BufferReplaceCapacity { get; set; } = 8192; // In bytes and characters, used only for header values

    protected RpcMethodResolver ServerMethodResolver {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Peer.ServerMethodResolver;
    }

    public RpcPeer Peer { get; } = peer;
    public virtual bool PersistsMessageSize => false;
    // If false, binary headers are sent as RpcHeader.AsText(), and the receiver gets text headers
    public virtual bool SupportsBinaryHeaders => false;
    public RpcMessageSerializerReadFunc ReadFunc => field ??= Read;
    public RpcMessageSerializerWriteFunc WriteFunc => field ??= Write;

    public abstract RpcInboundMessage Read(
        ReadOnlyMemory<byte> data, RpcInboundMessage? previousMessage, out int readLength);
    public abstract void Write(
        ArrayPoolBuffer<byte> buffer, RpcOutboundMessage message, RpcOutboundMessage? previousMessage);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static Encoder GetUtf8Encoder()
        => _utf8Encoder ??= EncodingExt.Utf8NoBom.GetEncoder();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static Decoder GetUtf8Decoder()
        => _utf8Decoder ??= EncodingExt.Utf8NoBom.GetDecoder();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static ArrayPoolBuffer<byte> GetUtf8EncodeBuffer()
        => ArrayPoolBuffer<byte>.NewOrRenew(ref _utf8EncodeBuffer, Utf8BufferCapacity, Utf8BufferReplaceCapacity, false);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static ArrayPoolBuffer<char> GetUtf8DecodeBuffer()
        => ArrayPoolBuffer<char>.NewOrRenew(ref _utf8DecodeBuffer, Utf8BufferCapacity, Utf8BufferReplaceCapacity, false);
}
