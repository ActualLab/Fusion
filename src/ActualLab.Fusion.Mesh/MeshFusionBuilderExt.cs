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

    public static FusionBuilder AddMeshWebSocketClient(
        this FusionBuilder fusion,
        Func<MeshNode, RpcClientPeer, Uri> uriFactory,
        Func<IServiceProvider, RpcWebSocketClientOptions>? optionsFactory = null)
    {
        fusion.Rpc.AddWebSocketClient(c => {
            var options = optionsFactory?.Invoke(c) ?? RpcWebSocketClientOptions.Default;
            var defaultUriResolver = options.ConnectionUriResolver;
            var meshHub = c.GetRequiredService<MeshHub>();
            return options with {
                ConnectionUriResolver = peer => peer.Route is MeshRpcRoute route
                    ? meshHub.RpcRefs.GetConnectTarget(route) is { } node ? uriFactory.Invoke(node, peer) : null
                    : defaultUriResolver.Invoke(peer),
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
