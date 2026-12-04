using MessagePack;
using SerializerFoundation;

namespace ActualLab.Collections.Internal;

public sealed class ImmutableBimapMessagePackFormatter<TWriteBuffer, TReadBuffer, TFrom, TTo>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ImmutableBimap<TFrom, TTo>?>
    where TWriteBuffer : struct, IWriteBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TReadBuffer : struct, IReadBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TFrom : notnull
    where TTo : notnull
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, IReadOnlyDictionary<TFrom, TTo>?> _forwardFormatter
        = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _forwardFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, IReadOnlyDictionary<TFrom, TTo>?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ImmutableBimap<TFrom, TTo>? value)
    {
        if (value is null) {
            buffer.WriteNil();
            return;
        }

        buffer.WriteArrayHeader(1);
        state.Enter();
        _forwardFormatter.Serialize(ref buffer, ref state, value.Forward);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ImmutableBimap<TFrom, TTo>? value)
    {
        if (buffer.TryReadNil()) {
            value = null;
            return;
        }

        var count = buffer.ReadArrayHeader(ref state);
        if (count != 1)
            throw new MessagePackSerializationException($"Expected 1 item for ImmutableBimap<,>, but got {count}.");

        var forward = default(IReadOnlyDictionary<TFrom, TTo>);
        state.Enter();
        _forwardFormatter.Deserialize(ref buffer, ref state, ref forward);
        state.Exit();
        value = new ImmutableBimap<TFrom, TTo>(forward!);
    }
}
