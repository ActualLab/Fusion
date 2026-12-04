namespace ActualLab.Tests.Time;

public class MomentClockTest
{
    [Fact]
    public void BaseConversionsShouldBeIdentity()
    {
        // arrange
        var clock = SystemClock.Instance;
        var moment = new Moment(new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc));
        var duration = TimeSpan.FromSeconds(3);

        // act
        var realTime = clock.ToRealTime(moment);
        var localTime = clock.ToLocalTime(moment);
        var realDuration = clock.ToRealDuration(duration);
        var localDuration = clock.ToLocalDuration(duration);

        // assert
        realTime.Should().Be(moment);
        localTime.Should().Be(moment);
        realDuration.Should().Be(duration);
        localDuration.Should().Be(duration);
        clock.ToString().Should().Be("SystemClock()");
    }

    [Fact]
    public void UtcNowShouldMatchNow()
    {
        // arrange
        var clock = SystemClock.Instance;

        // act
        var before = clock.Now;
        var utcNow = clock.UtcNow;
        var after = clock.Now;

        // assert
        utcNow.Offset.Should().Be(TimeSpan.Zero);
        utcNow.Should().BeOnOrAfter(before.ToDateTimeOffset()).And.BeOnOrBefore(after.ToDateTimeOffset());
    }
}
