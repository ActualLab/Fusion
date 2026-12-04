namespace ActualLab.Fusion.Mesh.Tests;

public class RoutingTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task EveryShardCallShouldRunOnMappedNode()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var c = await mesh.AddNode("c");
        var client = await mesh.AddClient();

        // act & assert
        foreach (var caller in new[] { client, a, b, c })
            for (var shardIndex = 0; shardIndex < mesh.ShardScheme.ShardCount; shardIndex++) {
                var expectedNodeId = mesh.GetShardNode(shardIndex)!.Id.Value;
                var result = await caller.Service.GetDirect(shardIndex, "x");
                result.NodeId.Should().Be(expectedNodeId, $"shard #{shardIndex} is mapped there, caller: {caller}");
            }
    }

    [Fact]
    public async Task NodeCallShouldRunOnTargetNode()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var nodeRef = a.GetNodeRef(b.Id);

        // act
        var result1 = await a.Service.GetNodeId(b.Id);
        var result2 = await a.Service.GetNodeId(b.Id);
        var selfResult = await a.Service.GetNodeId(a.Id);

        // assert
        result1.Should().Be("b");
        result2.Should().Be("b");
        selfResult.Should().Be("a");
        a.GetNodeRef(b.Id).Should().BeSameAs(nodeRef);
    }

    [Fact]
    public async Task MovedShardShouldBeServedByNewNode()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var shardRef = client.GetShardRef(0);
        var route = shardRef.Route;
        (await client.Service.GetDirect(0, "x")).NodeId.Should().Be("a");

        // act
        await mesh.MoveShard(0, b);

        // assert
        client.GetShardRef(0).Should().BeSameAs(shardRef);
        route.IsChanged.Should().BeTrue();
        shardRef.Route.Version.Should().BeGreaterThan(route.Version);
        shardRef.Node!.Id.Value.Should().Be("b");
        (await client.Service.GetDirect(0, "x")).NodeId.Should().Be("b");
        (await a.Service.GetDirect(0, "x")).NodeId.Should().Be("b");
    }
}
