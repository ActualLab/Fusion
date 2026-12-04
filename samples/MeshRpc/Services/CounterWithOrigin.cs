using MessagePack;

namespace Samples.MeshRpc.Services;

[MessagePackObject(true)]
[method: SerializationConstructor]
public sealed partial record CounterWithOrigin(
    [property: Key(0)] Counter Counter,
    [property: Key(1)] string Origin)
{
    public override string ToString()
        => $"{Counter} @ {Origin}";
}
