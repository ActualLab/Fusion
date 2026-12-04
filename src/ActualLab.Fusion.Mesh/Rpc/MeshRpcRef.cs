namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A stable <see cref="RpcRef"/> for a mesh target. Each <see cref="MeshRpcRoute"/> generation
/// is bound to the node the target resolves to; a new generation starts when that node changes.
/// </summary>
public abstract class MeshRpcRef : RpcRef
{
    public MeshHub MeshHub { get; }
    public new MeshRpcRoute Route => (MeshRpcRoute)base.Route;
    public MeshNode? Node => Route.Node;

    protected MeshRpcRef(MeshHub meshHub, string hostInfo)
    {
        MeshHub = meshHub;
        HostInfo = hostInfo;
        IsBackend = true;
        UseReferentialEquality = true;
    }

    public abstract MeshNode? Resolve(MeshState state);

    // Protected/internal methods

    protected override RpcRoute CreateRoute()
        => new MeshRpcRoute(this, MeshHub.Membership.State.Value);

    protected internal virtual Func<bool, CancellationToken, ValueTask>? CreateLocalExecutionAwaiter(MeshRpcRoute route)
        => null;

    internal void OnMeshStateChanged(MeshState state)
    {
        var route = Route;
        if (route.State.Version >= state.Version)
            return; // The route was created from this or a newer state

        var node = Resolve(state);
        var isSameNode = node is null ? route.Node is null : node.IsSameInstance(route.Node);
        if (!isSameNode)
            route.MarkChanged();
    }

    internal void OnOwnershipLost()
    {
        var route = Route;
        if (route.ConnectionKind is RpcPeerConnectionKind.Local)
            route.MarkChanged();
    }
}
