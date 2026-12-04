using ActualLab.Collections.Internal;
using MessagePack;
using SerializerFoundation;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// A MessagePack formatter for <see cref="PropertyBagItem{TSchema}"/>.
/// </summary>
public sealed class PropertyBagItemMessagePackFormatter<TWriteBuffer, TReadBuffer, TSchema>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, PropertyBagItem<TSchema>>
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
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _keyFormatter = null!;
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, TypeDecoratingUniSerialized<TSchema, object>>
        _serializedFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
    {
        _keyFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();
        _serializedFormatter = resolver
            .GetFormatter<TWriteBuffer, TReadBuffer, TypeDecoratingUniSerialized<TSchema, object>>();
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, PropertyBagItem<TSchema> value)
    {
        buffer.WriteArrayHeader(2);
        state.Enter();
        _keyFormatter.Serialize(ref buffer, ref state, value.Key);
        _serializedFormatter.Serialize(ref buffer, ref state, value.Serialized);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref PropertyBagItem<TSchema> value)
    {
        if (buffer.TryReadNil()) {
            value = default;
            return;
        }

        var key = default(string);
        var serialized = default(TypeDecoratingUniSerialized<TSchema, object>);
        var count = buffer.ReadArrayHeader(ref state);
        state.Enter();
        for (var i = 0; i < count; i++) {
            switch (i) {
            case 0:
                _keyFormatter.Deserialize(ref buffer, ref state, ref key);
                break;
            case 1:
                _serializedFormatter.Deserialize(ref buffer, ref state, ref serialized);
                break;
            default:
                buffer.Skip();
                break;
            }
        }
        state.Exit();
        value = new PropertyBagItem<TSchema>(key!, serialized);
    }
}
