using ActualLab.Net;

namespace ActualLab.Tests.Net;

public class RetryDelayerTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task DelayShouldEndSoonAfterSleep()
    {
        // arrange
        var clock = new JumpingClock(TimeSpan.FromHours(1));
        var delayer = new RetryDelayer() { Clock = clock, Delays = RetryDelaySeq.Fixed(TimeSpan.FromMinutes(1), 0) };

        // act
        await delayer.GetDelay(1).Task;

        // assert
        clock.Delays.Should().Equal([TimeSpan.FromSeconds(10)]);
    }

    [Fact]
    public async Task DelayShouldNotExceedItsDurationWhenClockGoesBack()
    {
        // arrange
        var clock = new JumpingClock(TimeSpan.FromHours(-1));
        var delayer = new RetryDelayer() { Clock = clock, Delays = RetryDelaySeq.Fixed(TimeSpan.FromSeconds(25), 0) };

        // act
        await delayer.GetDelay(1).Task;

        // assert
        clock.Delays.Should().Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5)]);
    }

    // Nested types

    private sealed class JumpingClock(TimeSpan jump) : MomentClock
    {
        private Moment _now = Moment.CpuNow;

        public List<TimeSpan> Delays { get; } = new();
        public override Moment Now => _now;

        public override Task Delay(TimeSpan dueIn, CancellationToken cancellationToken = default)
        {
            Delays.Add(dueIn);
            _now += jump;
            return Task.CompletedTask;
        }
    }
}
