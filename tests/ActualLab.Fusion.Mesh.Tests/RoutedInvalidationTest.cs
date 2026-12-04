using ActualLab.CommandR.Operations;
using ActualLab.Fusion.Operations.Internal;
using ActualLab.Interception;

namespace ActualLab.Fusion.Mesh.Tests;

public class RoutedInvalidationTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task RoutedInvalidationShouldReachNodeThatOwnsTheValue()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        await mesh.MoveShard(1, a);
        await a.Commander.Call(new ShardValueService_Set(1, "k", "v"));
        var computed = await Computed.Capture(() => a.ShardValues().GetValue(1, "k"));
        computed.Value.NodeId.Should().Be("a");
        computed.Value.Value.Should().Be("v");
        computed.IsConsistent().Should().BeTrue();

        // act
        var records = await CollectInvalidationCalls(b, 1, "k");
        await b.Services.GetRequiredService<FusionOperationCompletionHandler>()
            .ApplyRoutedInvalidations(records);

        // assert
        records.Count.Should().Be(1);
        records[0].MethodName.Should().Be("GetValue:3");
        await computed.WhenInvalidated().WaitAsync(Timeout);
    }

    [Fact]
    public async Task RoutedInvalidationShouldLeaveOtherKeysAlone()
    {
        // arrange
        await using var mesh = ShardValueMeshExt.NewShardValueMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        await mesh.MoveShard(1, a);
        await a.Commander.Call(new ShardValueService_Set(1, "k", "v"));
        await a.Commander.Call(new ShardValueService_Set(1, "other", "v"));
        var cInvalidated = await Computed.Capture(() => a.ShardValues().GetValue(1, "k"));
        var cKept = await Computed.Capture(() => a.ShardValues().GetValue(1, "other"));

        // act
        var records = await CollectInvalidationCalls(b, 1, "k");
        await b.Services.GetRequiredService<FusionOperationCompletionHandler>()
            .ApplyRoutedInvalidations(records);

        // assert
        await cInvalidated.WhenInvalidated().WaitAsync(Timeout);
        cKept.IsConsistent().Should().BeTrue();
    }

    // Private methods

    private static async Task<ImmutableList<ServiceCall>> CollectInvalidationCalls(
        TestMeshNode node, int shardKey, string key)
    {
        var service = node.ShardValues();
        var context = new DeferredInvalidationContext {
            Mode = DeferredInvalidationMode.Distributed,
        };
        using (context.Activate())
            Invalidation.Defer(() => _ = service.GetValue(shardKey, key, default));

        return await context.CollectInvalidationCalls();
    }
}
