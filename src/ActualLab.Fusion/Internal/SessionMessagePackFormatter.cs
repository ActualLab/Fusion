using MessagePack;

namespace ActualLab.Fusion.Internal;

/// <summary>
/// A MessagePack formatter that serializes <see cref="Session"/> as its string identifier.
/// </summary>
public sealed partial class SessionMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Session?>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Session? value)
    {
        if (ReferenceEquals(value, null))
            buffer.WriteNil();
        else
            _stringFormatter.Serialize(ref buffer, ref state, value.Id);
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Session? value)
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
