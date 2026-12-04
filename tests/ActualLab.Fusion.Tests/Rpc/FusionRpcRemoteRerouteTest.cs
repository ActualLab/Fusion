using ActualLab.Rpc;
using ActualLab.Rpc.Testing;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests.Rpc;

// The compute-call counterpart of RpcRemoteRerouteTest (ActualLab.Tests): a compute method that throws
// RpcRerouteException on the server completes as a cancelled task, and the caller must still reroute.
public class FusionRpcRemoteRerouteTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private readonly RpcRef _serverRef = RpcRef.NewServer("test-compute-reroute", RpcTestBase.DefaultWireFormat);
    private readonly TestComputeRerouteRef _clientRef = new();

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var fusion = services.AddFusion();
        fusion.AddServerAndClient<ITestComputeRerouteService, TestComputeRerouteService>();
        services.AddSingleton<RpcOutboundCallOptions>(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = _ => _ => _clientRef,
            ReroutingDelays = RetryDelaySeq.Fixed(0.01),
        });
    }

    protected override void StartServices(IServiceProvider services)
    {
        var testClient = services.GetRequiredService<RpcTestClient>();
        _ = testClient.CreateConnection(_clientRef, _serverRef).Connect();
    }

    [Fact]
    public async Task RemoteRerouteFromComputeMethodShouldMakeCallerReroute()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestComputeRerouteService>();

        // act
        var computed = await Computed.Capture(() => client.RerouteOnce("key"))
            .AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        // assert
        computed.Value.Should().Be(2, "the first attempt must be rerouted rather than fail");
    }

    // Nested types

    // Its routes aren't static, so the client reroutes calls rather than failing them
    private sealed class TestComputeRerouteRef : RpcRef
    {
        public TestComputeRerouteRef()
        {
            HostInfo = "test-compute-reroute";
            UseReferentialEquality = true;
            Initialize();
        }

        protected override RpcRoute CreateRoute()
            => new(this);
    }
}

public interface ITestComputeRerouteService : IComputeService
{
    // Throws RpcRerouteException on the first call with a given key, returns the attempt number after that
    [ComputeMethod]
    public Task<int> RerouteOnce(string key, CancellationToken cancellationToken = default);
}

public class TestComputeRerouteService : ITestComputeRerouteService
{
    private readonly ConcurrentDictionary<string, int> _attempts = new(StringComparer.Ordinal);

    public virtual async Task<int> RerouteOnce(string key, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        var attempt = _attempts.AddOrUpdate(key, 1, static (_, n) => n + 1);
        if (attempt == 1)
            throw RpcRerouteException.MustReroute();

        return attempt;
    }
}
