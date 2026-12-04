using ActualLab.Rpc.Testing;

namespace ActualLab.Fusion.Mesh.Tests;

public interface IMeshNodeTestService : IComputeService
{
    public Task<string> GetNodeId(MeshNodeId nodeId, CancellationToken cancellationToken = default);
    public Task<string> PassGate(MeshNodeId nodeId, string gate, CancellationToken cancellationToken = default);

    [RpcMethod(ConnectTimeout = 0.5)]
    public Task<string> GetNodeIdWithTimeout(MeshNodeId nodeId, CancellationToken cancellationToken = default);
}

public class MeshNodeTestService(IServiceProvider services) : IMeshNodeTestService
{
    private MeshHub MeshHub { get; } = services.GetRequiredService<MeshHub>();
    private TestGates Gates { get; } = services.GetRequiredService<TestGates>();
    private string NodeId => MeshHub.ThisNode.Id.Value;

    public virtual Task<string> GetNodeId(MeshNodeId nodeId, CancellationToken cancellationToken = default)
        => Task.FromResult(NodeId);

    public virtual async Task<string> PassGate(
        MeshNodeId nodeId, string gate, CancellationToken cancellationToken = default)
    {
        await Gates[gate].Pass(cancellationToken).ConfigureAwait(false);
        return NodeId;
    }

    public virtual Task<string> GetNodeIdWithTimeout(MeshNodeId nodeId, CancellationToken cancellationToken = default)
        => Task.FromResult(NodeId);
}

// Endpoints a node's RPC client tried to connect to, in order
public sealed class DialLog
{
    private readonly ConcurrentQueue<string> _endpoints = new();

    public string[] Endpoints => _endpoints.ToArray();

    public void Add(string endpoint)
        => _endpoints.Enqueue(endpoint);
}

public static class NodeTestSetup
{
    // Adds IMeshNodeTestService (routed by a node id), records dials into DialLog,
    // and replaces MeshOptions to set NodeMissingMode
    public static Action<TestMeshNode, IServiceCollection> Configure(
        MeshNodeMissingMode nodeMissingMode = MeshNodeMissingMode.Fail)
        => (node, services) => {
            var isMember = node.IsMember;
            services.AddSingleton(new DialLog());
            services.AddSingleton(_ => MeshOptions.Default with {
                DefaultShardScheme = node.Mesh.ShardScheme,
                NodeMissingMode = nodeMissingMode,
                Services = isMember
                    ? ImmutableDictionary<Type, ShardScheme?>.Empty
                    : ImmutableDictionary<Type, ShardScheme?>.Empty
                        .Add(typeof(IMeshTestService), null)
                        .Add(typeof(IMeshNodeTestService), null),
            });
            services.AddSingleton(c => {
                var meshHub = c.GetRequiredService<MeshHub>();
                var dialLog = c.GetRequiredService<DialLog>();
                return RpcTestNetworkClientOptions.Default with {
                    HostName = meshHub.ThisNode.Endpoint,
                    HostResolver = peer => {
                        var endpoint = peer.Route is MeshRpcRoute route
                            ? meshHub.RpcRefs.GetConnectTarget(route)?.Endpoint
                            : peer.Ref.HostInfo;
                        if (endpoint is not null)
                            dialLog.Add(endpoint);
                        return endpoint;
                    },
                };
            });
            var fusion = services.AddFusion();
            if (isMember)
                fusion.AddService<IMeshNodeTestService, MeshNodeTestService>(RpcServiceMode.Distributed);
            else
                fusion.AddClient<IMeshNodeTestService>();
        };

    public static IMeshNodeTestService NodeService(this TestMeshNode node)
        => node.Services.GetRequiredService<IMeshNodeTestService>();

    public static DialLog DialLog(this TestMeshNode node)
        => node.Services.GetRequiredService<DialLog>();
}
