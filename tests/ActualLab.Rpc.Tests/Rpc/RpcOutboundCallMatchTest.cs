using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcOutboundCallMatchTest
{
    [Fact]
    public async Task MatchWithoutCachedEntryShouldFailTheCall()
    {
        // arrange
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddLogging();
        serviceCollection.AddRpc().AddClient<ITestRpcService>();
        await using var services = serviceCollection.BuildServiceProvider();
        var hub = services.RpcHub();
        var context = new RpcOutboundContext(new RpcClientPeer(hub, RpcRef.NewClient("test").Route)) {
            CacheInfoCapture = new RpcCacheInfoCapture(RpcCacheEntry.RequestHash),
        };
        var methodDef = hub.ServiceRegistry[typeof(ITestRpcService)]
            .Methods.Single(x => x.MethodInfo.Name == nameof(ITestRpcService.Div));
        var call = context.PrepareCall(methodDef, ArgumentList.New((int?)6, 2))!;

        // act
        call.SetMatch(null);

        // assert
        call.ResultTask.IsFaulted.Should().BeTrue();
        call.ResultTask.Exception!.InnerException!.Message.Should().Contain("Match");
    }
}
