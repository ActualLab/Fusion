using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcPeerTerminalErrorTest
{
    [Fact]
    public async Task TerminalConnectErrorShouldNotLeaveUnobservedTasks()
    {
        // arrange
        var connectError = new InvalidOperationException("Connect failed");

        // act
        var isReported = await IsReportedAsUnobserved(connectError, () => RunPeer(connectError));

        // assert
        isReported.Should().BeFalse("a terminal connect error must not leave unobserved faulted tasks behind");
    }

    [Fact]
    public async Task WhenConnectedOrRerouteWithTimeoutShouldNotLeaveUnobservedTasks()
    {
        // arrange
        var transientError = new InvalidOperationException("Connect failed");
        var terminalError = new InvalidOperationException("Connect failed terminally");

        // act
        var isReported = await IsReportedAsUnobserved(terminalError,
            () => RunPeerWithConnectWait(transientError, terminalError));

        // assert
        isReported.Should().BeFalse(
            "the waits WhenConnectedOrReroute starts on each ReconnectsAt change must be observed");
    }

    // Private methods

    private static async Task<bool> IsReportedAsUnobserved(Exception expectedError, Func<Task> action)
    {
        var controlError = new InvalidOperationException("Control");
        var isExpectedErrorReported = 0;
        var isControlErrorReported = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => {
            foreach (var error in e.Exception.InnerExceptions) {
                if (Contains(error, expectedError))
                    Volatile.Write(ref isExpectedErrorReported, 1);
                if (error == controlError)
                    Volatile.Write(ref isControlErrorReported, 1);
            }
        };

        TaskScheduler.UnobservedTaskException += handler;
        try {
            await action.Invoke();
            LeaveUnobserved(controlError);
            for (var i = 0; i < 100 && Volatile.Read(ref isControlErrorReported) == 0; i++) {
                await Task.Delay(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();

            Volatile.Read(ref isControlErrorReported).Should().Be(1,
                "an unobserved faulted task must be reported once it's collected");
            return Volatile.Read(ref isExpectedErrorReported) != 0;
        }
        finally {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    // Kept out of the test method so the peer and its tasks are unreachable when the GC runs
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task RunPeer(Exception connectError)
    {
        var services = new ServiceCollection();
        services.AddRpc();
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            TerminalErrorDetector = (_, _) => true,
            PeerRemoveDelayProvider = _ => TimeSpan.Zero,
        });
        services.AddSingleton<RpcClient>(c => new FailingRpcClient(c, connectError));
        await using var serviceProvider = services.BuildServiceProvider();
        var peer = serviceProvider.RpcHub().GetClientPeer(RpcRef.NewClient("terminal-test"));
        await peer.WhenRunning!.SilentAwait(false);
        peer.ConnectionState.Value.IsTerminal().Should().BeTrue();
    }

    // The reconnect delay after transientError changes ReconnectsAt while the wait is running,
    // and terminalError then fails the waits it started.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task RunPeerWithConnectWait(Exception transientError, Exception terminalError)
    {
        var services = new ServiceCollection();
        services.AddRpc();
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            TerminalErrorDetector = (_, error) => Contains(error, terminalError),
            PeerRemoveDelayProvider = _ => TimeSpan.Zero,
        });
        services.AddSingleton(c => new RpcClientPeerReconnectDelayer(c) {
            Delays = RetryDelaySeq.Fixed(0.1),
        });
        services.AddSingleton<RpcClient>(c => new FailingRpcClient(c, transientError, terminalError));
        await using var serviceProvider = services.BuildServiceProvider();
        var peer = serviceProvider.RpcHub().GetClientPeer(RpcRef.NewClient("connect-wait-test"));
        var whenConnected = peer.WhenConnectedOrReroute(TimeSpan.FromSeconds(10));
        await whenConnected.SilentAwait(false);
        await peer.WhenRunning!.SilentAwait(false);
        whenConnected.IsFaulted.Should().BeTrue();
        peer.ConnectionState.Value.IsTerminal().Should().BeTrue();
    }

    private static bool Contains(Exception? error, Exception expected)
    {
        for (; error is not null; error = error.InnerException)
            if (error == expected)
                return true;

        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LeaveUnobserved(Exception error)
        => _ = Task.FromException(error);

    // Nested types

    // Each connect attempt throws the next error; the last one repeats
    private sealed class FailingRpcClient(IServiceProvider services, params Exception[] connectErrors)
        : RpcClient(services)
    {
        private int _attemptIndex = -1;

        public override async Task<RpcConnection> ConnectRemote(
            RpcClientPeer clientPeer,
            RpcPeerConnectionState connectionState,
            CancellationToken cancellationToken)
        {
            await Task.Yield();
            var attemptIndex = Interlocked.Increment(ref _attemptIndex);
            throw connectErrors[Math.Min(attemptIndex, connectErrors.Length - 1)];
        }
    }
}
