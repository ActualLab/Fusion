namespace ActualLab.Tests.Async;

public class CancellationTokenSourceExtTest
{
    [Fact]
    public void IsDisposedTest()
    {
        var cts = new CancellationTokenSource();
        cts.IsDisposed().Should().BeFalse();
        cts.Dispose();
        cts.IsDisposed().Should().BeTrue();
    }

    [Fact]
    public async Task ConcurrentCancelAndDisposeSilentlyShouldRunEveryCallback()
    {
        // arrange
        const int iterationCount = 50_000;
        CancellationTokenSource cts = null!;
        var missedCallCount = 0;
        using var barrier = new Barrier(2);
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var timeoutToken = timeoutCts.Token;
        var otherTask = Task.Factory.StartNew(() => {
            for (var i = 0; i < iterationCount; i++) {
                barrier.SignalAndWait(timeoutToken);
                cts.CancelAndDisposeSilently();
                barrier.SignalAndWait(timeoutToken);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        // act
        for (var i = 0; i < iterationCount; i++) {
            cts = new CancellationTokenSource();
            var isCalled = false;
            cts.Token.Register(() => Volatile.Write(ref isCalled, true));
            barrier.SignalAndWait(timeoutToken);
            cts.CancelAndDisposeSilently();
            barrier.SignalAndWait(timeoutToken);
            if (!Volatile.Read(ref isCalled))
                missedCallCount++;
        }
        await otherTask;

        // assert
        missedCallCount.Should().Be(0);
    }

    [Fact]
    public async Task CancelAndDisposeSilentlyShouldDisposeOnceRunningCancelCompletes()
    {
        // arrange
        var cts = new CancellationTokenSource();
        var isDisposedByCallback = true;
        cts.Token.Register(() => {
            cts.CancelAndDisposeSilently();
            isDisposedByCallback = cts.IsDisposed();
        });

        // act
        cts.Cancel();

        // assert
        isDisposedByCallback.Should().BeFalse();
        await TestExt.When(() => cts.IsDisposed().Should().BeTrue(), TimeSpan.FromSeconds(5));
    }
}
