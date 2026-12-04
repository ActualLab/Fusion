using MessagePack;

namespace ActualLab.Text.Internal;

/// <summary>
/// MessagePack formatter for <see cref="Symbol"/>.
/// </summary>
public sealed partial class SymbolMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Symbol>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Symbol value)
        => _stringFormatter.Serialize(ref buffer, ref state, value.Value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Symbol value)
    {
        var s = default(string);
        _stringFormatter.Deserialize(ref buffer, ref state, ref s);
        value = new(s!);
    }
}
