using ActualLab.Resilience;

namespace ActualLab.Tests.Resilience;

public class RetryPolicyExtTest
{
    private static readonly AsyncLocal<string?> FlowingValue = new();

    [Fact]
    public void MustRetryShouldCountFailedTriesAndReportTransiency()
    {
        // arrange
        var policy = new RetryPolicy(2, RetryDelaySeq.Zero);
        var transientError = new TransientException();
        var terminalError = new TerminalException();
        var failedTryCount = 1;

        // act
        var mustRetryFirst = policy.MustRetry(transientError);
        var mustRetryFirstWithTransiency = policy.MustRetry(transientError, out var transiency);
        var mustRetryAfterOne = policy.MustRetry(transientError, 1);
        var mustRetryAfterZero = policy.MustRetry(transientError, 0, out _);
        var mustRetryByRef = policy.MustRetry(transientError, ref failedTryCount);
        var mustRetryTerminal = policy.MustRetry(terminalError, out var terminalTransiency);

        // assert
        mustRetryFirst.Should().BeTrue();
        mustRetryFirstWithTransiency.Should().BeTrue();
        transiency.Should().Be(Transiency.Transient);
        mustRetryAfterOne.Should().BeFalse();
        mustRetryAfterZero.Should().BeTrue();
        mustRetryByRef.Should().BeFalse();
        failedTryCount.Should().Be(2);
        mustRetryTerminal.Should().BeFalse();
        terminalTransiency.Should().Be(Transiency.Terminal);
    }

    [Fact]
    public async Task ApplyShouldRetryUntilSuccess()
    {
        // arrange
        IRetryPolicy policy = new RetryPolicy(3, RetryDelaySeq.Zero);
        var callCount = 0;

        // act
        await policy.Apply(_ => ++callCount < 3 ? throw new TransientException() : Task.CompletedTask);
        var result = await policy.Apply(_ => Task.FromResult(42));

        // assert
        callCount.Should().Be(3);
        result.Should().Be(42);
    }

    [Fact]
    public async Task RunShouldRetryOnThreadPool()
    {
        // arrange
        IRetryPolicy policy = new RetryPolicy(3, RetryDelaySeq.Zero);
        var callCount = 0;
        var nonPoolThreadCount = 0;

        // act
        var result = await policy.Run(_ => {
            if (!Thread.CurrentThread.IsThreadPoolThread)
                Interlocked.Increment(ref nonPoolThreadCount);
            return ++callCount < 2 ? throw new TransientException() : Task.FromResult(7);
        });
        await policy.Run(_ => ++callCount < 4 ? throw new TransientException() : Task.CompletedTask);
        var resultWithLogger = await policy.Run(_ => Task.FromResult(8), new RetryLogger(null));
        await policy.Run(_ => Task.CompletedTask, new RetryLogger(null));

        // assert
        result.Should().Be(7);
        resultWithLogger.Should().Be(8);
        callCount.Should().Be(4);
        nonPoolThreadCount.Should().Be(0);
    }

    [Fact]
    public async Task RunIsolatedShouldNotFlowExecutionContext()
    {
        // arrange
        IRetryPolicy policy = new RetryPolicy(1, RetryDelaySeq.Zero);
        FlowingValue.Value = "outer";
        string? seenByVoidRun = "unset";

        // act
        var seenByRun = await policy.Run(_ => Task.FromResult(FlowingValue.Value));
        var seenByIsolatedRun = await policy.RunIsolated(_ => Task.FromResult(FlowingValue.Value));
        var seenWithLogger = await policy.RunIsolated(_ => Task.FromResult(FlowingValue.Value), new RetryLogger(null));
        await policy.RunIsolated(_ => {
            seenByVoidRun = FlowingValue.Value;
            return Task.CompletedTask;
        });

        // assert
        seenByRun.Should().Be("outer");
        seenByIsolatedRun.Should().BeNull();
        seenWithLogger.Should().BeNull();
        seenByVoidRun.Should().BeNull();
    }
}
