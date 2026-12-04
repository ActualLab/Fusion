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
        var controlError = new InvalidOperationException("Control");
        var isConnectErrorReported = 0;
        var isControlErrorReported = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => {
            foreach (var error in e.Exception.InnerExceptions) {
                if (Contains(error, connectError))
                    Volatile.Write(ref isConnectErrorReported, 1);
                if (error == controlError)
                    Volatile.Write(ref isControlErrorReported, 1);
            }
        };

        TaskScheduler.UnobservedTaskException += handler;
        try {
            // act
            await RunPeer(connectError);
            LeaveUnobserved(controlError);
            for (var i = 0; i < 100 && Volatile.Read(ref isControlErrorReported) == 0; i++) {
                await Task.Delay(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();

            // assert
            Volatile.Read(ref isControlErrorReported).Should().Be(1,
                "an unobserved faulted task must be reported once it's collected");
            Volatile.Read(ref isConnectErrorReported).Should().Be(0,
                "a terminal connect error must not leave unobserved faulted tasks behind");
        }
        finally {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    // Private methods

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

    private sealed class FailingRpcClient(IServiceProvider services, Exception connectError) : RpcClient(services)
    {
        public override async Task<RpcConnection> ConnectRemote(
            RpcClientPeer clientPeer,
            RpcPeerConnectionState connectionState,
            CancellationToken cancellationToken)
        {
            await Task.Yield();
            throw connectError;
        }
    }
}
