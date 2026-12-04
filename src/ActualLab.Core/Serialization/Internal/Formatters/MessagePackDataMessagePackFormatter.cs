using MessagePack;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// A MessagePack formatter for <see cref="MessagePackData"/>.
/// </summary>
public sealed partial class MessagePackDataMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, MessagePackData>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, byte[]?> _bytesFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _bytesFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, byte[]?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, MessagePackData value)
        => _bytesFormatter.Serialize(ref buffer, ref state, value.Data);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref MessagePackData value)
    {
        var data = default(byte[]);
        _bytesFormatter.Deserialize(ref buffer, ref state, ref data);
        value = new(data!);
    }
}
