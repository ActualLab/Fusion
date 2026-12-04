using ActualLab.Scalability;

namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A named set of <see cref="ShardCount"/> shards served by the nodes having <see cref="Role"/>
/// (any node if it's null). Schemes are compared by reference.
/// </summary>
public sealed class ShardScheme(string name, int shardCount, string? role = null)
{
    public string Name { get; } = name;
    public int ShardCount { get; } = shardCount > 0
        ? shardCount
        : throw new ArgumentOutOfRangeException(nameof(shardCount));
    public string? Role { get; } = role;
    // Overrides MeshState.MapBuilder for this scheme
    public ShardMapBuilder? MapBuilder { get; init; }

    public override string ToString()
        => Name;

    public int GetShardIndex(int shardKey)
        => shardKey.PositiveModulo(ShardCount);
}
