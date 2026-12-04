using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcFrameBasedTransportErrorTest
{
    [Fact]
    public async Task FailedDelayedFlushShouldNotLeaveUnobservedWaitToRead()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddRpc();
        await using var serviceProvider = services.BuildServiceProvider();
        var hub = serviceProvider.RpcHub();
        var peer = new RpcClientPeer(hub, RpcRef.Default.Route);
        var method = hub.ServiceRegistry[typeof(IRpcSystemCalls)]["AckEnd:1"];
        var writeError = new InvalidOperationException("Write failed");
        var controlError = new InvalidOperationException("Control");
        var isWriteErrorReported = 0;
        var isControlErrorReported = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => {
            foreach (var error in e.Exception.InnerExceptions) {
                if (error == writeError || error.InnerException == writeError)
                    Volatile.Write(ref isWriteErrorReported, 1);
                if (error == controlError)
                    Volatile.Write(ref isControlErrorReported, 1);
            }
        };

        TaskScheduler.UnobservedTaskException += handler;
        try {
            // act
            await RunTransport(peer, method, writeError);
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
            Volatile.Read(ref isWriteErrorReported).Should().Be(0,
                "the writer's pending WaitToReadAsync must be observed after a failed flush");
        }
        finally {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    // Private methods

    // Kept out of the test method so the transport and its tasks are unreachable when the GC runs
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task RunTransport(RpcPeer peer, RpcMethodDef method, Exception writeError)
    {
        var delays = new[] { TaskCompletionSourceExt.New<Unit>(), TaskCompletionSourceExt.New<Unit>() };
        var delayIndex = -1;
        var transport = new FailingFrameTransport(
            peer, writeError, () => _ => delays[Interlocked.Increment(ref delayIndex)].Task);

        transport.Send(NewMessage(peer, method));
        await WhenReached(() => Volatile.Read(ref delayIndex), 0);
        delays[0].SetResult(default);
        await WhenReached(() => transport.WriteCount, 1);
        transport.Send(NewMessage(peer, method));
        await WhenReached(() => Volatile.Read(ref delayIndex), 1);
        delays[1].SetResult(default);
        await transport.WhenCompleted.SilentAwait(false);
        await transport.WhenClosed.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task WhenReached(Func<int> valueGetter, int expected)
    {
        for (var i = 0; i < 250 && valueGetter.Invoke() < expected; i++)
            await Task.Delay(20);
        valueGetter.Invoke().Should().BeGreaterThanOrEqualTo(expected);
    }

    private static RpcOutboundMessage NewMessage(RpcPeer peer, RpcMethodDef method)
    {
        var context = new RpcOutboundContext(peer) {
            Arguments = ArgumentList.New(default(Guid)),
            MethodDef = method,
        };
        return new RpcOutboundMessage(context, method, 1, false, null, null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LeaveUnobserved(Exception error)
        => _ = Task.FromException(error);

    // Nested types

    private sealed class FailingFrameTransport : RpcFrameBasedTransport
    {
        private static readonly MeterSet TestMeters = new();
        private readonly Exception _writeError;
        private int _writeCount;

        public int WriteCount => Volatile.Read(ref _writeCount);

        public FailingFrameTransport(RpcPeer peer, Exception writeError, Func<RpcFrameDelayer?> frameDelayerFactory)
            : base(
                peer,
                null,
                1 << 20,
                4096,
                1 << 22,
                1 << 20,
                frameDelayerFactory,
                new UnboundedChannelOptions(),
                TestMeters)
        {
            _writeError = writeError;
            Start();
        }

        protected override Task WriteFrame(ReadOnlyMemory<byte> frame)
        {
            Interlocked.Increment(ref _writeCount);
            return Task.FromException(_writeError);
        }

        protected override async IAsyncEnumerable<RpcInboundMessage> ReadAll(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        private sealed class MeterSet() : FrameMeterSet("failing-test", "FailingTest");
    }
}
