using ActualLab.Rpc.Testing;
using ActualLab.Scalability;

namespace ActualLab.Fusion.Mesh.Tests;

/// <summary>
/// A simulated mesh: in-process nodes connected by <see cref="RpcTestNetwork"/>, each with its own
/// membership view. <see cref="State"/> is the "true" mesh state; tests apply it to all or some views.
/// </summary>
public sealed class TestMesh : IAsyncDisposable
{
    public const string ShardRole = "shard";
    public static readonly TimeSpan ApplyTimeout = TimeSpan.FromSeconds(10);

    private readonly Action<TestMeshNode, IServiceCollection>? _configureServices;
    private ImmutableList<TestMeshNode> _nodes = ImmutableList<TestMeshNode>.Empty;
    private int _lastEndpointIndex;

    public RpcTestNetwork Network { get; } = new();
    public ShardScheme ShardScheme { get; }
    public MeshState State { get; private set; }
    public IReadOnlyList<TestMeshNode> Nodes => _nodes;
    public ExplicitShardMapBuilder MapBuilder => (ExplicitShardMapBuilder)State.MapBuilder;

    public TestMeshNode this[string nodeId] => _nodes.Single(x => x.Id.Value == nodeId);

    public TestMesh(int shardCount = 12, Action<TestMeshNode, IServiceCollection>? configureServices = null)
    {
        _configureServices = configureServices;
        ShardScheme = new ShardScheme("test", shardCount, ShardRole);
        var mapBuilder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev) {
            NodeKeyProvider = static node => ((MeshNode)node).Id,
        };
        State = MeshState.Empty.WithMapBuilder(mapBuilder);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var node in _nodes)
            await node.DisposeAsync().ConfigureAwait(false);
    }

    // Nodes

    public Task<TestMeshNode> AddNode(string nodeId)
        => AddNode(nodeId, isMember: true);

    public Task<TestMeshNode> AddClient(string nodeId = "client")
        => AddNode(nodeId, isMember: false);

    public async Task<TestMeshNode> AddNode(string nodeId, bool isMember, string? endpoint = null)
    {
        endpoint ??= $"{nodeId}-{Interlocked.Increment(ref _lastEndpointIndex)}";
        var meshNode = isMember
            ? new MeshNode(nodeId, endpoint, ShardRole)
            : new MeshNode(nodeId, endpoint);
        var node = new TestMeshNode(this, meshNode, isMember, _configureServices);
        _nodes = _nodes.Add(node);
        Network.AddHost(endpoint, node.RpcHub);
        if (isMember)
            await Update(x => x.WithNode(meshNode)).ConfigureAwait(false);
        else
            await Apply([node]).ConfigureAwait(false);
        return node;
    }

    // Replaces the node with a new process; the membership changes only if the endpoint does
    public async Task<TestMeshNode> Restart(TestMeshNode node, bool keepEndpoint)
    {
        await Crash(node).ConfigureAwait(false);
        _nodes = _nodes.Remove(node);
        var endpoint = keepEndpoint ? node.Endpoint : null;
        return await AddNode(node.Id.Value, node.IsMember, endpoint).ConfigureAwait(false);
    }

    // The process dies, but the membership doesn't know it yet
    public async Task Crash(TestMeshNode node)
    {
        Network.RemoveHost(node.Endpoint);
        await node.DisposeAsync().ConfigureAwait(false);
    }

    // Leave the mesh first, then release the shards and die
    public async Task StopGracefully(TestMeshNode node)
    {
        await Update(x => x.WithoutNode(node.Id)).ConfigureAwait(false);
        await node.MeshHub.ShardOwners.Stop().ConfigureAwait(false);
        Network.RemoveHost(node.Endpoint);
        await node.DisposeAsync().ConfigureAwait(false);
        _nodes = _nodes.Remove(node);
    }

    // Mesh state changes

    public Task RemoveNode(TestMeshNode node, params TestMeshNode[] views)
        => Update(x => x.WithoutNode(node.Id), views);

    public Task MoveShard(int shardIndex, TestMeshNode target, params TestMeshNode[] views)
        => Update(x => x.WithMapBuilder(MapBuilder.Assign(shardIndex, target.Id)), views);

    public async Task Update(Func<MeshState, MeshState> updater, params TestMeshNode[] views)
    {
        State = updater.Invoke(State);
        await Apply(views.Length == 0 ? null : views).ConfigureAwait(false);
    }

    // Sets State as the view of the given (or all live) nodes and waits until their hubs apply it
    public async Task Apply(IEnumerable<TestMeshNode>? views = null)
    {
        var state = State;
        var nodes = (views ?? _nodes).Where(x => !x.IsDisposed).ToList();
        foreach (var node in nodes)
            if (node.Membership.State.Value.Version < state.Version)
                node.Membership.Set(state);
        using var cts = new CancellationTokenSource(ApplyTimeout);
        await Task.WhenAll(nodes.Select(x => x.MeshHub.WhenApplied(state, cts.Token))).ConfigureAwait(false);
    }

    public MeshNode? GetShardNode(int shardIndex)
        => State.GetShardMap(ShardScheme)[shardIndex];

    public TestMeshNode GetShardOwner(int shardIndex)
        => this[GetShardNode(shardIndex)!.Id.Value];
}
