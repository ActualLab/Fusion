namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A <see cref="MeshRpcRef"/> targeting a specific node. Calls to it aren't gated by shard ownership;
/// if the node leaves the mesh, its calls fail with <see cref="MeshNodeGoneException"/>
/// (or wait for it, see <see cref="MeshNodeMissingMode"/>).
/// </summary>
public sealed class MeshNodeRpcRef : MeshRpcRef
{
    public MeshNodeId NodeId { get; }

    internal MeshNodeRpcRef(MeshHub meshHub, MeshNodeId nodeId)
        : base(meshHub, "@" + nodeId.Value)
    {
        NodeId = nodeId;
        Initialize();
    }

    public override MeshNode? Resolve(MeshState state)
        => state[NodeId];
}
