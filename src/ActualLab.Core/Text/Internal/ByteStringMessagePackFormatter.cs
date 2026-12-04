using MessagePack;

namespace ActualLab.Text.Internal;

/// <summary>
/// MessagePack formatter for <see cref="ByteString"/>.
/// </summary>
public sealed partial class ByteStringMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ByteString>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, ReadOnlyMemory<byte>> _bytesFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _bytesFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, ReadOnlyMemory<byte>>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ByteString value)
        => _bytesFormatter.Serialize(ref buffer, ref state, value.Bytes);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ByteString value)
    {
        var bytes = default(ReadOnlyMemory<byte>);
        _bytesFormatter.Deserialize(ref buffer, ref state, ref bytes);
        value = new(bytes);
    }
}
