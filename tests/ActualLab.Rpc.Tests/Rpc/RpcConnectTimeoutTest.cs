using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Rpc;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
[Slow]
public class RpcConnectTimeoutTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private ParkingReconnectDelayer? _reconnectDelayer;

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var commander = services.AddCommander();
        commander.AddService<TestRpcService>();
        services.AddRpc().AddServerAndClient<ITestRpcService, TestRpcService>();
        // Reconnect attempts come well within every timeout used below, unless parked
        services.AddSingleton<RpcClientPeerReconnectDelayer>(c => _reconnectDelayer = new ParkingReconnectDelayer(c) {
            Delays = RetryDelaySeq.Fixed(0.25),
        });
    }

    [Fact]
    public async Task TimeoutResolutionTest()
    {
        // arrange
        await using var services = CreateServices();
        var serviceDef = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)];

        // act + assert: resolved method timeouts
        serviceDef["RenamedMethod"].OutboundCallTimeouts.ConnectTimeout.Should().Be(TimeSpan.FromSeconds(2.5));
        serviceDef["DelayWithConnectTimeout:2"].OutboundCallTimeouts.ConnectTimeout
            .Should().Be(TimeSpan.FromSeconds(1));
        serviceDef["Div:2"].OutboundCallTimeouts.ConnectTimeout
            .Should().Be(TimeSpanExt.Infinite, "the query default is no timeout");
        serviceDef["Div:2"].OutboundCallTimeouts.CacheFallbackDelay
            .Should().Be(TimeSpan.Zero, "the default is to serve the fallback at once");

        // act + assert: RpcCallTimeouts
        RpcCallTimeouts.None.ConnectTimeout.Should().Be(TimeSpanExt.Infinite);
        RpcCallTimeouts.None.CacheFallbackDelay.Should().Be(TimeSpan.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new RpcCallTimeouts { CacheFallbackDelay = TimeSpan.FromSeconds(-1) });
    }

    [Fact]
    public async Task ParkedReconnectFailsConnectWaitAtOnceTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        await clientPeer.WhenConnected(Timeout);

        // act + assert: a due reconnect
        // A reconnect attempt that is due in time is waited for
        await connection.Disconnect();
        var sw = Stopwatch.StartNew();
        await AssertConnectTimeout(() => clientPeer.WhenConnectedOrReroute(TimeSpan.FromSeconds(0.5)));
        sw.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(0.4));
        await connection.Connect();

        // act + assert: a parked reconnect
        // A reconnect parked past the deadline fails the wait at once
        _reconnectDelayer!.ParkDelay = TimeSpan.FromMinutes(1);
        await connection.Disconnect();
        sw.Restart();
        await AssertConnectTimeout(() => clientPeer.WhenConnectedOrReroute(TimeSpan.FromSeconds(5)));
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));

        // act + assert: un-parking
        // Un-parking (the attempt is due at once) lets a new wait proceed until the peer is back
        _reconnectDelayer.ParkDelay = null;
        _reconnectDelayer.CancelDelays();
        await clientPeer.ReconnectsAt.When(x => x == default).WaitAsync(Timeout);
        var whenConnected = clientPeer.WhenConnectedOrReroute(TimeSpan.FromSeconds(5));
        await Delay(0.3);
        whenConnected.IsCompleted.Should().BeFalse();
        await connection.Connect();
        (await whenConnected.WaitAsync(Timeout)).IsConnected().Should().BeTrue();
    }

    [Fact]
    public async Task ParkedReconnectPreservesCallerCancellationTest()
    {
        // arrange
        await using var services = CreateServices();
        var clientPeer = new TestClientPeer(services.RpcHub(), RpcRef.NewClient("parked-cancellation").Route);
        clientPeer.ParkReconnect();
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        // act + assert
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => clientPeer.WhenConnectedOrReroute(TimeSpan.FromSeconds(5), cancellationSource.Token));
        error.CancellationToken.Should().Be(cancellationSource.Token);
    }

    [Fact]
    public async Task ParkedReconnectPreservesRerouteTest()
    {
        // arrange
        await using var services = CreateServices();
        var rpcRef = new RoutedRpcRef() { HostInfo = "parked-reroute" }.Initialize();
        var route = rpcRef.Route;
        var clientPeer = new TestClientPeer(services.RpcHub(), route);
        clientPeer.ParkReconnect();
        route.MarkChanged();

        // act + assert
        await Assert.ThrowsAsync<RpcRerouteException>(
            () => clientPeer.WhenConnectedOrReroute(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task DisconnectedAtCallTimeFailsAfterConnectTimeoutTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await clientPeer.WhenConnected(Timeout);

        // act + assert: a call with ConnectTimeout
        // ConnectTimeout governs a reconnect exactly as it governs the first connection
        await connection.Disconnect();
        var sw = Stopwatch.StartNew();
        await AssertConnectTimeout(() => client.DelayWithConnectTimeout(TimeSpan.FromMilliseconds(100)));
        sw.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(0.9), "ConnectTimeout must run out first");
        clientPeer.OutboundCalls.Count.Should().Be(0, "the failed call must be unregistered");

        // act + assert: a call without ConnectTimeout
        // A call with the (infinite) query ConnectTimeout keeps waiting instead
        var callTask = client.Delay(TimeSpan.FromMilliseconds(100));
        await Delay(1.5);
        callTask.IsCompleted.Should().BeFalse();
        await connection.Connect();
        (await callTask.WaitAsync(Timeout)).Should().Be(TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task QueuedCallIsTimedFromItsSendTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await clientPeer.WhenConnected(Timeout);

        // act + assert: queue the call while disconnected
        await connection.Disconnect();
        var callTask = client.Delay(TimeSpan.FromSeconds(1));
        var call = clientPeer.OutboundCalls.Single(x => x.MethodDef.FullName.Contains("Delay"));
        var queuedAt = call.StartedAt;
        await Delay(0.5);
        call.IsSent.Should().BeFalse();
        call.StartedAt.Should().Be(queuedAt);

        // act + assert: connect
        await connection.Connect();
        await TestExt.When(() => {
            call.IsSent.Should().BeTrue();
            (call.StartedAt - queuedAt).Should().BeGreaterThan(TimeSpan.FromSeconds(0.4));
        }, Timeout);
        (await callTask.WaitAsync(Timeout)).Should().Be(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task MidCallDisconnectFailsAfterConnectTimeoutTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await clientPeer.WhenConnected(Timeout);

        // act + assert: a call with ConnectTimeout
        // ConnectTimeout caps a sent call's tolerance of a peer that went away, too
        var sw = Stopwatch.StartNew();
        var callTask = client.DelayWithConnectTimeout(TimeSpan.FromSeconds(3));
        await Delay(0.3);
        await connection.Disconnect();
        await AssertConnectTimeout(() => callTask);
        sw.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.2), "ConnectTimeout must run out first");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2.5));
        clientPeer.OutboundCalls.Count.Should().Be(0, "the failed call must be unregistered");

        // act + assert: a call without ConnectTimeout
        // A call with the (infinite) query ConnectTimeout survives the same disconnect
        await connection.Connect();
        callTask = client.Delay(TimeSpan.FromSeconds(1));
        await Delay(0.3);
        await connection.Disconnect();
        await Delay(1.5);
        callTask.IsCompleted.Should().BeFalse();
        await connection.Connect();
        (await callTask.WaitAsync(Timeout)).Should().Be(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task MidCallDisconnectReconnectWithinTimeoutCompletesTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await clientPeer.WhenConnected(Timeout);

        // act
        var callTask = client.DelayWithConnectTimeout(TimeSpan.FromSeconds(1));
        await Delay(0.3);
        await connection.Disconnect();
        await Delay(0.3);
        await connection.Connect(); // Within ConnectTimeout (1s)

        // assert
        (await callTask.WaitAsync(Timeout)).Should().Be(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ParkedReconnectFailsCallAtOnceTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await clientPeer.WhenConnected(Timeout);

        // act + assert: a sent call
        _reconnectDelayer!.ParkDelay = TimeSpan.FromMinutes(1); // As if the OS reported "offline"
        var callTask = client.DelayWithConnectTimeout(TimeSpan.FromSeconds(3));
        await Delay(0.3);
        await connection.Disconnect();
        var sw = Stopwatch.StartNew();
        await AssertConnectTimeout(() => callTask);
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(0.5),
            "a reconnect parked past the deadline fails a sent call at once");

        // act + assert: a call issued while parked
        // A call issued mid-outage wakes the watcher as it registers (Register -> Notify), so its
        // deadline is evaluated at once rather than at the next DisconnectCheckPeriod tick
        sw.Restart();
        await AssertConnectTimeout(() => client.DelayWithConnectTimeout(TimeSpan.FromMilliseconds(100)));
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2),
            "and a call issued while it is parked, too");

        // act + assert: un-parking
        _reconnectDelayer.ParkDelay = null;
        _reconnectDelayer.CancelDelays();
        await connection.Connect();
        (await client.DelayWithConnectTimeout(TimeSpan.FromMilliseconds(100)).WaitAsync(Timeout))
            .Should().Be(TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task ServerPeerOutageMustScanOnFirstPassTest()
    {
        // arrange
        await using var services = CreateServices();
        // A server peer has no ReconnectsAt, so the watcher's "did the reconnect move?" trigger is
        // always false for it - without an explicit first pass nothing would ever scan its calls
        var peer = new RpcServerPeer(services.RpcHub(), RpcRef.NewServer("test-client-id").Route);
        var method = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["DelayWithConnectTimeout:2"];
        var call = new RpcOutboundContext(peer)
            .PrepareCall(method, ArgumentList.New(TimeSpan.FromMilliseconds(10), default(CancellationToken)))!;
        var resultTask = call.Invoke();

        // act + assert
        using var cts = new CancellationTokenSource();
        _ = peer.OutboundCalls.HandleDisconnect(new RpcPeerConnectionState(), cts.Token);
        await AssertConnectTimeout(() => resultTask.WaitAsync(Timeout));
#if NET8_0_OR_GREATER
        await cts.CancelAsync().ConfigureAwait(false);
#else
        cts.Cancel();
#endif
    }

    // Private methods

    private static async Task AssertConnectTimeout(Func<Task> action)
    {
        var timeout = await Assert.ThrowsAsync<RpcTimeoutException>(action);
        timeout.TimeoutKind.Should().Be(RpcTimeoutKind.Connect);
    }

    // Nested types

    private sealed class RoutedRpcRef : RpcRef
    {
        protected override RpcRoute CreateRoute()
            => new(this);
    }

    private sealed class TestClientPeer(RpcHub hub, RpcRoute route) : RpcClientPeer(hub, route)
    {
        public void ParkReconnect()
            => SetReconnectsAt(ReconnectDelayer.Clock.Now + TimeSpan.FromMinutes(1));
    }
}
