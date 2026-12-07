using System.Net.WebSockets;
using ActualLab.Rpc;
using ActualLab.Rpc.Clients;
using ActualLab.Rpc.WebSockets;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Rpc;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class RpcWebSocketClientConnectErrorTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ConnectDuration = TimeSpan.FromMilliseconds(400);

    [Fact]
    public async Task ConnectFailingAfterTimeoutShouldNotLeaveUnobservedTask()
    {
        // arrange
        var connectError = new WebSocketException("Connect failed after the timeout");
        var controlError = new InvalidOperationException("Control");
        var isConnectErrorReported = 0;
        var isControlErrorReported = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => {
            foreach (var error in e.Exception.InnerExceptions) {
                if (error == connectError)
                    Volatile.Write(ref isConnectErrorReported, 1);
                if (error == controlError)
                    Volatile.Write(ref isControlErrorReported, 1);
            }
        };

        TaskScheduler.UnobservedTaskException += handler;
        try {
            // act
            var counters = new ConnectCounters();
            await RunPeer(connectError, counters);
            Out.WriteLine($"ConnectAsync calls: {counters.Started}");
            // Each abandoned connect must have failed before the GC runs, or the test proves nothing
            await TestExt.When(() => {
                counters.Failed.Should().Be(counters.Started, "every connect must fail after its timeout");
                return Task.CompletedTask;
            }, TimeSpan.FromSeconds(5));
            LeaveUnobserved(controlError);
            for (var i = 0; i < 100 && Volatile.Read(ref isControlErrorReported) == 0; i++) {
                await Task.Delay(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();

            // assert
            counters.Started.Should().BeGreaterThan(0, "the peer must have tried to connect");
            Volatile.Read(ref isControlErrorReported).Should().Be(1,
                "an unobserved faulted task must be reported once it's collected");
            Volatile.Read(ref isConnectErrorReported).Should().Be(0,
                "a connect abandoned on timeout must be observed when it fails later");
        }
        finally {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    // Private methods

    // Kept out of the test method so the peer and its tasks are unreachable when the GC runs
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task RunPeer(Exception connectError, ConnectCounters counters)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        var rpc = services.AddRpc();
        rpc.AddWebSocketClient(_ => new RpcWebSocketClientOptions {
            HostUrlResolver = _ => "ws://localhost:1",
            ConnectionUriResolver = _ => new Uri("ws://localhost:1/rpc/ws"),
            WebSocketOwnerFactory = peer => {
                Interlocked.Increment(ref counters.StartedCount);
                return new LateFailingWebSocketOwner(peer.Hub.Services, connectError, counters);
            },
        });
        services.AddSingleton(_ => new RpcLimits(useDebugDefaults: false) { ConnectTimeout = ConnectTimeout });

        await using var serviceProvider = services.BuildServiceProvider();
        var peer = serviceProvider.RpcHub().GetClientPeer(RpcRef.Default);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        await peer.DisposeAsync();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LeaveUnobserved(Exception error)
        => _ = Task.FromException(error);

    // Nested types

    private sealed class ConnectCounters
    {
        public int StartedCount;
        public int FailedCount;

        public int Started => Volatile.Read(ref StartedCount);
        public int Failed => Volatile.Read(ref FailedCount);
    }

    // Ignores cancellation the way a DNS lookup or a TCP connect to an unreachable host does
    private sealed class LateFailingWebSocketOwner(
        IServiceProvider services, Exception connectError, ConnectCounters counters)
        : WebSocketOwner("test", new ClientWebSocket(), services)
    {
        public override async Task ConnectAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            await Task.Delay(ConnectDuration, CancellationToken.None).ConfigureAwait(false);
            Interlocked.Increment(ref counters.FailedCount);
            throw connectError;
        }
    }
}
