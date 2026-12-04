using ActualLab.Time.Testing;

namespace ActualLab.Tests.Time;

public class UnusableClockTest
{
    [Fact]
    public void EveryMemberShouldThrowNotSupportedException()
    {
        // arrange
        var clock = UnusableClock.Instance;
        var actions = new Action[] {
            () => _ = clock.Now,
            () => _ = clock.UtcNow,
            () => clock.ToRealTime(default),
            () => clock.ToLocalTime(default),
            () => clock.ToRealDuration(TimeSpan.Zero),
            () => clock.ToLocalDuration(TimeSpan.Zero),
            () => clock.Delay(TimeSpan.Zero),
        };

        // act
        var errors = actions.Select(Record.Exception).ToArray();

        // assert
        errors.Should().OnlyContain(e => e is NotSupportedException);
        clock.ToString().Should().Be("UnusableClock()");
    }
}
