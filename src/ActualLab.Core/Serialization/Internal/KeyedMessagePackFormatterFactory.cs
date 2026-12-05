using MessagePack;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// The formatter factory of keyed MessagePack: like <see cref="DefaultMessagePackFormatterFactory"/>, but the
/// [MessagePackObject] / [DataContract] types <see cref="StringKeyMessagePackFormatterFactory"/> accepts are
/// serialized as string-keyed maps, so a peer can read them without knowing their [Key(N)] layout.
/// </summary>
public sealed class KeyedMessagePackFormatterFactory : MessagePackFormatterFactory
{
    public static readonly KeyedMessagePackFormatterFactory Instance = new();

    // Set it before the first serialization: the resolvers cache every formatter they get
    // Mapped types keep their own formatters here too, so StringKey's map layout doesn't claim them
    public static IEnumerable<MessagePackFormatterFactory> Factories { get; set; } = [
        PrecompiledMessagePackFormatterFactory.Instance,
        StringKeyMessagePackFormatterFactory.Instance,
        DefaultMessagePackFormatterFactory.Instance,
    ];

    private KeyedMessagePackFormatterFactory()
    { }

#if NET9_0_OR_GREATER
    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
    {
        foreach (var factory in Factories)
            if (factory.CreateFormatter<TWriteBuffer, TReadBuffer>(type) is { } formatter)
                return formatter;

        return null;
    }
#endif

    public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
    {
        foreach (var factory in Factories)
            if (factory.CreateFormatter(writeBufferType, readBufferType, valueType) is { } formatter)
                return formatter;

        return null;
    }
}
