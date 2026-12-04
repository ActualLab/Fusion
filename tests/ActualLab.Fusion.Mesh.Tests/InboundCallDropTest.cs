using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class InboundCallDropTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PendingCheckDelay = TimeSpan.FromMilliseconds(500);

    [Fact(Timeout = 60_000)]
    public async Task DroppedInboundCallWithoutAllowResendShouldFailAfterReconnect()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh(waitingReroutes: true);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var call = client.ShardValues().GetValueNoResend(0, "block");
        _ = call.ContinueWith(static _ => { }, TaskScheduler.Default);
        await a.Gates["block"].WhenEntered().WaitAsync(Timeout);

        // act: the client goes offline, then the shard moves away from a, so the running call is rerouted
        mesh.Network.Cut(client.Endpoint, a.Endpoint);
        await mesh.MoveShard(0, b, a, b);
        await Task.Delay(3 * PendingCheckDelay);
        var isCompletedWhileOffline = call.IsCompleted;
        mesh.Network.Heal(client.Endpoint, a.Endpoint);

        // assert: a reports the call as unknown, and the client can't re-send it
        isCompletedWhileOffline.Should().BeFalse("the client is offline, so it can't know the outcome yet");
        var error = await call.Invoking(c => c.WaitAsync(Timeout)).Should().ThrowAsync<RpcException>();
        error.Which.Message.Should().Contain("AllowResend");
    }

    // Unlimited inbound reroutes: only the dead caller's call being dropped can release the key on b
    [Theory(Timeout = 60_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InboundCallOfGoneNodeShouldReleaseItsKey(bool isGraceful)
    {
        // arrange: a has a stale view, so its call reaches b after the shard moved to c
        await using var mesh = ShardValueMeshExt.NewShardValueMesh(waitingReroutes: true, reroutingDelay: 0.25);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var c = await mesh.AddNode("c");
        await mesh.MoveShard(0, b);
        await mesh.MoveShard(0, c, b, c);
        _ = a.ShardValues().GetValue(0, "key").ContinueWith(static _ => { }, TaskScheduler.Default);
        await Task.Delay(PendingCheckDelay);

        // act
        if (isGraceful)
            await mesh.StopGracefully(a);
        else
            await mesh.Crash(a);
        var startedAt = CpuTimestamp.Now;
        var result = await b.ShardValues().GetValue(0, "key").WaitAsync(Timeout);

        // assert
        result.NodeId.Should().Be("c");
        startedAt.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3),
            "the key must be released once the caller is gone, not when b's server peer times out");
    }

    [Fact(Timeout = 60_000)]
    public async Task InboundCallShouldFailWithRerouteAndReleaseItsKeyWhileItsPeerIsConnected()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh(reroutingDelay: 0.25);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        await mesh.MoveShard(0, b, a, b);
        var staleCall = client.ShardValues().GetValue(0, "key");
        _ = staleCall.ContinueWith(static _ => { }, TaskScheduler.Default);
        await Task.Delay(PendingCheckDelay);
        var hostCall = a.ShardValues().GetValue(0, "key");

        // act
        var hostResult = await hostCall.WaitAsync(Timeout);

        // assert: a gave up waiting for the shard, so its key is released, and the failed attempts aren't kept
        hostResult.NodeId.Should().Be("b");
        await Task.Delay(3000);
        var clientPeer = client.RpcHub.GetPeer(client.GetShardRef(0));
        clientPeer.OutboundCalls.Count.Should().BeLessThanOrEqualTo(2);

        // the client learns the new view and gets the result from the shard owner
        await mesh.Apply([client]);
        var result = await staleCall.WaitAsync(Timeout);
        result.NodeId.Should().Be("b");
    }
}
