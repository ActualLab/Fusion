using System.Reflection;
using ActualLab.Rpc;
using ActualLab.Rpc.Serialization.Internal;
using MessagePack;

#if SIGN_ASSEMBLIES
[assembly: AssemblyKeyFile("../../ActualLab.Fusion.snk")]
#endif

// RpcModuleInitializer registers its formatter, which MessagePack's analyzer can't see
[assembly: MessagePackKnownType(typeof(RpcStream<>))]
// PrecompiledMessagePackFormatterFactory serves it ahead of everything else, so a use no roots registered
// fails loudly under NativeAOT instead of falling through to the [DataContract] reflection layout
[assembly: MessagePackGenericFormatter(typeof(RpcStream<>), typeof(RpcStreamMessagePackFormatter<,,>))]
