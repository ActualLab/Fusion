using MessagePack;

namespace ActualLab.Fusion.Extensions;

// Under NativeAOT, MessagePack serves a closed generic [MessagePackObject] type only if the assembly
// declaring it uses it in a [MessagePackObject] member or declares it here; its source generator
// turns this class into the formatter factory of these types
[MessagePackSerializable(typeof(PageRef<string>))]
[MessagePackSerializable(typeof(PageRef<int>))]
[MessagePackSerializable(typeof(PageRef<long>))]
[MessagePackSerializable(typeof(PageRef<Guid>))]
internal sealed partial class MessagePackSerializationRoots;
