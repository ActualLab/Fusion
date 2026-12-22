using MessagePack;
using SerializerFoundation;

namespace ActualLab.Compliance.Internal;

/// <summary>
/// MessagePack formatter for <see cref="SanitizedString{TSanitizer}"/> - writes the value
/// as a <see cref="string"/>, masked while <see cref="Sanitization"/> is active.
/// </summary>
public sealed class SanitizedStringMessagePackFormatter<TWriteBuffer, TReadBuffer, TSanitizer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, SanitizedString<TSanitizer>>
    where TWriteBuffer : struct, IWriteBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TReadBuffer : struct, IReadBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TSanitizer : Sanitizer
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, SanitizedString<TSanitizer> value)
        => _stringFormatter.Serialize(ref buffer, ref state, value.ToString());

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref SanitizedString<TSanitizer> value)
    {
        var s = default(string);
        _stringFormatter.Deserialize(ref buffer, ref state, ref s);
        value = new(s!);
    }
}
