namespace ActualLab.Tests.Time;

public class IntervalsTest
{
    [Fact]
    public void FixedShouldRepeatSameDelay()
    {
        // act
        var delays = Intervals.Fixed(TimeSpan.FromSeconds(2)).Take(3).ToArray();

        // assert
        delays.Should().Equal(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void ExponentialShouldGrowUpToMaxDelay()
    {
        // act
        var capped = Intervals.Exponential(TimeSpan.FromSeconds(1), 2, TimeSpan.FromSeconds(5)).Take(5).ToArray();
        var uncapped = Intervals.Exponential(TimeSpan.FromSeconds(1), 3).Take(3).ToArray();

        // assert
        capped.Select(x => x.TotalSeconds).Should().Equal(1, 2, 4, 5, 5);
        uncapped.Select(x => x.TotalSeconds).Should().Equal(1, 3, 9);
    }
}
