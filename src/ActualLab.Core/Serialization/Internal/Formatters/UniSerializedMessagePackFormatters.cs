using MessagePack;
using SerializerFoundation;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// A MessagePack formatter for <see cref="UniSerialized{T}"/>: a single-item array holding
/// the value serialized by the current MessagePack serializer.
/// </summary>
public sealed partial class UniSerializedMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, UniSerialized<T>>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    { }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, UniSerialized<T> value)
        => UniSerializedMessagePackFormat.Write(ref buffer, GetSerializer(), value.Value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref UniSerialized<T> value)
        => value = UniSerializedMessagePackFormat.TryRead(ref buffer, ref state, GetSerializer(), out T v)
            ? new UniSerialized<T> { Value = v }
            : default;

    private static IByteSerializer GetSerializer()
        => ByteSerializer.GetCurrent<MessagePackByteSerializer>();
}

/// <summary>
/// A MessagePack formatter for <see cref="TypeDecoratingUniSerialized{TSchema,T}"/>: a single-item array
/// holding the value serialized by the type-decorating counterpart of the current MessagePack serializer.
/// </summary>
public sealed class TypeDecoratingUniSerializedMessagePackFormatter<TWriteBuffer, TReadBuffer, TSchema, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, TypeDecoratingUniSerialized<TSchema, T>>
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
    public void Initialize(MessagePackFormatterResolver resolver)
    { }

    public void Serialize(
        ref TWriteBuffer buffer,
        ref SerializeState state,
        TypeDecoratingUniSerialized<TSchema, T> value)
        => UniSerializedMessagePackFormat.Write(ref buffer, GetSerializer(), value.Value);

    public void Deserialize(
        ref TReadBuffer buffer,
        ref DeserializeState state,
        ref TypeDecoratingUniSerialized<TSchema, T> value)
        => value = UniSerializedMessagePackFormat.TryRead(ref buffer, ref state, GetSerializer(), out T v)
            ? new TypeDecoratingUniSerialized<TSchema, T> { Value = v }
            : default;

    private static IByteSerializer GetSerializer()
    {
        var serializer = ByteSerializer.GetCurrent<MessagePackByteSerializer>();
        return TypeSchema<TSchema>.GetTypeDecoratingSerializer(serializer, SerializerKind.MessagePack);
    }
}

/// <summary>
/// The envelope <see cref="UniSerializedMessagePackFormatter{TWriteBuffer,TReadBuffer,T}"/>
/// and its type-decorating variant share.
/// </summary>
public static class UniSerializedMessagePackFormat
{
    public static void Write<TWriteBuffer, T>(ref TWriteBuffer buffer, IByteSerializer serializer, T value)
        where TWriteBuffer : struct, IWriteBuffer
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        using var data = serializer.Write(value, typeof(T));
        buffer.WriteArrayHeader(1);
        buffer.WriteBinary(data.WrittenSpan);
    }

    public static bool TryRead<TReadBuffer, T>(
        ref TReadBuffer buffer,
        ref DeserializeState state,
        IByteSerializer serializer,
        out T value)
        where TReadBuffer : struct, IReadBuffer
#if NET9_0_OR_GREATER
        , allows ref struct
#endif
    {
        value = default!;
        if (buffer.TryReadNil())
            return false;

        var count = buffer.ReadArrayHeader(ref state);
        for (var i = 0; i < count; i++) {
            if (i != 0) {
                buffer.Skip();
                continue;
            }
            if (buffer.TryReadNil())
                continue;

            // Every envelope starts a new deserialization, so MessagePack's own depth limit starts over
            RuntimeHelpers.EnsureSufficientExecutionStack();
            var bytes = buffer.ReadBinary();
            value = (T)serializer.Read(bytes, typeof(T), out _)!;
        }
        return true;
    }
}
