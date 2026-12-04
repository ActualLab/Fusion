using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcInboundInvalidCallTypeCallTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task UnsupportedCallTypeShouldBeRejected()
    {
        // arrange
        await using var services = CreateServices();
        var hub = services.RpcHub();
        var peer = new RpcServerPeer(hub, RpcRef.NewServer("call-type").Route);
        var methodDef = GetDivMethodDef(hub);
        // A regular method accepts no downgrade, so any other call type id is invalid for it
        var message = new RpcInboundMessage(RpcCallTypeIds.Invalidate, 1, methodDef.Ref, default, null);

        // act
        var context = new RpcInboundContext(peer, message, default);
        var call = context.Call;
        var invokeTask = ((IRpcInboundNotFoundCall)call).InvokeImpl();

        // assert
        call.Should().BeOfType<RpcInboundInvalidCallTypeCall<Unit>>();
        call.DebugTypeName.Should().Be("<- [invalid call type]");
        context.MethodDef.Should().BeSameAs(services.GetRequiredService<RpcSystemCallSender>().NotFoundMethodDef);
        var error = await Assert.ThrowsAsync<RpcException>(() => invokeTask);
        error.Message.Should().StartWith("Invalid CallTypeId:").And.Contain(nameof(ITestRpcService.Div));
    }

    [Fact]
    public async Task MatchingCallTypeShouldBeAccepted()
    {
        // arrange
        await using var services = CreateServices();
        var hub = services.RpcHub();
        var peer = new RpcServerPeer(hub, RpcRef.NewServer("call-type").Route);
        var methodDef = GetDivMethodDef(hub);
        var message = new RpcInboundMessage(RpcCallTypeIds.Regular, 1, methodDef.Ref, default, null);

        // act
        var context = new RpcInboundContext(peer, message, default);

        // assert
        context.MethodDef.Should().BeSameAs(methodDef);
        context.Call.Should().NotBeAssignableTo<IRpcInboundNotFoundCall>();
    }

    // Private methods

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddCommander().AddService<TestRpcService>();
        services.AddRpc().AddServer<ITestRpcService, TestRpcService>();
        return services.BuildServiceProvider();
    }

    private static RpcMethodDef GetDivMethodDef(RpcHub hub)
        => hub.ServiceRegistry[typeof(ITestRpcService)].Methods
            .Single(m => m.MethodInfo.Name == nameof(ITestRpcService.Div));
}
