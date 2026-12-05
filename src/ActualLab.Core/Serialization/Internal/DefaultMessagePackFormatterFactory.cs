using ActualLab.Api.Internal;
using ActualLab.Collections.Internal;
using ActualLab.Compliance;
using ActualLab.Compliance.Internal;
using MessagePack;

namespace ActualLab.Serialization.Internal;

#pragma warning disable CA2255

/// <summary>
/// The MessagePack formatter factory of <see cref="MessagePackByteSerializer"/>: it passes every type
/// to <see cref="Factories"/>, which you can extend, e.g. with the factories of the types of your app.
/// </summary>
public sealed class DefaultMessagePackFormatterFactory : MessagePackFormatterFactory
{
    public static readonly DefaultMessagePackFormatterFactory Instance = new();

    // Set it before the first serialization: the resolvers cache every formatter they get
    public static IEnumerable<MessagePackFormatterFactory> Factories { get; set; } = [
        PrecompiledMessagePackFormatterFactory.Instance,
        GetMessagePackDefault(),
    ];

    private DefaultMessagePackFormatterFactory()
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

    // Protected/internal methods

    // MessagePack's source generator can't register a type-level [MessagePackFormatter] of a generic type
    // or of a type declared elsewhere, so these formatters are registered the way it registers its own ones.
    // Every chain built on MessagePackFormatterFactory.Default serves them then.
    [ModuleInitializer]
    internal static void RegisterFormatters()
    {
        var factory = SourceGeneratedFormatterFactory.Instance;
        factory.Register<Unit>(UnitMessagePackFormatterFactory.Instance);
        factory.RegisterOpenGeneric(typeof(Option<>), typeof(OptionMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(ApiArray<>), typeof(ApiArrayMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(ApiList<>), typeof(ApiListMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(ApiSet<>), typeof(ApiSetMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(ApiMap<,>), typeof(ApiMapMessagePackFormatter<,,,>));
        factory.RegisterOpenGeneric(typeof(Box<>), typeof(BoxMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(MutableBox<>), typeof(MutableBoxMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(Result<>), typeof(ResultMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(UniSerialized<>), typeof(UniSerializedMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(
            typeof(TypeDecoratingUniSerialized<,>), typeof(TypeDecoratingUniSerializedMessagePackFormatter<,,,>));
        factory.RegisterOpenGeneric(typeof(PropertyBag<>), typeof(PropertyBagMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(PropertyBagItem<>), typeof(PropertyBagItemMessagePackFormatter<,,>));
        factory.RegisterOpenGeneric(typeof(ImmutableBimap<,>), typeof(ImmutableBimapMessagePackFormatter<,,,>));
        factory.RegisterOpenGeneric(typeof(SanitizedString<>), typeof(SanitizedStringMessagePackFormatter<,,>));
    }

    // Private methods

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "We assume serializable types are fully preserved")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "We assume MessagePack formatters are preserved")]
    private static MessagePackFormatterFactory GetMessagePackDefault()
        => Default;
}
