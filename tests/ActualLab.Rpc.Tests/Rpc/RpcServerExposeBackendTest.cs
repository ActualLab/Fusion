#if NET5_0_OR_GREATER
using ActualLab.Rpc;
using ActualLab.Rpc.Server;

namespace ActualLab.Tests.Rpc;

[Regression]
public class RpcServerExposeBackendTest
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExposeBackendShouldKeepOptionsConfiguredBefore(bool asInstance)
    {
        // arrange
        var services = new ServiceCollection();
        var webSocketServerOptions = RpcWebSocketServerOptions.Default with {
            OriginValidator = RpcWebSocketServerOriginValidators.SameOrigin,
        };
        var httpServerOptions = RpcHttpServerOptions.Default with { MustRejectOnApplicationStopping = false };
        if (asInstance)
            services.AddSingleton(webSocketServerOptions).AddSingleton(httpServerOptions);
        else
            services.AddSingleton(_ => webSocketServerOptions).AddSingleton(_ => httpServerOptions);

        // act
        services.AddRpc().AddWebSocketServer(exposeBackend: true);
        services.AddRpc().AddHttpServer(exposeBackend: true);

        // assert
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<RpcWebSocketServerOptions>()
            .Should().Be(webSocketServerOptions with { ExposeBackend = true });
        provider.GetRequiredService<RpcHttpServerOptions>()
            .Should().Be(httpServerOptions with { ExposeBackend = true });
    }

    [Fact]
    public void ConfigureCalledAfterExposeBackendShouldReplaceOptions()
    {
        // arrange
        var services = new ServiceCollection();

        // act
        services.AddRpc().AddWebSocketServer(exposeBackend: true).Configure(_ => RpcWebSocketServerOptions.Default);
        services.AddRpc().AddHttpServer(exposeBackend: true).Configure(_ => RpcHttpServerOptions.Default);

        // assert
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<RpcWebSocketServerOptions>().ExposeBackend.Should().BeFalse();
        provider.GetRequiredService<RpcHttpServerOptions>().ExposeBackend.Should().BeFalse();
    }
}
#endif
