using ActualLab.Testing.Logging;

namespace ActualLab.Tests.Rpc;

public class RpcWebHostTest
{
    [Fact]
    public void UsesOnlyBaseServiceLoggingProviders()
    {
        // arrange
        var loggerProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging
            .ClearProviders()
            .AddProvider(loggerProvider));

        // act
        using var host = new RpcWebHost(services);

        // assert
        host.Services.GetServices<ILoggerProvider>()
            .Should()
            .Equal(loggerProvider);
    }
}
