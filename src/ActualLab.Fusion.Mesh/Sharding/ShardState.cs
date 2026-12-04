namespace ActualLab.Fusion.Mesh;

public enum ShardOwnershipStatus
{
    MappedToOtherNode = 0,
    // The shard map points to this node, but it doesn't own the shard yet (e.g., waits for a lock)
    MappedToThisNode,
    OwnedByThisNode,
}

/// <summary>
/// The state of a shard from the perspective of this node.
/// <see cref="OwnershipToken"/> is cancelled once this node stops owning the shard.
/// </summary>
public sealed record ShardState(int ShardIndex, ShardOwnershipStatus Status, CancellationToken OwnershipToken)
{
    public bool IsOwned => Status is ShardOwnershipStatus.OwnedByThisNode;
}
