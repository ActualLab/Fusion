using ActualLab.Channels;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc.Testing;

/// <summary>
/// An <see cref="RpcClient"/> that connects a client peer to the <see cref="RpcHub"/> of another host
/// of the same <see cref="RpcTestNetwork"/>.
/// </summary>
public class RpcTestNetworkClient(IServiceProvider services) : RpcClient(services)
{
    public RpcTestNetwork Network { get; } = services.GetRequiredService<RpcTestNetwork>();
    public RpcTestNetworkClientOptions Options { get; } = services.GetRequiredService<RpcTestNetworkClientOptions>();

    public override async Task<RpcConnection> ConnectRemote(
        RpcClientPeer clientPeer,
        RpcPeerConnectionState connectionState,
        CancellationToken cancellationToken)
    {
        var serverHost = Options.HostResolver.Invoke(clientPeer);
        if (serverHost is null) {
            Log.LogWarning(
                "'{Route}': No host for ClientId='{ClientId}' - waiting for peer termination",
                clientPeer.Route, clientPeer.ClientId);
            await TaskExt.NeverEnding(cancellationToken).ConfigureAwait(false);
        }

        var channelPair = ChannelPair.CreateTwisted<ArrayOwner<byte>>(LocalChannelOptions);
        var serverHub = Network.Connect(Options.HostName, serverHost!, channelPair);
        var serverPeerRef = RpcRef.NewServer(clientPeer.ClientId, clientPeer.WireFormat.Key, clientPeer.Ref.IsBackend);
        var serverPeer = serverHub.GetServerPeer(serverPeerRef);

        var clientTransport = new RpcSimpleChannelTransport(clientPeer, channelPair.Channel1);
        var clientConnection = new RpcConnection(clientTransport, PropertyBag.Empty.KeylessSet((RpcPeer)clientPeer));
        var serverTransport = new RpcSimpleChannelTransport(serverPeer, channelPair.Channel2);
        var serverConnection = new RpcConnection(serverTransport, PropertyBag.Empty.KeylessSet((RpcPeer)serverPeer));
        await serverPeer.SetNextConnection(serverConnection, cancellationToken).ConfigureAwait(false);
        return clientConnection;
    }
}
