using MessagePack;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// A MessagePack formatter for <see cref="Unit"/>.
/// </summary>
public sealed partial class UnitMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Unit>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    { }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Unit value)
        => buffer.WriteNil();

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Unit value)
    {
        if (!buffer.TryReadNil())
            throw new MessagePackSerializationException("Expected nil for Unit.");

        value = default;
    }
}

/// <summary>
/// The MessagePack formatter factory of <see cref="Unit"/>, which is declared in another assembly.
/// </summary>
public sealed class UnitMessagePackFormatterFactory : MessagePackFormatterFactory
{
    public static readonly UnitMessagePackFormatterFactory Instance = new();

#if NET9_0_OR_GREATER
    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
        => type == typeof(Unit) ? new UnitMessagePackFormatter<TWriteBuffer, TReadBuffer>() : null;
#endif

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "UnitMessagePackFormatter is preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "UnitMessagePackFormatter is preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "UnitMessagePackFormatter is preserved")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "UnitMessagePackFormatter is preserved")]
    public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
    {
        if (valueType != typeof(Unit))
            return null;

        var formatterType = typeof(UnitMessagePackFormatter<,>).MakeGenericType(writeBufferType, readBufferType);
        return Activator.CreateInstance(formatterType);
    }
}
