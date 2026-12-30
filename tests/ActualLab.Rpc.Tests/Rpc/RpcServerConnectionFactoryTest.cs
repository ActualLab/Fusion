using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcServerConnectionFactoryTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(RpcTestTransport.WebSocket)]
    [InlineData(RpcTestTransport.Http)]
    public async Task FailingFactoryShouldNotLeakTheTransport(RpcTestTransport transportKind)
    {
        // arrange
        var transportSource = TaskCompletionSourceExt.New<RpcTransport>();
        await using var host = await NewRpcHost(
            h => h.AddService<ITestRpcService, TestRpcService>()
                .ConfigureServer(services => services.AddSingleton(_ => RpcPeerOptions.Default with {
                    ServerConnectionFactory = (_, transport, properties, _) => transportSource.TrySetResult(transport)
                        ? throw new InvalidOperationException("Failed.")
                        : Task.FromResult(new RpcConnection(transport, properties)),
                })),
            new RpcTestHostOptions { Transport = transportKind });

        // act
        var result = await host.Client<ITestRpcService>().Div(6, 2).WaitAsync(Timeout);

        // assert
        result.Should().Be(3, "the client must be able to connect again");
        var failedTransport = await transportSource.Task.WaitAsync(Timeout);
        await failedTransport.WhenCompleted.WaitAsync(Timeout);
    }
}
