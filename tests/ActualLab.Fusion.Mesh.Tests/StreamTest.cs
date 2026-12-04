namespace ActualLab.Fusion.Mesh.Tests;

// Calls are rerouted, streams aren't: a stream stays pinned to the node that produced it,
// so a route change of its peer fails the enumeration with RpcRerouteException.
public class StreamTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task NodeStreamShouldFailWithRerouteWhenNodeLeaves()
    {
        // arrange
        await using var mesh = new TestMesh();
        await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var stream = await client.Service.GetNodeStream(b.Id, "s");
        await using var enumerator = stream.GetAsyncEnumerator();
        (await enumerator.MoveNextAsync().AsTask().WaitAsync(Timeout)).Should().BeTrue();
        enumerator.Current.Should().Be("b:0");
        var moveNextTask = enumerator.MoveNextAsync().AsTask();
        await b.Gates["s"].WhenEntered().WaitAsync(Timeout);

        // act
        await mesh.RemoveNode(b);

        // assert
        await Assert.ThrowsAsync<RpcRerouteException>(() => moveNextTask.WaitAsync(Timeout));
    }

    [Fact]
    public async Task ShardStreamShouldFailWithRerouteWhenShardMoves()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var stream = await client.Service.GetStream(0, "s");
        await using var enumerator = stream.GetAsyncEnumerator();
        (await enumerator.MoveNextAsync().AsTask().WaitAsync(Timeout)).Should().BeTrue();
        enumerator.Current.Should().Be("a:0");
        var moveNextTask = enumerator.MoveNextAsync().AsTask();
        await a.Gates["s"].WhenEntered().WaitAsync(Timeout);

        // act
        await mesh.MoveShard(0, b);

        // assert
        await Assert.ThrowsAsync<RpcRerouteException>(() => moveNextTask.WaitAsync(Timeout));
        b.Gates["s"].Open();
        var nextStream = await client.Service.GetStream(0, "s").WaitAsync(Timeout);
        var items = await nextStream.ToListAsync().AsTask().WaitAsync(Timeout);
        items.Should().Equal("b:0", "b:1");
    }

    [Fact]
    public async Task ShardStreamShouldCompleteWhenRouteIsIntact()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        a.Gates["s"].Open();

        // act
        var stream = await client.Service.GetStream(0, "s");
        var items = await stream.ToListAsync().AsTask().WaitAsync(Timeout);

        // assert
        items.Should().Equal("a:0", "a:1");
    }
}
