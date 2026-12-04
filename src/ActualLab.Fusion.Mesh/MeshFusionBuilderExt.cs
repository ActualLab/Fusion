using ActualLab.Rpc.Clients;
using ActualLab.Rpc.Testing;

namespace ActualLab.Fusion.Mesh;

public static class MeshFusionBuilderExt
{
    // Registers the mesh services of a node with a MutableMeshMembership view;
    // register another MeshMembership after this call to replace it. It also registers RpcOutboundCallOptions
    // with MeshRouter.RouterFactory: if you register your own options, set the same RouterFactory there.
    public static FusionBuilder AddMesh(
        this FusionBuilder fusion,
        MeshNode thisNode,
        Func<IServiceProvider, MeshOptions>? optionsFactory = null)
    {
        var services = fusion.Services;
        services.AddSingleton(optionsFactory, _ => MeshOptions.Default);
        if (services.HasService<MeshHub>())
            return fusion;

        services.AddSingleton<MeshMembership>(c => new MutableMeshMembership(thisNode, c.StateFactory()));
        services.AddSingleton(c => {
            var meshHub = new MeshHub(c);
            _ = meshHub.Run();
            return meshHub;
        });
        services.AddSingleton(c => new MeshRouter(c));
        services.AddSingleton(c => RpcOutboundCallOptions.Default with {
            RouterFactory = MeshRouter.RouterFactory,
        });
        return fusion;
    }

    // Mesh peers connect to the host URL of their route's target node: its Endpoint unless hostUrlResolver says
    // otherwise. No target means "wait for the next route generation", which RpcWebSocketClient does on an empty URL.
    // Mesh refs are backend refs, so the servers must expose the backend RPC endpoint.
    public static FusionBuilder AddMeshWebSocketClient(
        this FusionBuilder fusion,
        Func<MeshNode, string>? hostUrlResolver = null,
        Func<IServiceProvider, RpcWebSocketClientOptions>? optionsFactory = null)
    {
        hostUrlResolver ??= static node => node.Endpoint;
        fusion.Rpc.AddWebSocketClient(c => {
            var options = optionsFactory?.Invoke(c) ?? RpcWebSocketClientOptions.Default;
            var defaultHostUrlResolver = options.HostUrlResolver;
            var meshHub = c.GetRequiredService<MeshHub>();
            return options with {
                HostUrlResolver = peer => peer.Route is MeshRpcRoute route
                    ? meshHub.RpcRefs.GetConnectTarget(route) is { } node ? hostUrlResolver.Invoke(node) : ""
                    : defaultHostUrlResolver.Invoke(peer),
            };
        });
        return fusion;
    }

    // Connects mesh nodes via RpcTestNetwork: a node's endpoint is its host name there
    public static FusionBuilder AddMeshTestNetworkClient(this FusionBuilder fusion, RpcTestNetwork network)
    {
        fusion.Rpc.AddTestNetworkClient(network, c => {
            var meshHub = c.GetRequiredService<MeshHub>();
            return RpcTestNetworkClientOptions.Default with {
                HostName = meshHub.ThisNode.Endpoint,
                HostResolver = peer => peer.Route is MeshRpcRoute route
                    ? meshHub.RpcRefs.GetConnectTarget(route)?.Endpoint
                    : peer.Ref.HostInfo,
            };
        });
        return fusion;
    }
}
