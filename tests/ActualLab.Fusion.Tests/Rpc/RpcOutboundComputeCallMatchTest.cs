using ActualLab.Fusion.Tests.Services;
using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Fusion.Tests.Rpc;

public class RpcOutboundComputeCallMatchTest
{
    [Fact]
    public async Task MatchWithoutCachedEntryShouldFailTheCall()
    {
        // arrange
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddLogging();
        serviceCollection.AddFusion().AddClient<ICounterService>();
        await using var services = serviceCollection.BuildServiceProvider();
        var hub = services.RpcHub();
        var context = new RpcOutboundContext(new RpcClientPeer(hub, RpcRef.NewClient("test").Route)) {
            // This is what a call with no cached entry sends to get the result's hash
            CacheInfoCapture = new RpcCacheInfoCapture(RpcCacheEntry.RequestHash),
        };
        var methodDef = hub.ServiceRegistry[typeof(ICounterService)]["Get:2"];
        var call = context.PrepareCall(methodDef, ArgumentList.New("a", CancellationToken.None))!;

        // act
        call.SetMatch(null);

        // assert
        call.ResultTask.IsFaulted.Should().BeTrue();
        call.ResultTask.Exception!.InnerException!.Message.Should().Contain("Match");
    }
}
