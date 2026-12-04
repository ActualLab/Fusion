using MessagePack;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// A MessagePack formatter for <see cref="JsonString"/>.
/// </summary>
public sealed partial class JsonStringMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, JsonString?>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, JsonString? value)
    {
        if (value is null)
            buffer.WriteNil();
        else
            _stringFormatter.Serialize(ref buffer, ref state, value.Value);
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref JsonString? value)
    {
        if (buffer.TryReadNil()) {
            value = null;
            return;
        }

        var s = default(string);
        _stringFormatter.Deserialize(ref buffer, ref state, ref s);
        value = new(s!);
    }
}
