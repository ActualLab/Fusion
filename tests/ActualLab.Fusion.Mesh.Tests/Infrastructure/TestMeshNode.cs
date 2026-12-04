using ActualLab.Rpc.Testing;

namespace ActualLab.Fusion.Mesh.Tests;

/// <summary>
/// A node of <see cref="TestMesh"/>: its own service provider, RPC hub and membership view.
/// Members serve <see cref="IMeshTestService"/> as a distributed service; clients only call it.
/// </summary>
public sealed class TestMeshNode : IAsyncDisposable
{
    private int _isDisposed;

    public TestMesh Mesh { get; }
    public MeshNode MeshNode { get; }
    public MeshNodeId Id => MeshNode.Id;
    public string Endpoint => MeshNode.Endpoint;
    public bool IsMember { get; }
    public ServiceProvider Services { get; }
    public MeshHub MeshHub { get; }
    public MutableMeshMembership Membership { get; }
    public RpcHub RpcHub { get; }
    public TestGates Gates { get; }
    public IMeshTestService Service { get; }
    public ICommander Commander { get; }
    public bool IsDisposed => Volatile.Read(ref _isDisposed) != 0;

    public TestMeshNode(
        TestMesh mesh,
        MeshNode meshNode,
        bool isMember,
        Action<TestMeshNode, IServiceCollection>? configureServices)
    {
        Mesh = mesh;
        MeshNode = meshNode;
        IsMember = isMember;

        var services = new ServiceCollection();
        services.AddSingleton(new TestServiceProviderTag());
        services.AddSingleton(new TestGates());
        var fusion = services.AddFusion();
        fusion.AddMesh(meshNode, _ => MeshOptions.Default with {
            DefaultShardScheme = mesh.ShardScheme,
            Services = isMember
                ? ImmutableDictionary<Type, ShardScheme?>.Empty
                : ImmutableDictionary<Type, ShardScheme?>.Empty.Add(typeof(IMeshTestService), null),
        });
        fusion.AddMeshTestNetworkClient(mesh.Network);
        services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = MeshRouter.RouterFactory,
            ReroutingDelays = RetryDelaySeq.Fixed(0.01),
        });
        if (isMember)
            fusion.AddService<IMeshTestService, MeshTestService>(RpcServiceMode.Distributed);
        else
            fusion.AddClient<IMeshTestService>();
        configureServices?.Invoke(this, services);

        Services = services.BuildServiceProvider();
        RpcHub = Services.RpcHub();
        MeshHub = Services.GetRequiredService<MeshHub>();
        Membership = (MutableMeshMembership)MeshHub.Membership;
        Gates = Services.GetRequiredService<TestGates>();
        Service = Services.GetRequiredService<IMeshTestService>();
        Commander = Services.Commander();
    }

    public ValueTask DisposeAsync()
        => Interlocked.Exchange(ref _isDisposed, 1) == 0
            ? Services.DisposeAsync()
            : default;

    public override string ToString()
        => $"{Id}@{Endpoint}";

    public MeshShardRpcRef GetShardRef(int shardIndex)
        => MeshHub.RpcRefs.GetShardRef(Mesh.ShardScheme, shardIndex);

    public MeshNodeRpcRef GetNodeRef(MeshNodeId nodeId)
        => MeshHub.RpcRefs.GetNodeRef(nodeId);
}
