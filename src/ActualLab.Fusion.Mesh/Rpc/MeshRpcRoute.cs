namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A route generation of a <see cref="MeshRpcRef"/>: the node its target resolved to
/// in <see cref="State"/>. A route without a node makes its peer wait for the next generation.
/// </summary>
public sealed class MeshRpcRoute : RpcRoute
{
    public new MeshRpcRef Ref => (MeshRpcRef)base.Ref;
    public MeshState State { get; }
    public MeshNode? Node { get; }

    internal MeshRpcRoute(MeshRpcRef rpcRef, MeshState state) : base(rpcRef)
    {
        State = state;
        Node = rpcRef.Resolve(state);
        var isLocal = Node is not null && Node.Id == rpcRef.MeshHub.ThisNode.Id;
        ConnectionKind = isLocal ? RpcPeerConnectionKind.Local : RpcPeerConnectionKind.Remote;
        if (isLocal)
            LocalExecutionAwaiter = rpcRef.CreateLocalExecutionAwaiter(this);
    }

    // Protected methods

    protected override string GetTargetString()
        => Node is null ? "none" : $"{Node.Id}@{Node.Endpoint}";
}
