using ActualLab.Rpc;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Testing.Logging;

namespace ActualLab.Tests.Rpc;

public class RpcCallLoggerTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    private readonly CapturingLoggerProvider _logs = new();

    private LogLevel CallLogLevel { get; set; } = LogLevel.Information;
    private bool MustFilterOutAllCalls { get; set; }

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddLogging(logging => logging.AddProvider(_logs));
        services.AddCommander().AddService<TestRpcService>();
        services.AddRpc().AddServerAndClient<ITestRpcService, TestRpcService>();
        var callLogLevel = CallLogLevel;
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            UseRandomHandshakeIndex = true,
            PeerFactory = (hub, route) => route.Ref.IsServer
                ? new RpcServerPeer(hub, route) { CallLogLevel = callLogLevel }
                : new RpcClientPeer(hub, route) { CallLogLevel = callLogLevel },
        });
        if (MustFilterOutAllCalls)
            services.AddSingleton(_ => RpcDiagnosticsOptions.Default with {
                CallLoggerFactory = static (peer, log, logLevel) => new RpcCallLogger(peer, log, logLevel) {
                    Filter = static (_, _) => false,
                },
            });
    }

    [Fact]
    public async Task CallsShouldBeLoggedOnBothPeersAtConfiguredLevel()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // act
        (await client.Div(6, 2)).Should().Be(3);

        // assert
        var lines = GetDivLogLines();
        lines.Should().Contain(x => x.StartsWith("I ") && x.Contains(nameof(RpcClientPeer)));
        lines.Should().Contain(x => x.StartsWith("I ") && x.Contains(nameof(RpcServerPeer)));
    }

    [Fact]
    public async Task CallsShouldNotBeLoggedWhenLevelIsNone()
    {
        // arrange
        CallLogLevel = LogLevel.None;
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // act
        (await client.Div(6, 2)).Should().Be(3);

        // assert
        GetDivLogLines().Should().BeEmpty();
    }

    [Fact]
    public async Task FilterShouldSuppressLogging()
    {
        // arrange
        MustFilterOutAllCalls = true;
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // act
        (await client.Div(6, 2)).Should().Be(3);

        // assert
        GetDivLogLines().Should().BeEmpty();
    }

    // Private methods

    private string[] GetDivLogLines()
        => _logs.Content
            .Split('\n')
            .Where(x => x.Contains($"{nameof(ITestRpcService)}.{nameof(ITestRpcService.Div)}"))
            .ToArray();
}
