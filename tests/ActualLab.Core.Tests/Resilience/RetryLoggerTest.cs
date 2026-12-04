using ActualLab.Resilience;
using ActualLab.Testing.Logging;

namespace ActualLab.Tests.Resilience;

public class RetryLoggerTest
{
    [Fact]
    public void LogErrorShouldWriteOneEntryWithReason()
    {
        // arrange
        var provider = new CapturingLoggerProvider();
        var retryLogger = new RetryLogger(provider.CreateLogger("Test"), "Fetch");
        var error = new InvalidOperationException("failed-op");

        // act
        retryLogger.LogError(error, 2, "terminal error");
        retryLogger.LogError(error, 3, 5, "no more retries");

        // assert
        var lines = GetEntryLines(provider);
        lines.Should().HaveCount(2);
        lines.Should().AllSatisfy(l => l.Should().StartWith("E "));
        lines[0].Should().EndWith("Test: Fetch failed (#2) - terminal error");
        lines[1].Should().EndWith("Test: Fetch failed (#3/5) - no more retries");
        provider.Content.Should().Contain("failed-op");
    }

    [Fact]
    public void LogRetryShouldWriteOneEntryWithDelay()
    {
        // arrange
        var provider = new CapturingLoggerProvider();
        var retryLogger = new RetryLogger(provider.CreateLogger("Test"), "Fetch");
        var error = new TransientException();
        var delay = TimeSpan.FromSeconds(1);

        // act
        retryLogger.LogRetry(error, 1, TimeSpan.Zero);
        retryLogger.LogRetry(error, 2, 3, delay);

        // assert
        var lines = GetEntryLines(provider);
        lines.Should().HaveCount(2);
        lines[0].Should().EndWith("Test: Fetch failed (#1), will retry");
        lines[1].Should().EndWith($"Test: Fetch failed (#2/3), will retry in {delay.ToShortString()}");
    }

    [Fact]
    public void RetryLoggerShouldBeNoOpWithoutLogger()
    {
        // arrange
        var retryLogger = new RetryLogger(null);

        // act
        var error = Record.Exception(() => {
            retryLogger.LogError(new InvalidOperationException(), 1, "reason");
            retryLogger.LogRetry(new InvalidOperationException(), 1, TimeSpan.Zero);
        });

        // assert
        error.Should().BeNull();
        retryLogger.Action.Should().Be(nameof(RetryLoggerShouldBeNoOpWithoutLogger));
    }

    [Fact]
    public async Task RetryPolicyShouldLogEachRetryAndFinalError()
    {
        // arrange
        var provider = new CapturingLoggerProvider();
        var retryLogger = new RetryLogger(provider.CreateLogger("Test"), "Fetch");
        var policy = new RetryPolicy(3, RetryDelaySeq.Zero);

        // act
        var error = await Record.ExceptionAsync(
            () => policy.Apply<int>(_ => throw new TransientException(), retryLogger));

        // assert
        error.Should().BeOfType<TransientException>();
        var lines = GetEntryLines(provider);
        lines.Should().HaveCount(3);
        lines[0].Should().EndWith("Fetch failed (#1/3), will retry");
        lines[1].Should().EndWith("Fetch failed (#2/3), will retry");
        lines[2].Should().EndWith("Fetch failed (#3/3) - no more retries");
    }

    // Private methods

    private static string[] GetEntryLines(CapturingLoggerProvider provider)
        => provider.Content
            .Split('\n')
            .Select(x => x.TrimEnd('\r'))
            .Where(x => x.Length > 2 && x[1] == ' ' && "TDIWE!".IndexOf(x[0]) >= 0)
            .ToArray();
}
