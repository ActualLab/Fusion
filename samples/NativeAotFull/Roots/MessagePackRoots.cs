using ActualLab.Api;
using ActualLab.Api.Internal;
using ActualLab.Collections;
using ActualLab.Collections.Internal;
using ActualLab.Compliance;
using ActualLab.Compliance.Internal;
using ActualLab.Serialization.Internal;
using MessagePack;
using MessagePackFormatters = MessagePack.Formatters;

// MessagePack creates the formatter of a closed generic type like Option<int> or List<Moment> via MakeGenericType,
// which NativeAOT can't do, unless a formatter factory registered for that type creates it. ActualLab.Generators
// emits such a factory for assemblies that define ACTUALLAB_SERIALIZATION_ROOTS (see the project file), so
// Program.cs doesn't call Register: this class shows what the generated ActualLabMessagePackFormatterFactory does.
// PageRef<long> is a generic [MessagePackObject] type, so its formatter comes from ActualLab.Fusion.Ext.Contracts,
// which declares it with [MessagePackSerializable].
public sealed class MessagePackRoots : MessagePackFormatterFactory
{
    public static readonly MessagePackRoots Instance = new();

    public static void Register()
    {
        var factory = SourceGeneratedFormatterFactory.Instance;
        factory.RegisterHarvested<Option<int>>(Instance);
        factory.RegisterHarvested<Option<long>>(Instance); // PageRef<long>.After
        factory.RegisterHarvested<ApiArray<int>>(Instance);
        factory.RegisterHarvested<ApiOption<int>>(Instance);
        factory.RegisterHarvested<ApiNullable<int>>(Instance);
        factory.RegisterHarvested<ApiNullable8<long>>(Instance);
        factory.RegisterHarvested<SanitizedString<Sanitizers.Hidden>>(Instance);
        factory.RegisterHarvested<SanitizedString<CustomSanitizer>>(Instance);
        factory.RegisterHarvested<PropertyBag<CustomSchema>>(Instance);
        factory.RegisterHarvested<PropertyBagItem<CustomSchema>>(Instance);
        factory.RegisterHarvested<PropertyBagItem<CustomSchema>[]>(Instance);
        factory.RegisterHarvested<TypeDecoratingUniSerialized<CustomSchema, object>>(Instance);
        factory.RegisterHarvested<Moment[]>(Instance);
        factory.RegisterHarvested<List<int>>(Instance);
        factory.RegisterHarvested<List<Moment>>(Instance);
        factory.RegisterHarvested<Dictionary<string, Moment>>(Instance);
        factory.RegisterHarvested<int?>(Instance);
        factory.RegisterHarvested<Moment?>(Instance);
    }

    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
    {
        // ActualLab's formatters
        if (type == typeof(Option<int>))
            return new OptionMessagePackFormatter<TWriteBuffer, TReadBuffer, int>();
        if (type == typeof(Option<long>))
            return new OptionMessagePackFormatter<TWriteBuffer, TReadBuffer, long>();
        if (type == typeof(ApiArray<int>))
            return new ApiArrayMessagePackFormatter<TWriteBuffer, TReadBuffer, int>();
        if (type == typeof(ApiOption<int>))
            return new ApiOptionMessagePackFormatter<TWriteBuffer, TReadBuffer, int>();
        if (type == typeof(ApiNullable<int>))
            return new ApiNullableMessagePackFormatter<TWriteBuffer, TReadBuffer, int>();
        if (type == typeof(ApiNullable8<long>))
            return new ApiNullable8MessagePackFormatter<TWriteBuffer, TReadBuffer, long>();
        if (type == typeof(SanitizedString<Sanitizers.Hidden>))
            return new SanitizedStringMessagePackFormatter<TWriteBuffer, TReadBuffer, Sanitizers.Hidden>();
        if (type == typeof(SanitizedString<CustomSanitizer>))
            return new SanitizedStringMessagePackFormatter<TWriteBuffer, TReadBuffer, CustomSanitizer>();
        if (type == typeof(PropertyBag<CustomSchema>))
            return new PropertyBagMessagePackFormatter<TWriteBuffer, TReadBuffer, CustomSchema>();
        if (type == typeof(PropertyBagItem<CustomSchema>))
            return new PropertyBagItemMessagePackFormatter<TWriteBuffer, TReadBuffer, CustomSchema>();
        if (type == typeof(TypeDecoratingUniSerialized<CustomSchema, object>))
            return new TypeDecoratingUniSerializedMessagePackFormatter<
                TWriteBuffer, TReadBuffer, CustomSchema, object>();
        // MessagePack's own generic formatters
        if (type == typeof(PropertyBagItem<CustomSchema>[]))
            return new MessagePackFormatters.ArrayFormatter<TWriteBuffer, TReadBuffer, PropertyBagItem<CustomSchema>>();
        if (type == typeof(Moment[]))
            return new MessagePackFormatters.ArrayFormatter<TWriteBuffer, TReadBuffer, Moment>();
        if (type == typeof(List<int>))
            return new MessagePackFormatters.ListFormatter<TWriteBuffer, TReadBuffer, int>();
        if (type == typeof(List<Moment>))
            return new MessagePackFormatters.ListFormatter<TWriteBuffer, TReadBuffer, Moment>();
        if (type == typeof(Dictionary<string, Moment>))
            return new MessagePackFormatters.DictionaryFormatter<TWriteBuffer, TReadBuffer, string, Moment>(null);
        if (type == typeof(int?))
            return new MessagePackFormatters.NullableFormatter<TWriteBuffer, TReadBuffer, int>();
        if (type == typeof(Moment?))
            return new MessagePackFormatters.NullableFormatter<TWriteBuffer, TReadBuffer, Moment>();
        return null;
    }

    // Only the formatters of the netstandard builds of MessagePack's dependencies get here
    public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
        => null;
}
