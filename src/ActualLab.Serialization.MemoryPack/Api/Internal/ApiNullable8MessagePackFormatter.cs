using MessagePack;
using SerializerFoundation;

namespace ActualLab.Api.Internal;

/// <summary>
/// MessagePack formatter for <see cref="ApiNullable8{T}"/>.
/// </summary>
public sealed class ApiNullable8MessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ApiNullable8<T>>
    where TWriteBuffer : struct, IWriteBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TReadBuffer : struct, IReadBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where T : struct
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, T> _formatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, T>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ApiNullable8<T> value)
    {
        if (!value.HasValue)
            buffer.WriteNil();
        else
            _formatter.Serialize(ref buffer, ref state, value.ValueOrDefault);
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ApiNullable8<T> value)
    {
        if (buffer.TryReadNil()) {
            value = default;
            return;
        }

        var item = default(T);
        _formatter.Deserialize(ref buffer, ref state, ref item);
        value = item;
    }
}
