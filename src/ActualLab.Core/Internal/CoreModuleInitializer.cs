using ActualLab.Collections.Internal;
using ActualLab.Compliance.Internal;
using ActualLab.Serialization.Internal;
using ActualLab.Trimming;

namespace ActualLab.Internal;

#pragma warning disable CA2255

/// <summary>
/// Module initializer that retains core types which are serialized
/// or resolved reflectively, so trimming / NativeAOT can't remove them.
/// </summary>
internal static class CoreModuleInitializer
{
    static CoreModuleInitializer()
    {
        if (CodeKeeper.AlwaysTrue)
            return;

        // Every RPC handshake carries it, and reflection-based System.Text.Json (json5) needs its [JsonConstructor]
        CodeKeeper.Keep<VersionSet>();

        CodeKeeper.KeepSerializable<Unit>();
        CodeKeeper.KeepSerializable<PropertyBag>();
        CodeKeeper.KeepSerializable<MutablePropertyBag>();
        CodeKeeper.KeepSerializable<PropertyBagItem>();
        CodeKeeper.KeepSerializable<TypeDecoratingUniSerialized<TypeSchema.Any, object>>();
    }

#if NET8_0_OR_GREATER
    [ModuleInitializer]
#endif
    internal static void Touch()
    { }
}
