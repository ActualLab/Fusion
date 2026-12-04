namespace ActualLab.Scalability;

/// <summary>
/// Builds a shard map with <see cref="Fallback"/> and then pins the shards listed in
/// <see cref="Assignments"/> to the nodes with the matching keys. Meant for tests.
/// </summary>
public sealed record ExplicitShardMapBuilder(ShardMapBuilder Fallback) : ShardMapBuilder
{
    public ImmutableDictionary<int, object> Assignments { get; init; } = ImmutableDictionary<int, object>.Empty;
    public Func<object, object> NodeKeyProvider { get; init; } = static node => node;

    public ExplicitShardMapBuilder Assign(int shardIndex, object nodeKey)
        => this with { Assignments = Assignments.SetItem(shardIndex, nodeKey) };

    public ExplicitShardMapBuilder Unassign(int shardIndex)
        => this with { Assignments = Assignments.Remove(shardIndex) };

    public override int?[] Build(int shardCount, object[] nodes)
    {
        var nodeIndexes = Fallback.Build(shardCount, nodes);
        if (Assignments.Count == 0)
            return nodeIndexes;

        var nodeKeys = nodes.Select(NodeKeyProvider).ToArray();
        foreach (var (shardIndex, nodeKey) in Assignments) {
            if (shardIndex < 0 || shardIndex >= shardCount)
                continue;

            var nodeIndex = Array.FindIndex(nodeKeys, key => Equals(key, nodeKey));
            if (nodeIndex >= 0)
                nodeIndexes[shardIndex] = nodeIndex;
        }
        return nodeIndexes;
    }
}
