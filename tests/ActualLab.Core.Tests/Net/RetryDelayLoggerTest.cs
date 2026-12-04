using ActualLab.Net;
using ActualLab.Testing.Logging;

namespace ActualLab.Tests.Net;

public class RetryDelayLoggerTest
{
    [Fact]
    public void UntaggedLoggerShouldWriteOneEntryPerEvent()
    {
        // arrange
        var loggerProvider = new CapturingLoggerProvider();
        var logger = new RetryDelayLogger("connect", loggerProvider.CreateLogger("Test"));

        // act
        logger.LogError(new InvalidOperationException("boom"));
        logger.LogDelay(2, TimeSpan.FromSeconds(1));
        logger.LogDelay(3, TimeSpan.Zero);
        logger.LogLimitExceeded();

        // assert
        var lines = GetEntryLines(loggerProvider);
        lines.Should().HaveCount(3);
        lines[0].Should().StartWith("E ").And.Contain("Can't connect: boom");
        lines[1].Should().StartWith("I ").And.Contain("Will connect in").And.Contain("(#2)");
        lines[2].Should().StartWith("W ").And.Contain("Can't connect: retry limit exceeded");
    }

    [Fact]
    public void TaggedLoggerShouldPrefixEntriesWithTag()
    {
        // arrange
        var loggerProvider = new CapturingLoggerProvider();
        var logger = new RetryDelayLogger("connect", "peer-1", loggerProvider.CreateLogger("Test"), LogLevel.Debug);

        // act
        logger.LogError(new InvalidOperationException("boom"));
        logger.LogDelay(1, TimeSpan.FromSeconds(1));
        logger.LogLimitExceeded();

        // assert
        var lines = GetEntryLines(loggerProvider);
        lines.Should().HaveCount(3);
        lines.Should().OnlyContain(x => x.Contains("peer-1: "));
        lines[1].Should().StartWith("D ");
    }

    [Fact]
    public void LoggerWithoutLogShouldNotThrow()
    {
        // arrange
        var logger = new RetryDelayLogger("connect", null);

        // act
        var error = Record.Exception(() => {
            logger.LogError(new InvalidOperationException("boom"));
            logger.LogDelay(1, TimeSpan.FromSeconds(1));
            logger.LogLimitExceeded();
        });

        // assert
        error.Should().BeNull();
    }

    // Private methods

    private static List<string> GetEntryLines(CapturingLoggerProvider loggerProvider)
        => loggerProvider.Content
            .Split('\n')
            .Select(x => x.TrimEnd('\r'))
            .Where(x => x.Length > 1 && x[1] == ' ' && "TDIWE!".Contains(x[0]))
            .ToList();
}
