using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ShardMoveValueTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ShardMovedAwayAndBackShouldRevealOriginalValueToClientComputed()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var initial = await client.Commander.Call(new ShardValueService_Set(0, "test-key", "value-from-a"));
        initial.NodeId.Should().Be("a");
        var computed = await Computed.Capture(() => client.ShardValues().GetValue(0, "test-key"));
        computed.Value.Should().Be(new NodeValue("a", "value-from-a"));
        (await client.ShardValues().GetValueDirect(0, "test-key")).Should().Be(new NodeValue("a", "value-from-a"));

        // act & assert: the shard moves to b, which has no value
        await mesh.MoveShard(0, b);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        var onB = await computed.Update().AsTask().WaitAsync(Timeout);
        onB.Value.Should().Be(new NodeValue("b", ""));
        (await client.ShardValues().GetValueDirect(0, "test-key")).Should().Be(new NodeValue("b", ""));

        // act & assert: the shard moves back, and a's value is visible again
        await mesh.MoveShard(0, a);
        await onB.WhenInvalidated().WaitAsync(Timeout);
        var onA = await onB.Update().AsTask().WaitAsync(Timeout);
        onA.Value.Should().Be(new NodeValue("a", "value-from-a"));
        (await client.ShardValues().GetValueDirect(0, "test-key")).Should().Be(new NodeValue("a", "value-from-a"));
    }

    [Fact]
    public async Task ShardMovedToNodeWithOtherValueShouldRevealThatValue()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        await mesh.MoveShard(1, b);
        await client.Commander.Call(new ShardValueService_Set(0, "key1", "a-value"));
        await client.Commander.Call(new ShardValueService_Set(1, "key1", "b-value"));
        var computed = await Computed.Capture(() => client.ShardValues().GetValue(0, "key1"));
        computed.Value.Should().Be(new NodeValue("a", "a-value"));

        // act
        await mesh.MoveShard(0, b);

        // assert
        await computed.WhenInvalidated().WaitAsync(Timeout);
        var updated = await computed.Update().AsTask().WaitAsync(Timeout);
        updated.Value.Should().Be(new NodeValue("b", "b-value"));
    }

    [Fact]
    public async Task CommandChainAcrossShardsShouldRunOnOwnersAndInvalidateOwnComputed()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        await mesh.MoveShard(1, b);
        await mesh.MoveShard(2, a);
        var computed = await Computed.Capture(() => a.ShardValues().GetValue(0, "k"));
        computed.Value.Value.Should().Be("");

        // act
        var result = await client.Commander.Call(new ShardValueService_Set(0, "k", "v", ExtraCount: 2));

        // assert
        result.Should().Be(new NodeValue("a", "v"));
        (await client.ShardValues().GetValueDirect(0, "k")).Should().Be(new NodeValue("a", "v"));
        (await client.ShardValues().GetValueDirect(1, "next_k")).Should().Be(new NodeValue("b", "v"));
        (await client.ShardValues().GetValueDirect(2, "next_next_k")).Should().Be(new NodeValue("a", "v"));
        await computed.WhenInvalidated().WaitAsync(Timeout);
        (await a.ShardValues().GetValue(0, "k")).Value.Should().Be("v");
    }
}
