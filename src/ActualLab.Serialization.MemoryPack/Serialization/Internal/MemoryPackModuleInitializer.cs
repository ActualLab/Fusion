using ActualLab.Api.Internal;
using ActualLab.Serialization.Trimming;
using ActualLab.Trimming;
using MessagePack;

namespace ActualLab.Serialization.Internal;

#pragma warning disable CA2255

/// <summary>
/// Module initializer that registers the MemoryPack formatters of ActualLab types,
/// the MessagePack formatters of this package's types and the <see cref="SerializerKind.MemoryPack"/> serializers.
/// </summary>
internal static class MemoryPackModuleInitializer
{
    static MemoryPackModuleInitializer()
    {
        // Only trimming analysis needs it: KeepSerializable's body never runs
        if (CodeKeeper.AlwaysFalse) {
            CodeKeeper.Extension = new MemoryPackCodeKeeperExtension(CodeKeeper.Extension);
        }
    }

    [ModuleInitializer]
    internal static void Touch()
    {
        // See DefaultMessagePackFormatterFactory.RegisterFormatters
        var messagePackFormatterFactory = SourceGeneratedFormatterFactory.Instance;
        messagePackFormatterFactory.RegisterOpenGeneric(typeof(ApiOption<>), typeof(ApiOptionMessagePackFormatter<,,>));
        messagePackFormatterFactory.RegisterOpenGeneric(
            typeof(ApiNullable<>), typeof(ApiNullableMessagePackFormatter<,,>));
        messagePackFormatterFactory.RegisterOpenGeneric(
            typeof(ApiNullable8<>), typeof(ApiNullable8MessagePackFormatter<,,>));
        MemoryPackSerialization.Register();
    }
}
