namespace ActualLab.Fusion.Mesh.Tests;

public class StaleViewTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PendingCheckDelay = TimeSpan.FromMilliseconds(500);

    [Fact(Timeout = 60_000)]
    public async Task StaleClientCallShouldKeepReroutingUntilViewUpdate()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        await mesh.MoveShard(0, b, a, b);

        // act
        var call = client.Service.GetDirect(0, "x");
        await Task.Delay(PendingCheckDelay);
        var isCompletedBeforeUpdate = call.IsCompleted;
        await mesh.Apply([client]);

        // assert
        isCompletedBeforeUpdate.Should().BeFalse("the client's view still maps the shard to a");
        (await call.WaitAsync(Timeout)).NodeId.Should().Be("b");
    }

    [Fact(Timeout = 60_000)]
    public async Task ClientViewAheadOfHostViewShouldWaitForHostViewUpdate()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureWaitingReroutes);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        await mesh.MoveShard(0, b, client, a);
        client.GetShardRef(0).Node!.Id.Value.Should().Be("b");
        b.GetShardRef(0).Node!.Id.Value.Should().Be("a");

        // act
        var call = client.Service.GetDirect(0, "x");
        await Task.Delay(PendingCheckDelay);

        // assert
        call.IsCompleted.Should().BeFalse("b's view still maps the shard to a");
        await mesh.Apply([b]);
        (await call.WaitAsync(Timeout)).NodeId.Should().Be("b");
    }

    [Fact(Timeout = 60_000)]
    public async Task InboundCallShouldNotHoldItsKeyAfterItsPeerIsGone()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureWaitingReroutes);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        await mesh.MoveShard(0, b, a, b);

        var staleCall = client.Service.Get(0, "key");
        _ = staleCall.ContinueWith(static _ => { }, TaskScheduler.Default);
        await Task.Delay(PendingCheckDelay);
        staleCall.IsCompleted.Should().BeFalse("a neither owns the shard nor can reroute an inbound call");

        var hostCall = a.Service.Get(0, "key");
        await Task.Delay(PendingCheckDelay);
        hostCall.IsCompleted.Should().BeFalse("the inbound call holds the lock of the same compute input");

        // act
        await client.DisposeAsync();

        // assert
        var result = await hostCall.WaitAsync(Timeout);
        result.NodeId.Should().Be("b");
    }

    [Fact(Timeout = 60_000)]
    public async Task DroppedInboundCallShouldBeResentAfterClientReconnects()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureWaitingReroutes);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        await mesh.MoveShard(0, b, a, b);
        var staleCall = client.Service.Get(0, "key");
        await Task.Delay(PendingCheckDelay);
        staleCall.IsCompleted.Should().BeFalse("a neither owns the shard nor can reroute an inbound call");

        // act
        mesh.Network.Cut(client.Endpoint, a.Endpoint);
        await mesh.MoveShard(0, a);
        mesh.Network.Heal(client.Endpoint, a.Endpoint);

        // assert
        var result = await staleCall.WaitAsync(Timeout);
        result.NodeId.Should().Be("a");
    }

    // Private methods

    private static void ConfigureWaitingReroutes(TestMeshNode node, IServiceCollection services)
        => services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = MeshRouter.RouterFactory,
            ReroutingDelays = RetryDelaySeq.Fixed(0.05),
            MaxInboundReroutes = int.MaxValue,
        });
}
