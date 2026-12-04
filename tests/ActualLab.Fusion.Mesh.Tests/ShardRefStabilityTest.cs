using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ShardRefStabilityTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ShardRefShouldStayTheSameAcrossMovesAndRouteVersionShouldGrow()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        await mesh.MoveShard(0, a);
        var rpcRef = a.GetShardRef(0);
        var route1 = rpcRef.Route;
        var address = rpcRef.Address;
        route1.Node!.Id.Value.Should().Be("a");

        // act
        await mesh.MoveShard(0, b);
        await route1.WhenChanged.WaitAsync(Timeout);

        // assert
        a.GetShardRef(0).Should().BeSameAs(rpcRef);
        var route2 = rpcRef.Route;
        route2.Should().NotBeSameAs(route1);
        route2.Version.Should().Be(route1.Version + 1);
        route2.Node!.Id.Value.Should().Be("b");
        rpcRef.ToString().Should().Be(rpcRef.Address);
        rpcRef.Address.Should().Be(address);
    }

    [Fact]
    public async Task LocalAndRemoteRoutesShouldFlipWithShardAndKeepValue()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        await mesh.MoveShard(0, a);
        var rpcRef = a.GetShardRef(0);
        await a.Commander.Call(new ShardValueService_Set(0, "k", "v0"));
        var computed = await Computed.Capture(() => a.ShardValues().GetValue(0, "k"));
        computed.Value.NodeId.Should().Be("a");
        computed.Value.Value.Should().Be("v0");
        var peer1 = a.RpcHub.GetPeer(rpcRef);
        peer1.ConnectionKind.Should().Be(RpcPeerConnectionKind.Local);

        // act & assert: the shard moves to b, so it's remote for a
        await mesh.MoveShard(0, b);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        var onB = await computed.Update().AsTask().WaitAsync(Timeout);
        onB.Value.NodeId.Should().Be("b");
        onB.Value.Value.Should().Be("");
        var peer2 = a.RpcHub.GetPeer(rpcRef);
        peer2.Should().NotBeSameAs(peer1);
        peer2.ConnectionKind.Should().Be(RpcPeerConnectionKind.Remote);

        // act & assert: the shard moves back, so it's local again and a's value survived
        await mesh.MoveShard(0, a);
        await onB.WhenInvalidated().WaitAsync(Timeout);
        var onA = await onB.Update().AsTask().WaitAsync(Timeout);
        onA.Value.NodeId.Should().Be("a");
        onA.Value.Value.Should().Be("v0");
        var peer3 = a.RpcHub.GetPeer(rpcRef);
        peer3.Should().NotBeSameAs(peer2);
        peer3.ConnectionKind.Should().Be(RpcPeerConnectionKind.Local);
    }
}
