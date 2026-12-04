namespace ActualLab.Fusion.Mesh;

/// <summary>
/// Caches <see cref="MeshRpcRef"/>-s, so there is one ref per target, and starts new route generations
/// for the refs whose target node changes.
/// </summary>
public class MeshRpcRefs(MeshHub meshHub)
{
    private readonly ConcurrentDictionary<MeshNodeId, MeshNodeRpcRef> _nodeRefs = new();
    private readonly ConcurrentDictionary<ShardScheme, MeshShardRpcRef?[]> _shardRefs = new();

    public MeshHub MeshHub { get; } = meshHub;

    public IEnumerable<MeshRpcRef> All
        => _nodeRefs.Values.Cast<MeshRpcRef>()
            .Concat(_shardRefs.Values.SelectMany(x => x).Where(x => x is not null).Cast<MeshRpcRef>());

    public MeshNodeRpcRef GetNodeRef(MeshNodeId nodeId)
    {
        if (_nodeRefs.TryGetValue(nodeId, out var nodeRef))
            return nodeRef;

        nodeRef = new MeshNodeRpcRef(MeshHub, nodeId);
        if (!_nodeRefs.TryAdd(nodeId, nodeRef))
            return _nodeRefs[nodeId];

        OnPublished(nodeRef);
        return nodeRef;
    }

    public MeshShardRpcRef GetShardRef(ShardScheme scheme, int shardIndex)
    {
        var refs = _shardRefs.GetOrAdd(scheme, static scheme => new MeshShardRpcRef?[scheme.ShardCount]);
        var shardRef = Volatile.Read(ref refs[shardIndex]);
        if (shardRef is not null)
            return shardRef;

        shardRef = new MeshShardRpcRef(MeshHub, scheme, shardIndex);
        if (Interlocked.CompareExchange(ref refs[shardIndex], shardRef, null) is { } existingRef)
            return existingRef;

        OnPublished(shardRef);
        return shardRef;
    }

    // Returns the node a peer of this route must connect to; null means "wait for the next route generation".
    public virtual MeshNode? GetConnectTarget(MeshRpcRoute route)
    {
        if (route.Node is { } node)
            return node;

        if (route.Ref is MeshNodeRpcRef nodeRef && MeshHub.Options.NodeMissingMode is MeshNodeMissingMode.Fail)
            throw new MeshNodeGoneException(nodeRef.NodeId);

        return null;
    }

    // Protected/internal methods

    protected internal virtual void OnMeshStateChanged(MeshState state)
    {
        foreach (var rpcRef in All)
            rpcRef.OnMeshStateChanged(state);
    }

    protected internal virtual void OnOwnershipLost(ShardScheme scheme, int shardIndex)
    {
        if (_shardRefs.TryGetValue(scheme, out var refs) && Volatile.Read(ref refs[shardIndex]) is { } shardRef)
            shardRef.OnOwnershipLost();
    }

    // Private methods

    // The ref's route was built before it became visible to OnMeshStateChanged,
    // so a sweep running in between could miss it
    private void OnPublished(MeshRpcRef rpcRef)
        => rpcRef.OnMeshStateChanged(MeshHub.Membership.State.Value);
}
