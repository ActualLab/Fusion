using MessagePack;

namespace Samples.MeshRpc.Services;

[MessagePackObject(true)]
[method: SerializationConstructor]
public sealed partial record Counter(
    [property: Key(0)] int Key,
    [property: Key(1)] int Value,
    [property: Key(2)] CpuTimestamp UpdatedAt)
{
    public Counter(int key, int value)
        : this(key, value, CpuTimestamp.Now)
    { }

    public override string ToString()
        => $"{Key} = {Value}, updated {UpdatedAt.Elapsed.ToShortString()} ago";
}
