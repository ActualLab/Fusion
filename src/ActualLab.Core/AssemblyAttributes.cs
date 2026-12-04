using System.Reflection;
using ActualLab.Collections.Internal;
using ActualLab.Compliance;
using MessagePack;

#if SIGN_ASSEMBLIES
[assembly: AssemblyKeyFile("../../ActualLab.Fusion.snk")]
#endif

// DefaultMessagePackFormatterFactory serves these generic types, which MessagePack's analyzer can't see
[assembly: MessagePackKnownType(typeof(Option<>))]
[assembly: MessagePackKnownType(typeof(ApiArray<>))]
[assembly: MessagePackKnownType(typeof(Box<>))]
[assembly: MessagePackKnownType(typeof(MutableBox<>))]
[assembly: MessagePackKnownType(typeof(Result<>))]
[assembly: MessagePackKnownType(typeof(UniSerialized<>))]
[assembly: MessagePackKnownType(typeof(TypeDecoratingUniSerialized<,>))]
[assembly: MessagePackKnownType(typeof(PropertyBag<>))]
[assembly: MessagePackKnownType(typeof(PropertyBagItem<>))]
[assembly: MessagePackKnownType(typeof(ImmutableBimap<,>))]
[assembly: MessagePackKnownType(typeof(SanitizedString<>))]
