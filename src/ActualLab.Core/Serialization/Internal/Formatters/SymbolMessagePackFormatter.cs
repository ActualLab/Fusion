using MessagePack;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// A MessagePack formatter for <see cref="HostId"/>.
/// </summary>
public sealed partial class HostIdMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, HostId?>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, HostId? value)
    {
        if (ReferenceEquals(value, null))
            buffer.WriteNil();
        else
            _stringFormatter.Serialize(ref buffer, ref state, value.Id);
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref HostId? value)
    {
        if (buffer.TryReadNil()) {
            value = null;
            return;
        }

        var id = default(string);
        _stringFormatter.Deserialize(ref buffer, ref state, ref id);
        value = new(id!);
    }
}
