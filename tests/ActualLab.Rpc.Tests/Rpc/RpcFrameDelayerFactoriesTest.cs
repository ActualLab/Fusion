using ActualLab.Rpc;

namespace ActualLab.Tests.Rpc;

public class RpcFrameDelayerFactoriesTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task AutoShouldPickDelayerByPeerKind()
    {
        // arrange
        await using var services = new ServiceCollection().AddRpc().Services.BuildServiceProvider();
        var hub = services.RpcHub();
        var clientPeer = new RpcClientPeer(hub, RpcRef.NewClient("delayer").Route);
        var serverPeer = new RpcServerPeer(hub, RpcRef.NewServer("delayer").Route);
        var backendPeer = new RpcClientPeer(hub, RpcRef.NewClient("delayer", isBackend: true).Route);

        // act
        var clientFactory = RpcFrameDelayerFactories.Auto(clientPeer, PropertyBag.Empty);
        var serverFactory = RpcFrameDelayerFactories.Auto(serverPeer, PropertyBag.Empty);
        var backendFactory = RpcFrameDelayerFactories.Auto(backendPeer, PropertyBag.Empty);

        // assert
        clientFactory.Should().BeSameAs(RpcFrameDelayerFactories.Yield);
        serverFactory.Should().BeSameAs(RpcFrameDelayerFactories.NextTick);
        backendFactory.Should().BeNull();
    }
}
