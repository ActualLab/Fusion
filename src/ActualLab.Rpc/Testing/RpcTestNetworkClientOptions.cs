namespace ActualLab.Rpc.Testing;

/// <summary>
/// Configuration options for <see cref="RpcTestNetworkClient"/>.
/// </summary>
public record RpcTestNetworkClientOptions
{
    public static RpcTestNetworkClientOptions Default { get; set; } = new();

    public string HostName { get; init; } = "";
    public Func<RpcClientPeer, string?> HostResolver { get; init; } = DefaultHostResolver;

    // Protected methods

    protected static string? DefaultHostResolver(RpcClientPeer peer)
        => peer.Ref.HostInfo;
}
