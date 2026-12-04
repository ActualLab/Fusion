#if NETCOREAPP
using ActualLab.Rpc;
using ActualLab.Rpc.Server;
using ActualLab.Testing.Logging;
using Microsoft.AspNetCore.Builder;

namespace ActualLab.Tests.Rpc;

public class RpcWebSocketServerOriginWarningTest
{
    [Fact]
    public async Task WarnsWhenNothingValidatesTheOrigin()
    {
        // act
        var log = await Resolve(new RpcWebSocketServerOptions {
            OriginValidator = RpcWebSocketServerOriginValidators.AllowAll,
        });

        // assert
        log.Should().Contain("OriginValidator");
    }

    [Fact]
    public async Task DoesNotWarnWhenOriginIsValidated()
    {
        // act
        var log = await Resolve(new RpcWebSocketServerOptions {
            OriginValidator = RpcWebSocketServerOriginValidators.SameOrigin,
        });

        // assert
        log.Should().BeEmpty();
    }

    [Fact]
    public async Task DoesNotWarnWhenTheWarningIsTurnedOff()
    {
        // act
        var log = await Resolve(new RpcWebSocketServerOptions {
            OriginValidator = RpcWebSocketServerOriginValidators.AllowAll,
            WarnOnUnvalidatedOrigin = false,
        });

        // assert
        log.Should().BeEmpty();
    }

    [Fact]
    public async Task DoesNotWarnWhenWebSocketOptionsCarryAllowedOrigins()
    {
        // act
        var log = await Resolve(
            new RpcWebSocketServerOptions { OriginValidator = RpcWebSocketServerOriginValidators.AllowAll },
            services => services.Configure<WebSocketOptions>(
                o => o.AllowedOrigins.Add("https://example.com")));

        // assert
        log.Should().BeEmpty();
    }

    // Private methods

    private static async Task<string> Resolve(
        RpcWebSocketServerOptions options,
        Action<IServiceCollection>? configureServices = null)
    {
        var loggerProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.ClearProviders().AddProvider(loggerProvider));
        services.AddRpc().AddWebSocketServer();
        services.AddSingleton(_ => options);
        configureServices?.Invoke(services);
        await using var serviceProvider = services.BuildServiceProvider();

        // The warning is emitted by the constructor, and the server is a singleton -
        // so resolving it once is the whole trigger.
        _ = serviceProvider.GetRequiredService<RpcWebSocketServer>();
        return loggerProvider.Content;
    }
}
#endif
