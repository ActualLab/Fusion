using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcCallHandlerTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task HandlerShouldExposeMethodHubAndServices()
    {
        // arrange
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddRpc().AddServer<ITestRpcService, TestRpcService>().Services
            .BuildServiceProvider();
        var hub = services.RpcHub();
        var methodDef = hub.ServiceRegistry[typeof(ITestRpcService)].Methods.First();

        // act
        var handler = new TestCallHandler(methodDef);

        // assert
        handler.MethodDef.Should().BeSameAs(methodDef);
        handler.Hub.Should().BeSameAs(hub);
        handler.Services.Should().BeSameAs(hub.Services);
        ((IHasServices)handler).Services.Should().BeSameAs(hub.Services);
        handler.GetLog().Should().NotBeNull();
    }

    // Nested types

    private sealed class TestCallHandler(RpcMethodDef methodDef) : RpcCallHandler(methodDef)
    {
        public ILogger GetLog()
            => Log;
    }
}
