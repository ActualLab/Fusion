using ActualLab.Collections.Internal;
using MessagePack;
using SerializerFoundation;

namespace ActualLab.Serialization.Internal;

// RawItems is [Obsolete] to keep it out of normal use - a serializer is exactly who it exists for
#pragma warning disable CS0618

/// <summary>
/// A MessagePack formatter for <see cref="PropertyBag{TSchema}"/>.
/// </summary>
public sealed class PropertyBagMessagePackFormatter<TWriteBuffer, TReadBuffer, TSchema>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, PropertyBag<TSchema>>
    where TWriteBuffer : struct, IWriteBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TReadBuffer : struct, IReadBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TSchema : TypeSchema
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, PropertyBagItem<TSchema>[]?> _itemsFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _itemsFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, PropertyBagItem<TSchema>[]?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, PropertyBag<TSchema> value)
    {
        buffer.WriteArrayHeader(1);
        state.Enter();
        _itemsFormatter.Serialize(ref buffer, ref state, value.RawItems);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref PropertyBag<TSchema> value)
    {
        if (buffer.TryReadNil()) {
            value = default;
            return;
        }

        var rawItems = default(PropertyBagItem<TSchema>[]);
        var count = buffer.ReadArrayHeader(ref state);
        state.Enter();
        for (var i = 0; i < count; i++) {
            if (i == 0)
                _itemsFormatter.Deserialize(ref buffer, ref state, ref rawItems);
            else
                buffer.Skip();
        }
        state.Exit();
        value = new PropertyBag<TSchema>(rawItems);
    }
}
