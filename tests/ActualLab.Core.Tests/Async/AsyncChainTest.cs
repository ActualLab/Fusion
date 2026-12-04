using ActualLab.Resilience;
using ActualLab.Testing.Logging;
using ActualLab.Time.Testing;

namespace ActualLab.Tests.Async;

public class AsyncChainTest
{
    [Fact]
    public async Task AppendPrependAndOperatorShouldRunInOrder()
    {
        // arrange
        var log = new List<string>();
        var a = Step("a", log);
        var b = Step("b", log);
        var c = Step("c", log);
        var chain = (a & b).Prepend(c).Append(AsyncChain.None);

        // act
        await chain.Start(CancellationToken.None);

        // assert
        log.Should().Equal("c", "a", "b");
        chain.Name.Should().Be("c & a & b & (no-operation)");
    }

    [Fact]
    public void ConstructionHelpersShouldSetNameAndResolver()
    {
        // arrange
        Func<CancellationToken, Task> start = _ => Task.CompletedTask;
        TransiencyResolver resolver = _ => Transiency.Terminal;

        // act
        var fromLambda = AsyncChain.From(start, "named");
        AsyncChain fromFunc = start;
        AsyncChain fromDelay = TimeSpan.FromSeconds(1);
        var renamed = fromLambda.Rename("renamed").WithTransiencyResolver(resolver);
        var (name, renamedStart, renamedResolver) = renamed;

        // assert
        fromLambda.ToString().Should().Be("named");
        fromFunc.Name.Should().Be("(unnamed)");
        fromFunc.TransiencyResolver.Should().BeSameAs(TransiencyResolvers.PreferTransient);
        fromDelay.Name.Should().Be($"Delay({TimeSpan.FromSeconds(1)})");
        name.Should().Be("renamed");
        renamedStart.Should().BeSameAs(start);
        renamedResolver.Should().BeSameAs(resolver);
    }

    [Fact]
    public async Task DelayShouldUseGivenClock()
    {
        // arrange
        using var clock = new TestClock();
        var chain = AsyncChain.Delay(TimeSpan.FromMinutes(10), clock);
        var whenDone = chain.Start(CancellationToken.None);

        // act
        var isCompletedEarly = whenDone.IsCompleted;
        clock.Settings = new TestClockSettings(TimeSpan.FromMinutes(20));
        var completedTask = await Task.WhenAny(whenDone, Task.Delay(TimeSpan.FromSeconds(10)));

        // assert
        isCompletedEarly.Should().BeFalse();
        completedTask.Should().BeSameAs(whenDone);
        await whenDone;
    }

    [Fact]
    public async Task RetryShouldRetryUntilSuccessOrTryCountIsReached()
    {
        // arrange
        var callCount = 0;
        var flaky = new AsyncChain("flaky",
            _ => ++callCount < 3 ? throw new TransientException() : Task.CompletedTask);
        var alwaysFailing = new AsyncChain("failing", _ => throw new TransientException());
        var terminal = new AsyncChain("terminal", _ => throw new TerminalException());

        // act
        await flaky.Retry(RetryDelaySeq.Zero, 5).Start(CancellationToken.None);
        var limitError = await Record.ExceptionAsync(
            () => alwaysFailing.Retry(RetryDelaySeq.Zero, 2).Start(CancellationToken.None));
        var terminalError = await Record.ExceptionAsync(
            () => terminal.Retry(RetryDelaySeq.Zero, 5).Start(CancellationToken.None));

        // assert
        callCount.Should().Be(3);
        limitError.Should().BeOfType<TransientException>();
        terminalError.Should().BeOfType<TerminalException>();
    }

    [Fact]
    public async Task RetryWithoutTryCountShouldRetryForever()
    {
        // arrange
        var callCount = 0;
        var flaky = new AsyncChain("flaky",
            _ => ++callCount < 10 ? throw new TransientException() : Task.CompletedTask);

        // act
        var chain = flaky.Retry(RetryDelaySeq.Zero, null);
        await chain.Start(CancellationToken.None);

        // assert
        callCount.Should().Be(10);
        chain.Name.Should().StartWith("flaky.RetryForever(").And.EndWith(")");
    }

    [Fact]
    public async Task LogErrorAndSilenceShouldSwallowNonTerminalErrors()
    {
        // arrange
        var provider = new CapturingLoggerProvider();
        var log = provider.CreateLogger("Test");
        var failing = new AsyncChain("failing", _ => throw new InvalidOperationException());
        var terminal = new AsyncChain("terminal", _ => throw new TerminalException());

        // act
        await failing.LogError(log).Start(CancellationToken.None);
        await failing.Silence().Start(CancellationToken.None);
        var terminalError = await Record.ExceptionAsync(() => terminal.Silence().Start(CancellationToken.None));

        // assert
        terminalError.Should().BeOfType<TerminalException>();
        provider.Content.Should().Contain("failing failed");
    }

    [Fact]
    public async Task LogShouldWriteStartAndCompletionAndRethrow()
    {
        // arrange
        var provider = new CapturingLoggerProvider();
        var log = provider.CreateLogger("Test");
        var failing = new AsyncChain("failing", _ => throw new InvalidOperationException());

        // act
        await AsyncChain.None.Rename("ok").Log(log).Start(CancellationToken.None);
        var error = await Record.ExceptionAsync(() => failing.Log(log).Start(CancellationToken.None));

        // assert
        error.Should().BeOfType<InvalidOperationException>();
        provider.Content.Should().Contain("ok started").And.Contain("ok completed").And.Contain("failing failed");
    }

    [Fact]
    public async Task RunShouldRunAllChains()
    {
        // arrange
        var count = 0;
        var chain = new AsyncChain("inc", _ => {
            Interlocked.Increment(ref count);
            return Task.CompletedTask;
        });

        // act
        await chain.Run();
        await chain.RunIsolated();
        await new[] { chain, chain }.Run();
        await new[] { chain, chain }.RunIsolated();

        // assert
        count.Should().Be(6);
    }

    // Private methods

    private static AsyncChain Step(string name, List<string> log)
        => new(name, _ => {
            log.Add(name);
            return Task.CompletedTask;
        });
}
