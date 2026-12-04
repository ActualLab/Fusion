using MessagePack;

namespace ActualLab.Api.Internal;

/// <summary>
/// MessagePack formatter for <see cref="ApiArray{T}"/>.
/// </summary>
public sealed partial class ApiArrayMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ApiArray<T>>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, T> _formatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, T>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ApiArray<T> value)
    {
        if (value.IsEmpty) {
            buffer.WriteArrayHeader(0);
            return;
        }

        buffer.WriteArrayHeader(value.Count);
        state.Enter();
        foreach (var item in value.Items)
            _formatter.Serialize(ref buffer, ref state, item);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ApiArray<T> value)
    {
        // Nil is what an array-form MessagePackObject slot holds when the blob predates the property
        if (buffer.TryReadNil()) {
            value = ApiArray<T>.Empty;
            return;
        }

        var length = buffer.ReadArrayHeader(ref state);
        if (length == 0) {
            value = ApiArray<T>.Empty;
            return;
        }

        var array = new T[length];
        state.Enter();
        for (var i = 0; i < length; i++)
            _formatter.Deserialize(ref buffer, ref state, ref array[i]);
        state.Exit();
        value = new ApiArray<T>(array);
    }
}
