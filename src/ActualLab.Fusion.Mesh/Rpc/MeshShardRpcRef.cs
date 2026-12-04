namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A <see cref="MeshRpcRef"/> targeting a shard. It reroutes when the shard moves to another node;
/// on the node it's mapped to, local calls wait for the shard ownership and reroute once it ends.
/// </summary>
public sealed class MeshShardRpcRef : MeshRpcRef
{
    public ShardScheme Scheme { get; }
    public int ShardIndex { get; }

    internal MeshShardRpcRef(MeshHub meshHub, ShardScheme scheme, int shardIndex)
        : base(meshHub, $"{scheme.Name}#{shardIndex}")
    {
        Scheme = scheme;
        ShardIndex = shardIndex;
        Initialize();
    }

    public override MeshNode? Resolve(MeshState state)
        => state.GetShardMap(Scheme)[ShardIndex];

    // Protected/internal methods

    protected internal override Func<bool, CancellationToken, ValueTask> CreateLocalExecutionAwaiter(MeshRpcRoute route)
    {
        var shardOwner = MeshHub.ShardOwners[Scheme];
        var shardIndex = ShardIndex;
        return (addDependency, cancellationToken) => {
            var requireOwnershipTask = shardOwner.RequireOwnership(shardIndex, addDependency, cancellationToken);
            return requireOwnershipTask.IsCompletedSuccessfully
                ? default
                : CompleteAsync(route, requireOwnershipTask);
        };

        static async ValueTask CompleteAsync(MeshRpcRoute route, ValueTask<Computed<ShardState>> requireOwnershipTask)
        {
            try {
                await requireOwnershipTask.ConfigureAwait(false);
            }
            catch (RpcRerouteException) {
                route.MarkChanged();
                throw;
            }
        }
    }
}
