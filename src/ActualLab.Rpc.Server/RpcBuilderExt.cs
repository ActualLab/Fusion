namespace ActualLab.Rpc.Server;

/// <summary>
/// Extension methods for <see cref="RpcBuilder"/> to add RPC WebSocket server support.
/// </summary>
public static class RpcBuilderExt
{
    public static RpcWebSocketServerBuilder AddWebSocketServer(this RpcBuilder rpc)
        => new(rpc, null);

    public static RpcWebSocketServerBuilder AddWebSocketServer(this RpcBuilder rpc, bool exposeBackend)
    {
        var webSocketServer = new RpcWebSocketServerBuilder(rpc, null);
        if (exposeBackend)
            rpc.Services.ReplaceFactory<RpcWebSocketServerOptions>(
                static (_, optionsFactory) => optionsFactory.Invoke() with { ExposeBackend = true });
        return webSocketServer;
    }

    public static RpcBuilder AddWebSocketServer(this RpcBuilder rpc, Action<RpcWebSocketServerBuilder> configure)
        => new RpcWebSocketServerBuilder(rpc, configure).Rpc;

#if NET5_0_OR_GREATER
    public static RpcHttpServerBuilder AddHttpServer(this RpcBuilder rpc)
        => new(rpc, null);

    public static RpcHttpServerBuilder AddHttpServer(this RpcBuilder rpc, bool exposeBackend)
    {
        var httpServer = new RpcHttpServerBuilder(rpc, null);
        if (exposeBackend)
            rpc.Services.ReplaceFactory<RpcHttpServerOptions>(
                static (_, optionsFactory) => optionsFactory.Invoke() with { ExposeBackend = true });
        return httpServer;
    }

    public static RpcBuilder AddHttpServer(this RpcBuilder rpc, Action<RpcHttpServerBuilder> configure)
        => new RpcHttpServerBuilder(rpc, configure).Rpc;
#endif
}
