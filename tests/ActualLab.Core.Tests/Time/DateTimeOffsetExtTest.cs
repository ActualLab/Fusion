namespace ActualLab.Tests.Time;

public class DateTimeOffsetExtTest
{
    [Fact]
    public void ToMomentShouldPreserveUtcInstant()
    {
        // arrange
        var source = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(3));
        DateTimeOffset? nullableSource = source;
        DateTimeOffset? nullSource = null;

        // act
        var moment = source.ToMoment();
        var nullableMoment = nullableSource.ToMoment();
        var nullMoment = nullSource.ToMoment();

        // assert
        moment.ToDateTimeOffset().Should().Be(source);
        moment.ToDateTime().Should().Be(new DateTime(2026, 12, 3, 7, 0, 0, DateTimeKind.Utc));
        nullableMoment.Should().Be(moment);
        nullMoment.Should().BeNull();
        DateTimeOffsetExt.UnixEpoch.ToMoment().Should().Be(Moment.EpochStart);
    }
}
