using ActualLab.Rpc;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

// A server method that throws RpcRerouteException completes as a cancelled task (that's how async methods
// complete on an OperationCanceledException), and the caller must still get RpcRerouteException and reroute.
public class RpcRemoteRerouteTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    private readonly RpcRef _serverRef = RpcRef.NewServer("test-remote-reroute", RpcTestBase.DefaultWireFormat);
    private readonly TestRemoteRerouteRef _clientRef = new();

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var rpc = services.AddRpc();
        rpc.AddServerAndClient<ITestRemoteRerouteService, TestRemoteRerouteService>();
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoteRerouteShouldMakeCallerReroute(bool isAsync)
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestRemoteRerouteService>();

        // act
        var result = await client.RerouteOnce($"key-{isAsync}", isAsync).WaitAsync(TimeSpan.FromSeconds(10));

        // assert
        result.Should().Be(2, "the first attempt must be rerouted rather than fail");
    }

    // Nested types

    // Its routes aren't static, so the client reroutes calls rather than failing them
    private sealed class TestRemoteRerouteRef : RpcRef
    {
        public TestRemoteRerouteRef()
        {
            HostInfo = "test-remote-reroute";
            UseReferentialEquality = true;
            Initialize();
        }

        protected override RpcRoute CreateRoute()
            => new(this);
    }
}

public interface ITestRemoteRerouteService : IRpcService
{
    // Throws RpcRerouteException on the first call with a given key, returns the attempt number after that
    public Task<int> RerouteOnce(string key, bool isAsync);
}

public class TestRemoteRerouteService : ITestRemoteRerouteService
{
    private readonly ConcurrentDictionary<string, int> _attempts = new(StringComparer.Ordinal);

    public virtual Task<int> RerouteOnce(string key, bool isAsync)
    {
        var attempt = _attempts.AddOrUpdate(key, 1, static (_, n) => n + 1);
        if (!isAsync)
            return attempt == 1
                ? Task.FromException<int>(RpcRerouteException.MustReroute())
                : Task.FromResult(attempt);

        return RerouteOnceAsync(attempt);

        static async Task<int> RerouteOnceAsync(int attempt) {
            await Task.Yield();
            if (attempt == 1)
                throw RpcRerouteException.MustReroute();

            return attempt;
        }
    }
}
