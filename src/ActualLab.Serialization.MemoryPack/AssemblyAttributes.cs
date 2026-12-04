using MessagePack;

#if SIGN_ASSEMBLIES
[assembly: AssemblyKeyFile("../../ActualLab.Fusion.snk")]
#endif

// DefaultMessagePackFormatterFactory serves these generic types, which MessagePack's analyzer can't see
[assembly: MessagePackKnownType(typeof(ApiOption<>))]
[assembly: MessagePackKnownType(typeof(ApiNullable<>))]
[assembly: MessagePackKnownType(typeof(ApiNullable8<>))]
