using ActualLab.Rpc;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

public class RpcRemoteExecutionModeTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var rpc = services.AddRpc();
        rpc.AddServerAndClient<ITestRemoteExecService, TestRemoteExecService>();
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            UseRandomHandshakeIndex = true,
            PeerFactory = (hub, route) => route.Ref.IsServer
                ? new RpcServerPeer(hub, route)
                : new RpcClientPeer(hub, route),
        });
    }

    [Fact]
    public async Task AttributeTest()
    {
        // arrange
        await using var services = CreateServices();
        var hub = services.RpcHub();
        var serviceDef = hub.ServiceRegistry[typeof(ITestRemoteExecService)];

        // act + assert
        // Methods with explicit attributes
        serviceDef["NoneDelay:2"].RemoteExecutionMode.Should().Be((RpcRemoteExecutionMode)0);
        serviceDef["AwaitOnlyDelay:2"].RemoteExecutionMode.Should().Be(RpcRemoteExecutionMode.AwaitForConnection);
        serviceDef["ReconnectDelay:2"].RemoteExecutionMode.Should().Be(
            RpcRemoteExecutionMode.AwaitForConnection | RpcRemoteExecutionMode.AllowReconnect);

        // Default method
        serviceDef["DefaultDelay:2"].RemoteExecutionMode.Should().Be(RpcRemoteExecutionMode.Default);

        // NoWait method always gets 0
        serviceDef["NoWaitSet:2"].RemoteExecutionMode.Should().Be((RpcRemoteExecutionMode)0);
    }

    [Fact]
    public async Task AttributeWithoutModeShouldNotResetServiceMode()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddRpc().AddServerAndClient<ITestDelayActionService, TestDelayActionService>();
            s.AddRpc().Configure<ITestDelayActionService>()
                .HasRemoteExecutionMode(RpcRemoteExecutionMode.AwaitForConnection);
        });
        var serviceDef = services.RpcHub().ServiceRegistry[typeof(ITestDelayActionService)];

        // act + assert
        serviceDef["AbortOnDelay:2"].Attribute.Should().NotBeNull();
        serviceDef["AbortOnDelay:2"].RemoteExecutionMode.Should().Be(RpcRemoteExecutionMode.AwaitForConnection);
        serviceDef["DefaultDelay:2"].RemoteExecutionMode.Should().Be(RpcRemoteExecutionMode.AwaitForConnection);
    }

    [Fact]
    public async Task NoneMode_WorksWhenConnected()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up — ensures connection is ready

        // act
        var result = await client.NoneDelay(TimeSpan.FromMilliseconds(10));

        // assert
        result.Should().Be(TimeSpan.FromMilliseconds(10));
    }

    [Fact]
    public async Task NoneMode_FailsWhenDisconnected()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up

        // act
        await connection.Disconnect();

        // assert
        // Should fail immediately with RpcException, not hang
        var ex = await Assert.ThrowsAsync<RpcException>(
            () => client.NoneDelay(TimeSpan.FromMilliseconds(10)));
        ex.Message.Should().Contain("AwaitForConnection");
    }

    [Fact]
    public async Task NoneMode_InFlightCallAbortedOnReconnect()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up

        // act
        // Start a slow call, then disconnect and reconnect
        var task = client.NoneDelay(TimeSpan.FromMilliseconds(500));
        await Delay(0.02); // Let the call start
        await connection.Disconnect();
        await Delay(0.02);
        await connection.Connect();

        // assert
        // The call should fail because AllowReconnect is not set
        await Assert.ThrowsAsync<RpcException>(() => task);
        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public async Task AwaitOnly_WaitsThenRunsOnReconnect()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up

        // act + assert: a call while disconnected
        await connection.Disconnect();

        // Start call while disconnected — it should wait (AwaitForConnection is set)
        var task = client.AwaitOnlyDelay(TimeSpan.FromMilliseconds(50));
        await Delay(0.05);
        task.IsCompleted.Should().BeFalse(); // Still waiting for connection

        // act + assert: reconnect
        // The reconnect sends it rather than aborting it: the call was never on the
        // connection that died, so the missing AllowReconnect doesn't apply to it.
        await connection.Connect();
        (await task).Should().Be(TimeSpan.FromMilliseconds(50));
        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public async Task AwaitOnly_AbortedOnReconnect()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up

        // act
        // Start a slow call, then disconnect and reconnect
        var task = client.AwaitOnlyDelay(TimeSpan.FromMilliseconds(500));
        await Delay(0.02);
        await connection.Disconnect();
        await Delay(0.02);
        await connection.Connect();

        // assert
        // Should fail — AllowReconnect is not set
        await Assert.ThrowsAsync<RpcException>(() => task);
        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public async Task Reconnect_SurvivesReconnectToSamePeer()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up

        // act
        // Start a slow call, then disconnect and reconnect (same peer).
        // It can't be resent, so the server must get it before the disconnect and complete it after the reconnect
        var duration = TimeSpan.FromSeconds(1);
        var task = client.ReconnectDelay(duration);
        await TestExt.When(
            () => connection.ServerPeer.InboundCalls.Count.Should().Be(1),
            TimeSpan.FromSeconds(5));
        await connection.Disconnect();
        await Delay(0.02);
        await connection.Connect();

        // assert
        // Should succeed — AllowReconnect is set
        var result = await task;
        result.Should().Be(duration);
        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public async Task Default_SurvivesReconnect()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up

        // act
        var task = client.DefaultDelay(TimeSpan.FromMilliseconds(200));
        await Delay(0.02);
        await connection.Disconnect();
        await Delay(0.02);
        await connection.Connect();

        // assert
        var result = await task;
        result.Should().Be(TimeSpan.FromMilliseconds(200));
        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public async Task ConcurrentDisruption_NoneMode()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRemoteExecService>();
        await client.DefaultDelay(TimeSpan.FromMilliseconds(1)); // Warm up

        // act
        var disruptorCts = new CancellationTokenSource();
        var disruptorTask = ConnectionDisruptor("default", connection, disruptorCts.Token);

        var successCount = 0;
        var failCount = 0;
        const int iterations = 50;

        var tasks = Enumerable.Range(0, iterations).Select(async _ => {
            try {
                await client.NoneDelay(TimeSpan.FromMilliseconds(5), CancellationToken.None);
                Interlocked.Increment(ref successCount);
            }
            catch {
                Interlocked.Increment(ref failCount);
            }
        });

        await Task.WhenAll(tasks);

        disruptorCts.CancelAndDisposeSilently();
        await disruptorTask;

        // assert
        Out.WriteLine($"Success: {successCount}, Fail: {failCount}");
        // Some should succeed, some should fail — no hangs
        (successCount + failCount).Should().Be(iterations);
        await AssertNoCalls(clientPeer, Out);
    }
}

// Test service interface with various RemoteExecutionMode settings
public interface ITestRemoteExecService : IRpcService
{
    [RpcMethod(RemoteExecutionMode = (RpcRemoteExecutionMode)0)]
    public Task<TimeSpan> NoneDelay(TimeSpan duration, CancellationToken cancellationToken = default);

    [RpcMethod(RemoteExecutionMode = RpcRemoteExecutionMode.AwaitForConnection)]
    public Task<TimeSpan> AwaitOnlyDelay(TimeSpan duration, CancellationToken cancellationToken = default);

    [RpcMethod(RemoteExecutionMode = RpcRemoteExecutionMode.AwaitForConnection | RpcRemoteExecutionMode.AllowReconnect)]
    public Task<TimeSpan> ReconnectDelay(TimeSpan duration, CancellationToken cancellationToken = default);

    public Task<TimeSpan> DefaultDelay(TimeSpan duration, CancellationToken cancellationToken = default);

    public ValueTask<RpcNoWait> NoWaitSet(string key, string? value);
}

public class TestRemoteExecService : ITestRemoteExecService
{
    public async Task<TimeSpan> NoneDelay(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        await Task.Delay(duration, cancellationToken);
        return duration;
    }

    public async Task<TimeSpan> AwaitOnlyDelay(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        await Task.Delay(duration, cancellationToken);
        return duration;
    }

    public async Task<TimeSpan> ReconnectDelay(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        await Task.Delay(duration, cancellationToken);
        return duration;
    }

    public async Task<TimeSpan> DefaultDelay(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        await Task.Delay(duration, cancellationToken);
        return duration;
    }

    public ValueTask<RpcNoWait> NoWaitSet(string key, string? value) => default;
}
