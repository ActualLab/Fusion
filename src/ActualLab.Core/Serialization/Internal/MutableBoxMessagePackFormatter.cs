using MessagePack;

namespace ActualLab.Serialization.Internal;

public sealed partial class MutableBoxMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, MutableBox<T>?>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, T> _formatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, T>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, MutableBox<T>? value)
    {
        if (value is null) {
            buffer.WriteNil();
            return;
        }

        buffer.WriteArrayHeader(1);
        state.Enter();
        _formatter.Serialize(ref buffer, ref state, value.Value);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref MutableBox<T>? value)
    {
        if (buffer.TryReadNil()) {
            value = null;
            return;
        }

        var count = buffer.ReadArrayHeader(ref state);
        if (count != 1)
            throw new MessagePackSerializationException($"Expected 1 item for MutableBox<>, but got {count}.");

        var item = default(T)!;
        state.Enter();
        _formatter.Deserialize(ref buffer, ref state, ref item);
        state.Exit();
        value = new MutableBox<T>(item);
    }
}
