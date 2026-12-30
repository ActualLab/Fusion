using ActualLab.Rpc.Clients;

namespace ActualLab.Rpc.Server;

/// <summary>
/// Configuration options for <see cref="RpcWebSocketServer"/>, including
/// request paths, backend exposure, and connection parameters.
/// </summary>
public record RpcWebSocketServerOptions
{
    public static RpcWebSocketServerOptions Default { get; set; } = new();

    public bool ExposeBackend { get; init; } = false;
    public string RequestPath { get; init; } = RpcWebSocketClientOptions.Default.RequestPath;
    public string BackendRequestPath { get; init; } = RpcWebSocketClientOptions.Default.BackendRequestPath;
    public string WireFormatParameterName { get; init; } = RpcWebSocketClientOptions.Default.WireFormatParameterName;
    public string ClientIdParameterName { get; init; } = RpcWebSocketClientOptions.Default.ClientIdParameterName;
    public string ReconnectProofCounterParameterName { get; init; }
        = RpcWebSocketClientOptions.Default.ReconnectProofCounterParameterName;
    public string ReconnectProofParameterName { get; init; }
        = RpcWebSocketClientOptions.Default.ReconnectProofParameterName;

    // Turn this off if some clients don't speak the reconnect proof protocol. An invalid proof is rejected
    // even with false, so this doesn't replace sticky routing: see "RequireReconnectProof" in docs/PartR-CO.md.
    public bool RequireReconnectProof { get; init; } = true;
    public RpcWebSocketServerOriginValidator OriginValidator { get; init; }
        = RpcWebSocketServerDefaultDelegates.OriginValidator;

    // Logs one startup warning when nothing validates the Origin of the upgrade request. Turn it
    // off for a server whose connections carry no ambient credentials - a backend-only endpoint,
    // or one where every call authenticates itself - since cross-site WebSocket hijacking needs
    // the browser to attach something the attacker doesn't have.
    public bool WarnOnUnvalidatedOrigin { get; init; } = true;

    // Answers every new connection with 503 once IHostApplicationLifetime.ApplicationStopping fires,
    // so a client that lands on a draining replica during a rolling restart retries elsewhere
    // instead of being accepted and cut off seconds later.
    public bool MustRejectOnApplicationStopping { get; init; } = true;
#if NET6_0_OR_GREATER
    public RpcWebSocketServerAcceptContextFactory ConfigureWebSocket { get; init; }
        = RpcWebSocketServerDefaultDelegates.AcceptContextFactory;
#endif
}
