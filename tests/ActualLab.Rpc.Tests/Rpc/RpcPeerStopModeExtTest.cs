using ActualLab.Rpc;

namespace ActualLab.Tests.Rpc;

public class RpcPeerStopModeExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task AutoStopModeShouldDependOnPeerSide()
    {
        // arrange
        await using var services = new ServiceCollection().AddRpc().Services.BuildServiceProvider();
        var hub = services.RpcHub();
        var clientPeer = new RpcClientPeer(hub, RpcRef.NewClient("stop-mode").Route);
        var serverPeer = new RpcServerPeer(hub, RpcRef.NewServer("stop-mode").Route);

        // act
        var clientStopMode = RpcPeerStopModeExt.ComputeFor(clientPeer);
        var serverStopMode = RpcPeerStopModeExt.ComputeFor(serverPeer);

        // assert
        clientPeer.StopMode.Should().Be(RpcPeerStopMode.Auto);
        clientStopMode.Should().Be(RpcPeerStopMode.CancelInboundCalls);
        serverStopMode.Should().Be(RpcPeerStopMode.KeepInboundCallsIncomplete);
    }

    [Fact]
    public async Task ExplicitStopModeShouldWin()
    {
        // arrange
        await using var services = new ServiceCollection().AddRpc().Services.BuildServiceProvider();
        var hub = services.RpcHub();
        var serverPeer = new RpcServerPeer(hub, RpcRef.NewServer("stop-mode").Route) {
            StopMode = RpcPeerStopMode.CancelInboundCalls,
        };

        // act
        var stopMode = RpcPeerStopModeExt.ComputeFor(serverPeer);

        // assert
        stopMode.Should().Be(RpcPeerStopMode.CancelInboundCalls);
    }
}
