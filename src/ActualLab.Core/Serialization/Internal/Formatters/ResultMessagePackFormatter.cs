using MessagePack;

namespace ActualLab.Serialization.Internal;

public sealed partial class ResultMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Result<T>>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, T> _valueFormatter = null!;
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, ExceptionInfo?> _exceptionInfoFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
    {
        _valueFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, T>();
        _exceptionInfoFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, ExceptionInfo?>();
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Result<T> value)
    {
        buffer.WriteArrayHeader(2);
        state.Enter();
        _valueFormatter.Serialize(ref buffer, ref state, value.ValueOrDefault!);
        _exceptionInfoFormatter.Serialize(ref buffer, ref state, value.ExceptionInfo);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Result<T> value)
    {
        if (buffer.TryReadNil()) {
            value = default;
            return;
        }

        var count = buffer.ReadArrayHeader(ref state);
        if (count != 2)
            throw new MessagePackSerializationException($"Expected 2 items for Result<>, but got {count}.");

        var item = default(T)!;
        var exceptionInfo = default(ExceptionInfo?);
        state.Enter();
        _valueFormatter.Deserialize(ref buffer, ref state, ref item);
        _exceptionInfoFormatter.Deserialize(ref buffer, ref state, ref exceptionInfo);
        state.Exit();
        value = new Result<T>(item, exceptionInfo);
    }
}
