using ActualLab.Diagnostics;
using ActualLab.Resilience;
using ActualLab.Resilience.Internal;

namespace ActualLab.Tests.Resilience;

public class ChaosMakerTest
{
    [Fact]
    public async Task NoneShouldDoNothingAndBeDisabled()
    {
        // arrange
        var none = ChaosMaker.None;

        // act
        await none.Act(new object(), CancellationToken.None);

        // assert
        none.IsNone.Should().BeTrue();
        none.IsEnabled.Should().BeFalse();
        none.ToString().Should().Be("ChaosMaker.None");
        ChaosMaker.TransientError.IsNone.Should().BeFalse();
        ChaosMaker.TransientError.IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task ErrorShouldThrowConfiguredException()
    {
        // arrange
        var withMessage = ChaosMaker.Error<InvalidOperationException>("boom");
        var withFactory = new ErrorChaosMaker<KeyNotFoundException>(Factory: () => new KeyNotFoundException("custom"));

        // act
        var error1 = await Assert.ThrowsAsync<InvalidOperationException>(
            () => withMessage.Act(new object(), CancellationToken.None));
        var error2 = await Assert.ThrowsAsync<TransientException>(
            () => ChaosMaker.TransientError.Act(new object(), CancellationToken.None));
        var error3 = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => withFactory.Act(new object(), CancellationToken.None));

        // assert
        error1.Message.Should().Be("boom");
        error2.Message.Should().Be("ChaosMaker-caused failure.");
        error3.Message.Should().Be("custom");
        ChaosMaker.TimeoutError.CreateException().Should().BeOfType<TimeoutException>();
        ChaosMaker.NullReferenceError.CreateException().Should().BeOfType<NullReferenceException>();
        withMessage.ToString().Should().Be("Error<InvalidOperationException>(boom)");
    }

    [Fact]
    public async Task DelayShouldCompleteForZeroDurationAndThrowOnCancelledToken()
    {
        // arrange
        var zeroDelay = ChaosMaker.Delay(0, 0);
        var longDelay = ChaosMaker.Delay(TimeSpan.FromMinutes(10));
        DelayChaosMaker implicitDelay = TimeSpan.FromSeconds(1);

        // act
        await zeroDelay.Act(new object(), CancellationToken.None);
        var error = await Record.ExceptionAsync(() => longDelay.Act(new object(), CancellationTokenExt.Canceled));

        // assert
        error.Should().BeAssignableTo<OperationCanceledException>();
        implicitDelay.Duration.Origin.Should().Be(TimeSpan.FromSeconds(1));
        longDelay.ToString().Should().StartWith("Delay(");
    }

    [Fact]
    public async Task DelayedShouldRunNextAfterDelay()
    {
        // arrange
        var delayed = ChaosMaker.TransientError.Delayed(0, 0);

        // act
        var error = await Record.ExceptionAsync(() => delayed.Act(new object(), CancellationToken.None));

        // assert
        error.Should().BeOfType<TransientException>();
    }

    [Fact]
    public void DelayedShouldDescribeItselfAsSuffixOfNext()
    {
        // act
        var delayed = ChaosMaker.TransientError.Delayed(TimeSpan.FromSeconds(1));

        // assert
        delayed.Next.Should().Be(ChaosMaker.TransientError);
        delayed.ToString().Should().Be($"{ChaosMaker.TransientError}.Delayed({TimeSpan.FromSeconds(1)})");
    }

    [Fact]
    public async Task JoinShouldRunBothMakersInOrderAndStopOnError()
    {
        // arrange
        var log = new List<string>();
        var first = new RecordingChaosMaker("a", log);
        var second = new RecordingChaosMaker("b", log);
        var join = first | second;
        var failingJoin = ChaosMaker.TransientError | second;

        // act
        await join.Act(new object(), CancellationToken.None);
        var error = await Record.ExceptionAsync(() => failingJoin.Act(new object(), CancellationToken.None));

        // assert
        error.Should().BeOfType<TransientException>();
        log.Should().Equal("a", "b");
        join.ToString().Should().Be("(a | b)");
    }

    [Fact]
    public async Task FilteredShouldActOnlyWhenFilterMatches()
    {
        // arrange
        var filtered = ChaosMaker.TransientError.Filtered("strings only", c => c is string);

        // act
        await filtered.Act(42, CancellationToken.None);
        var error = await Record.ExceptionAsync(() => filtered.Act("x", CancellationToken.None));

        // assert
        error.Should().BeOfType<TransientException>();
        filtered.ToString().Should().Be($"\"strings only\" ? {ChaosMaker.TransientError}");
    }

    [Fact]
    public async Task GatedShouldActOnlyWhenEnabled()
    {
        // arrange
        var gated = ChaosMaker.TransientError.Gated();
        ChaosMaker gatedAsBase = gated;

        // act
        await gated.Act(new object(), CancellationToken.None);
        var isEnabledBefore = gatedAsBase.IsEnabled;
        gatedAsBase.TryEnable();
        var error = await Record.ExceptionAsync(() => gated.Act(new object(), CancellationToken.None));

        // assert
        isEnabledBefore.Should().BeFalse();
        gatedAsBase.IsEnabled.Should().BeTrue();
        error.Should().BeOfType<TransientException>();
        gated.ToString().Should().StartWith("[+] ");
    }

    [Fact]
    public void TryEnableShouldToggleOnlyGatingMakers()
    {
        // arrange
        var maker = ChaosMaker.TransientError;
        var gated = maker.Gated(isEnabled: true);

        // act
        maker.TryEnable(false);
        gated.TryEnable(false);

        // assert
        maker.IsEnabled.Should().BeTrue();
        gated.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task SampledShouldActOnlyWhenSamplerFires()
    {
        // arrange
        var never = 0d * ChaosMaker.TransientError;
        var always = 1d * ChaosMaker.TransientError;
        var neverBySampler = Sampler.Never * ChaosMaker.TransientError;
        var alwaysBySampler = ChaosMaker.TransientError.Sampled(Sampler.Always);

        // act
        await never.Act(new object(), CancellationToken.None);
        await neverBySampler.Act(new object(), CancellationToken.None);
        var error1 = await Record.ExceptionAsync(() => always.Act(new object(), CancellationToken.None));
        var error2 = await Record.ExceptionAsync(() => alwaysBySampler.Act(new object(), CancellationToken.None));

        // assert
        error1.Should().BeOfType<TransientException>();
        error2.Should().BeOfType<TransientException>();
        never.Sampler.Should().BeSameAs(Sampler.Never);
        alwaysBySampler.ToString().Should().Be($"{ChaosMaker.TransientError}.Sampled({Sampler.Always})");
    }

    // Nested types

    private sealed record RecordingChaosMaker(string Name, List<string> Log) : ChaosMaker
    {
        public override string ToString()
            => Name;

        public override Task Act(object context, CancellationToken cancellationToken)
        {
            Log.Add(Name);
            return Task.CompletedTask;
        }
    }
}
