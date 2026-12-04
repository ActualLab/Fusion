using ActualLab.Collections;
using MessagePack;

namespace ActualLab.Serialization.Internal;

// Under NativeAOT, MessagePack serves a closed generic [MessagePackObject] type only if the assembly
// declaring it uses it in a [MessagePackObject] member or declares it here; its source generator
// turns this class into the formatter factory of these types
[MessagePackSerializable(typeof(MutablePropertyBag<TypeSchema.Any>))]
internal sealed partial class MessagePackSerializationRoots;
