using MessagePack;
using MessagePack.Formatters;
using SerializerFoundation;

namespace ActualLab.Api.Internal;

// MessagePack serves the collection types it finds only if they have no [DataContract],
// so these delegate to its own collection formatters, keeping the wire format of a list, a set and a map

/// <summary>
/// MessagePack formatter for <see cref="ApiList{T}"/>.
/// </summary>
public sealed partial class ApiListMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ApiList<T>?>
{
    private readonly GenericCollectionFormatter<TWriteBuffer, TReadBuffer, T, ApiList<T>> _formatter = new();

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter.Initialize(resolver);

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ApiList<T>? value)
        => _formatter.Serialize(ref buffer, ref state, value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ApiList<T>? value)
        => _formatter.Deserialize(ref buffer, ref state, ref value);
}

/// <summary>
/// MessagePack formatter for <see cref="ApiSet{T}"/>.
/// </summary>
public sealed partial class ApiSetMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ApiSet<T>?>
{
    private readonly GenericCollectionFormatter<TWriteBuffer, TReadBuffer, T, ApiSet<T>> _formatter = new();

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter.Initialize(resolver);

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ApiSet<T>? value)
        => _formatter.Serialize(ref buffer, ref state, value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ApiSet<T>? value)
        => _formatter.Deserialize(ref buffer, ref state, ref value);
}

/// <summary>
/// MessagePack formatter for <see cref="ApiMap{TKey,TValue}"/>.
/// </summary>
public sealed class ApiMapMessagePackFormatter<TWriteBuffer, TReadBuffer, TKey, TValue>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, ApiMap<TKey, TValue>?>
    where TWriteBuffer : struct, IWriteBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TReadBuffer : struct, IReadBuffer
#if NET9_0_OR_GREATER
    , allows ref struct
#endif
    where TKey : notnull
{
    private readonly GenericDictionaryFormatter<TWriteBuffer, TReadBuffer, TKey, TValue, ApiMap<TKey, TValue>> _formatter
        = new();

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter.Initialize(resolver);

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, ApiMap<TKey, TValue>? value)
        => _formatter.Serialize(ref buffer, ref state, value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref ApiMap<TKey, TValue>? value)
        => _formatter.Deserialize(ref buffer, ref state, ref value);
}
