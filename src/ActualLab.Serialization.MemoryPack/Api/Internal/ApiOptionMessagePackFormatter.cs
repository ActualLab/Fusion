using MessagePack;

namespace ActualLab.Api.Internal;

/// <summary>
/// MessagePack formatter for <see cref="ApiOption{T}"/>.
/// </summary>
public sealed partial class ApiOptionMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ApiOption<T>>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, T> _formatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, T>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ApiOption<T> value)
    {
        if (!value.HasValue) {
            buffer.WriteArrayHeader(0);
            return;
        }

        buffer.WriteArrayHeader(1);
        state.Enter();
        _formatter.Serialize(ref buffer, ref state, value.ValueOrDefault!);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ApiOption<T> value)
    {
        if (buffer.TryReadNil()) {
            value = default;
            return;
        }

        var count = buffer.ReadArrayHeader(ref state);
        if (count == 0) {
            value = default;
            return;
        }
        if (count != 1)
            throw new MessagePackSerializationException($"Expected 0 or 1 items, but got {count}.");

        var item = default(T)!;
        state.Enter();
        _formatter.Deserialize(ref buffer, ref state, ref item);
        state.Exit();
        value = item;
    }
}
