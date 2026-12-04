using MessagePack;

namespace ActualLab.Fusion.Mesh;

/// <summary>
/// The identity of a mesh node; it stays the same while the node's endpoint may change.
/// </summary>
[DataContract, MessagePackObject]
public readonly partial record struct MeshNodeId(
    [property: DataMember(Order = 0), Key(0)] string Value)
{
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public bool IsNone => Value.IsNullOrEmpty();

    public override string ToString()
        => Value ?? "";

    public static implicit operator MeshNodeId(string value) => new(value);
}
