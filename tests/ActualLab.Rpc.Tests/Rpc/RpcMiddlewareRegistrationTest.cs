using ActualLab.Rpc;
using ActualLab.Rpc.Middlewares;

namespace ActualLab.Tests.Rpc;

public class RpcMiddlewareRegistrationTest
{
    [Fact]
    public async Task RemoveMiddlewareShouldRemoveEveryKindOfRegistration()
    {
        // arrange
        var services = new ServiceCollection();
        var rpc = services.AddRpc();
        rpc.AddMiddleware<RpcInboundCallDelayer>(); // By type
        services.AddSingleton<IRpcMiddleware>(new RpcInboundCallDelayer()); // By instance

        // act
        rpc.RemoveMiddleware<RpcRouteValidator>(); // Registered with a factory
        rpc.RemoveMiddleware<RpcInboundCallDelayer>();

        // assert
        await using var c = services.BuildServiceProvider();
        c.GetServices<IRpcMiddleware>().Should().ContainSingle()
            .Which.Should().BeOfType<RpcArgumentNullabilityValidator>();
    }
}
