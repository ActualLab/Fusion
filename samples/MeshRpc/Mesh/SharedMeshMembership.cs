using ActualLab.Fusion.Mesh;

namespace Samples.MeshRpc;

/// <summary>
/// A <see cref="MeshMembership"/> whose view is <see cref="MeshRegistry.State"/>, so every host of this
/// process sees the same mesh. This is the extension point a real membership source plugs into.
/// </summary>
public sealed class SharedMeshMembership(MeshNode thisNode) : MeshMembership(thisNode)
{
    public override IState<MeshState> State => MeshRegistry.State;
}
