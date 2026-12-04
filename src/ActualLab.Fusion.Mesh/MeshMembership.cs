namespace ActualLab.Fusion.Mesh;

/// <summary>
/// This node's view of the mesh. Views of different nodes may disagree for a while;
/// the routing layer tolerates that by rerouting. <see cref="State"/> must always hold a value
/// (never an error), and its <see cref="MeshState.Version"/> must only grow.
/// </summary>
public abstract class MeshMembership(MeshNode thisNode)
{
    public MeshNode ThisNode { get; } = thisNode;
    public abstract IState<MeshState> State { get; }
}
