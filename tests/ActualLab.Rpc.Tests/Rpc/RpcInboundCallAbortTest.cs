using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

public class RpcInboundCallAbortTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var commander = services.AddCommander();
        commander.AddService<TestRpcService>();

        var rpc = services.AddRpc();
        rpc.AddServerAndClient<ITestRpcService, TestRpcService>();
    }

    [Fact]
    public async Task PeerStopShouldCancelRunningInboundCalls()
    {
        // arrange
        await using var services = CreateServices();
        var serverPeer = GetServerPeer(services);
        var client = services.RpcHub().GetClient<ITestRpcService>();
        _ = client.Delay(TimeSpan.FromSeconds(30));
        await TestExt.When(
            () => serverPeer.InboundCalls.Count.Should().Be(1),
            TimeSpan.FromSeconds(5));
        var call = serverPeer.InboundCalls.Single();
        call.CallCancelToken.IsCancellationRequested.Should().BeFalse();

        // act
        var stopTask = serverPeer.Stop();

        // assert
        call.CallCancelToken.IsCancellationRequested.Should().BeTrue(
            "stopping the peer must cancel its inbound calls right away, on the stopping thread");
        await stopTask.WaitAsync(TimeSpan.FromSeconds(5));
        serverPeer.InboundCalls.Count.Should().Be(0);
    }

    [Fact]
    public async Task SamePeerReconnectShouldKeepRunningInboundCalls()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var serverPeer = connection.ServerPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        var callTask = client.Delay(TimeSpan.FromSeconds(1.5));
        await TestExt.When(
            () => serverPeer.InboundCalls.Count.Should().Be(1),
            TimeSpan.FromSeconds(5));
        var call = serverPeer.InboundCalls.Single();

        // act
        await connection.Reconnect();
        (await client.Add(1, 1)).Should().Be(2); // Ensures the reconnect is fully processed

        // assert
        call.CallCancelToken.IsCancellationRequested.Should().BeFalse();
        (await callTask.WaitAsync(TimeSpan.FromSeconds(10))).Should().Be(TimeSpan.FromSeconds(1.5));
    }

    [Fact(Timeout = 30_000)]
    public async Task CallCountLimitResetShouldCancelRunningInboundCalls()
    {
        // arrange
        const int callCountLimit = 2;
        await using var services = CreateServices(services => services.AddSingleton(_ => new RpcLimits(false) {
            CallCountLimit = callCountLimit,
            ObjectReleasePeriod = TimeSpan.FromSeconds(1),
        }));
        var serverPeer = GetServerPeer(services);
        var client = services.RpcHub().GetClient<ITestRpcService>();
        (await client.Add(1, 1)).Should().Be(2); // Ensures both peers are connected

        // act
        // The client peer shares RpcLimits with the server one, so real Delay calls would make it
        // exceed the limit with its outbound calls too. If its check fires first, it disconnects,
        // RpcTestConnection doesn't reconnect, and the server peer never runs its own check.
        // Registering the calls on the server peer only leaves the client peer under the limit.
        var processTasks = Enumerable.Range(0, callCountLimit + 3)
            .Select(i => StartDelayInboundCall(serverPeer, 1_000_000 + i))
            .ToList();
        serverPeer.InboundCalls.Count.Should().Be(callCountLimit + 3);
        var calls = serverPeer.InboundCalls.ToList();

        // assert
        await TestExt.When(
            () => calls.Should().AllSatisfy(x => x.CallCancelToken.IsCancellationRequested.Should().BeTrue()),
            TimeSpan.FromSeconds(10));
        await Task.WhenAll(processTasks).WaitAsync(TimeSpan.FromSeconds(5));
        serverPeer.InboundCalls.Count.Should().Be(0);
    }

    [Fact(Timeout = 30_000)]
    public async Task CallCountLimitShouldBeEnforcedWhenPeerReconnectsOften()
    {
        // arrange
        const int callCountLimit = 2;
        var checkPeriod = TimeSpan.FromSeconds(1);
        await using var services = CreateServices(services => services.AddSingleton(_ => new RpcLimits(false) {
            CallCountLimit = callCountLimit,
            ObjectReleasePeriod = checkPeriod,
        }));
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var serverPeer = connection.ServerPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        (await client.Add(1, 1)).Should().Be(2); // Ensures both peers are connected

        // act
        // Every connection lives ~250ms, i.e. far less than checkPeriod
        var reconnectCount = 0;
        var maxConnectionDuration = TimeSpan.Zero;
        using var stopReconnectsCts = new CancellationTokenSource();
        var reconnectTask = Task.Run(async () => {
            var stopToken = stopReconnectsCts.Token;
            while (!stopToken.IsCancellationRequested) {
                await connection.Reconnect(stopToken).SilentAwait(false);
                var connectedAt = CpuTimestamp.Now;
                Interlocked.Increment(ref reconnectCount);
                await Task.Delay(200, stopToken).SilentAwait(false);
                var connectionDuration = connectedAt.Elapsed;
                if (connectionDuration > maxConnectionDuration)
                    maxConnectionDuration = connectionDuration;
            }
        }, CancellationToken.None);
        await TestExt.When(
            () => Volatile.Read(ref reconnectCount).Should().BeGreaterThanOrEqualTo(2),
            TimeSpan.FromSeconds(5));

        // See CallCountLimitResetShouldCancelRunningInboundCalls for why the calls are registered directly
        var reconnectCountAtStart = Volatile.Read(ref reconnectCount);
        var processTasks = Enumerable.Range(0, callCountLimit + 3)
            .Select(i => StartDelayInboundCall(serverPeer, 2_000_000 + i))
            .ToList();
        var calls = serverPeer.InboundCalls.ToList();
        calls.Count.Should().Be(callCountLimit + 3);

        // assert
        int reconnectCountAtCancel;
        try {
            await TestExt.When(
                () => calls.Should().AllSatisfy(x => x.CallCancelToken.IsCancellationRequested.Should().BeTrue()),
                checkPeriod * 5);
            reconnectCountAtCancel = Volatile.Read(ref reconnectCount);
        }
        finally {
            stopReconnectsCts.Cancel();
            await reconnectTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        reconnectCountAtCancel.Should().BeGreaterThanOrEqualTo(2);
        Out.WriteLine(
            $"Reconnects: {reconnectCountAtCancel} ({reconnectCountAtCancel - reconnectCountAtStart} with the calls), "
            + $"longest connection: {maxConnectionDuration.ToShortString()}");
        maxConnectionDuration.Should().BeLessThan(checkPeriod,
            "the test needs every connection to end before the per-connection wait of the old code would elapse");
        await Task.WhenAll(processTasks).WaitAsync(TimeSpan.FromSeconds(5));
        serverPeer.InboundCalls.Count.Should().Be(0);
    }

    [Fact]
    public async Task CallRegisteredAfterPeerChangeShouldBeCancelled()
    {
        // arrange
        await using var services = CreateServices();
        var serverPeer = GetServerPeer(services);
        var methodDef = serverPeer.Hub.ServiceRegistry[typeof(ITestRpcService)][
            typeof(ITestRpcService).GetMethod(nameof(ITestRpcService.Delay))!];
        using var peerChangedCts = new CancellationTokenSource();
        peerChangedCts.Cancel();
        var message = new RpcInboundMessage(methodDef.CallType.Id, 1_000_000, methodDef.Ref, default, null) {
            Arguments = ArgumentList.New(TimeSpan.FromSeconds(30), CancellationToken.None),
        };
        var call = new RpcInboundContext(serverPeer, message, peerChangedCts.Token).Call;

        // act
        var processTask = call.Process(CancellationToken.None);

        // assert
        call.CallCancelToken.IsCancellationRequested.Should().BeTrue();
        await processTask.WaitAsync(TimeSpan.FromSeconds(5));
        serverPeer.InboundCalls.Get(call.Id).Should().BeNull();
    }

    // Private methods

    private static RpcPeer GetServerPeer(IServiceProvider services)
        => services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ServerPeer;

    private static Task StartDelayInboundCall(RpcPeer serverPeer, long callId)
    {
        var methodDef = serverPeer.Hub.ServiceRegistry[typeof(ITestRpcService)][
            typeof(ITestRpcService).GetMethod(nameof(ITestRpcService.Delay))!];
        var message = new RpcInboundMessage(methodDef.CallType.Id, callId, methodDef.Ref, default, null) {
            Arguments = ArgumentList.New(TimeSpan.FromSeconds(30), CancellationToken.None),
        };
        var call = new RpcInboundContext(serverPeer, message, CancellationToken.None).Call;
        return call.Process(CancellationToken.None);
    }
}
