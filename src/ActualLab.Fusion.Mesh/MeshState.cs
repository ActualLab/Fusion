using ActualLab.Scalability;

namespace ActualLab.Fusion.Mesh;

/// <summary>
/// An immutable snapshot of the mesh: its nodes and the <see cref="ShardMapBuilder"/> that maps shards to them.
/// Shard maps are built lazily and cached per snapshot; <see cref="Version"/> grows with every change.
/// </summary>
public sealed class MeshState
{
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private ImmutableDictionary<ShardScheme, ShardMap<MeshNode>> _shardMaps
        = ImmutableDictionary<ShardScheme, ShardMap<MeshNode>>.Empty;
    private ImmutableDictionary<string, MeshNode[]> _nodesByRole
        = ImmutableDictionary<string, MeshNode[]>.Empty;

    public static MeshState Empty { get; }
        = new(0, ImmutableDictionary<MeshNodeId, MeshNode>.Empty, ShardMapBuilder.Default);

    public long Version { get; }
    public ImmutableDictionary<MeshNodeId, MeshNode> Nodes { get; }
    public MeshNode[] OrderedNodes { get; }
    public ShardMapBuilder MapBuilder { get; }

    public MeshNode? this[MeshNodeId id] => Nodes.GetValueOrDefault(id);

    public MeshState(long version, ImmutableDictionary<MeshNodeId, MeshNode> nodes, ShardMapBuilder mapBuilder)
    {
        Version = version;
        Nodes = nodes;
        MapBuilder = mapBuilder;
        OrderedNodes = nodes.Values.OrderBy(x => x.Id.Value, StringComparer.Ordinal).ToArray();
    }

    public override string ToString()
        => $"{nameof(MeshState)}(v{Version}: {OrderedNodes.ToDelimitedString()})";

    public MeshNode[] GetNodes(string? role)
    {
        if (role is null)
            return OrderedNodes;

        // ReSharper disable once InconsistentlySynchronizedField
        if (_nodesByRole.TryGetValue(role, out var nodes))
            return nodes;

        lock (_lock) {
            if (_nodesByRole.TryGetValue(role, out nodes))
                return nodes;

            nodes = OrderedNodes.Where(x => x.HasRole(role)).ToArray();
            // Read lock-free above, so the new dictionary must be published with a release store
            Volatile.Write(ref _nodesByRole, _nodesByRole.SetItem(role, nodes));
            return nodes;
        }
    }

    public ShardMap<MeshNode> GetShardMap(ShardScheme scheme)
    {
        // ReSharper disable once InconsistentlySynchronizedField
        if (_shardMaps.TryGetValue(scheme, out var shardMap))
            return shardMap;

        lock (_lock) {
            if (_shardMaps.TryGetValue(scheme, out shardMap))
                return shardMap;

            var nodes = GetNodes(scheme.Role);
            shardMap = new ShardMap<MeshNode>(scheme.ShardCount, nodes, scheme.MapBuilder ?? MapBuilder);
            Volatile.Write(ref _shardMaps, _shardMaps.SetItem(scheme, shardMap));
            return shardMap;
        }
    }

    // With* methods produce the next version

    public MeshState With(ImmutableDictionary<MeshNodeId, MeshNode> nodes, ShardMapBuilder? mapBuilder = null)
        => new(Version + 1, nodes, mapBuilder ?? MapBuilder);

    public MeshState WithNode(MeshNode node)
        => With(Nodes.SetItem(node.Id, node));

    public MeshState WithoutNode(MeshNodeId id)
        => With(Nodes.Remove(id));

    public MeshState WithMapBuilder(ShardMapBuilder mapBuilder)
        => With(Nodes, mapBuilder);
}
