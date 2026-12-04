namespace ActualLab.Rpc.Testing;

/// <summary>
/// Extension methods for <see cref="RpcBuilder"/> that register <see cref="RpcTestClient"/> for in-memory testing.
/// </summary>
public static class RpcBuilderExt
{
    public static RpcBuilder AddTestClient(
        this RpcBuilder rpc,
        Func<IServiceProvider, RpcTestClientOptions>? optionsFactory = null)
    {
        var services = rpc.Services;
        services.AddSingleton(optionsFactory, _ => RpcTestClientOptions.Default);
        if (services.HasService<RpcTestClient>())
            return rpc;

        services.AddSingleton(c => new RpcTestClient(c));
        services.AddAlias<RpcClient, RpcTestClient>();
        services.AddSingleton(c => new RpcClientPeerReconnectDelayer(c) {
            Delays = RetryDelaySeq.Fixed(0.05),
        });
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            UseRandomHandshakeIndex = true,
            ServerPeerShutdownTimeoutProvider = static _ => TimeSpan.FromSeconds(10),
        });
        return rpc;
    }

    public static RpcBuilder AddTestNetworkClient(
        this RpcBuilder rpc,
        RpcTestNetwork network,
        Func<IServiceProvider, RpcTestNetworkClientOptions>? optionsFactory = null)
    {
        var services = rpc.Services;
        services.AddSingleton(network);
        services.AddSingleton(optionsFactory, _ => RpcTestNetworkClientOptions.Default);
        if (services.HasService<RpcTestNetworkClient>())
            return rpc;

        services.AddSingleton(c => new RpcTestNetworkClient(c));
        services.AddAlias<RpcClient, RpcTestNetworkClient>();
        services.AddSingleton(c => new RpcClientPeerReconnectDelayer(c) {
            Delays = RetryDelaySeq.Fixed(0.05),
        });
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            UseRandomHandshakeIndex = true,
            ServerPeerShutdownTimeoutProvider = static _ => TimeSpan.FromSeconds(10),
        });
        return rpc;
    }
}
