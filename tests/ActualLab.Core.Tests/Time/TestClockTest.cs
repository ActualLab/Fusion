using ActualLab.Testing.Collections;
using ActualLab.Time.Testing;

namespace ActualLab.Tests.Time;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class TestClockTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Epsilon = TimeSpan.FromMilliseconds(100);

    [Fact]
    public void ConstructorTest()
    {
        // Default constructor
        using var clock1 = new TestClock();
        clock1.Settings.LocalOffset.Should().Be(TimeSpan.Zero);
        clock1.Settings.RealOffset.Should().Be(TimeSpan.Zero);
        clock1.Settings.Multiplier.Should().Be(1);

        // Constructor with parameters
        var localOffset = TimeSpan.FromHours(5);
        var realOffset = TimeSpan.FromMinutes(30);
        var multiplier = 2.0;
        using var clock2 = new TestClock(localOffset, realOffset, multiplier);
        clock2.Settings.LocalOffset.Should().Be(localOffset);
        clock2.Settings.RealOffset.Should().Be(realOffset);
        clock2.Settings.Multiplier.Should().Be(multiplier);

        // Constructor with settings
        var settings = new TestClockSettings(localOffset, realOffset, multiplier);
        using var clock3 = new TestClock(settings);
        clock3.Settings.Should().BeSameAs(settings);
    }

    [Fact]
    public void NowPropertyTest()
    {
        // arrange
        using var clock = new TestClock();

        // act
        var now = clock.Now;
        var systemNow = Moment.CpuNow;

        // assert
        (systemNow - now).Should().BeLessThan(Epsilon);

        // act: with offset
        using var clockWithOffset = new TestClock(TimeSpan.FromHours(1));
        var offsetNow = clockWithOffset.Now;

        // assert
        (offsetNow - systemNow - TimeSpan.FromHours(1)).Should().BeLessThan(Epsilon);
    }

    [Fact]
    public void TimeConversionTest()
    {
        // arrange
        var localOffset = TimeSpan.FromHours(2);
        using var clock = new TestClock(localOffset);
        var realTime = Moment.CpuNow;

        // act
        var localTime = clock.ToLocalTime(realTime);
        var convertedBack = clock.ToRealTime(localTime);

        // assert
        (localTime - realTime - localOffset).Should().BeLessThan(Epsilon);
        (convertedBack - realTime).Should().BeLessThan(Epsilon);
    }

    [Fact]
    public void DurationConversionTest()
    {
        // arrange
        using var clock = new TestClock(TimeSpan.Zero, TimeSpan.Zero, 2.0);
        var realDuration = TimeSpan.FromMinutes(10);

        // act
        var localDuration = clock.ToLocalDuration(realDuration);
        var convertedBack = clock.ToRealDuration(localDuration);

        // assert
        localDuration.Should().Be(TimeSpan.FromMinutes(20));
        convertedBack.Should().Be(realDuration);
    }

    [Fact]
    public void SetToTest()
    {
        // arrange
        using var clock = new TestClock();
        var targetMoment = new Moment(new DateTime(2024, 6, 15, 12, 0, 0, DateTimeKind.Utc));

        // act
        clock.SetTo(targetMoment);
        var clockNow = clock.Now;

        // assert
        (clockNow - targetMoment).Should().BeLessThan(Epsilon);
    }

    [Fact]
    public void OffsetByTest()
    {
        // arrange
        using var clock = new TestClock();
        var initialNow = clock.Now;

        // act
        clock.OffsetBy(TimeSpan.FromHours(3));
        var afterOffset = clock.Now;

        // assert
        (afterOffset - initialNow - TimeSpan.FromHours(3)).Should().BeLessThan(Epsilon);

        // act: milliseconds overload
        clock.OffsetBy(1000);
        var afterMillisOffset = clock.Now;

        // assert
        (afterMillisOffset - afterOffset - TimeSpan.FromSeconds(1)).Should().BeLessThan(Epsilon);
    }

    [Fact]
    public void SpeedupByTest()
    {
        // arrange
        using var clock = new TestClock();
        var initialNow = clock.Now;

        // act
        clock.SpeedupBy(2.0);

        // assert
        clock.Settings.Multiplier.Should().Be(2.0);
        // The local time should still be close to what it was
        // (SpeedupBy preserves current local time)
        var afterSpeedup = clock.Now;
        (afterSpeedup - initialNow).Should().BeLessThan(Epsilon);
    }

    [Fact]
    public void SettingsChangeTest()
    {
        // arrange
        using var clock = new TestClock();
        var initialSettings = clock.Settings;
        var newSettings = new TestClockSettings(TimeSpan.FromHours(1));

        // act
        clock.Settings = newSettings;

        // assert
        clock.Settings.Should().BeSameAs(newSettings);
        initialSettings.IsUsable.Should().BeFalse();
    }

    [Fact]
    public void SettingsRejectUsedTest()
    {
        // arrange
        using var clock = new TestClock();
        var settings = clock.Settings;
        // Mark settings as used by changing them
        clock.Settings = new TestClockSettings();

        // act
        var action = () => clock.Settings = settings;

        // assert
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ToStringTest()
    {
        // arrange
        using var clock = new TestClock(TimeSpan.FromHours(1), TimeSpan.FromMinutes(30), 2.0);

        // act
        var str = clock.ToString();

        // assert
        str.Should().Contain("TestClock");
        str.Should().Contain("01:00:00"); // LocalOffset
        str.Should().Contain("2"); // Multiplier
    }

    [Fact]
    public async Task DelayTest()
    {
        // arrange
        using var clock = new TestClock().SpeedupBy(10);
        var startedAt = CpuTimestamp.Now;

        // act
        await clock.Delay(TimeSpan.FromSeconds(1));
        var elapsed = startedAt.Elapsed;

        // assert
        // With 10x speedup, 1 second local time = 0.1 seconds real time
        elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(50));
        elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task DelayWithCancellationTest()
    {
        // arrange
        using var clock = new TestClock();
        using var cts = new CancellationTokenSource(50);

        // act
        var action = async () => await clock.Delay(TimeSpan.FromSeconds(10), cts.Token);

        // assert
        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task DelayWithSettingsChangeTest()
    {
        // arrange
        using var clock = new TestClock();
        var startedAt = CpuTimestamp.Now;

        // act
        // Start a delay and change settings during it
        var delayTask = clock.Delay(TimeSpan.FromSeconds(10));

        // Wait a bit then speed up the clock significantly
        await Task.Delay(50);
        clock.SpeedupBy(1000);

        await delayTask;
        var elapsed = startedAt.Elapsed;

        // assert
        // Should complete much faster than 10 seconds
        elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task DelayNegativeThrowsTest()
    {
        // arrange
        using var clock = new TestClock();

        // act
        // Note: -1 ms equals Timeout.InfiniteTimeSpan, so we use -2 ms
        var action = async () => await clock.Delay(TimeSpan.FromMilliseconds(-2));

        // assert
        await action.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task DelayInfiniteTest()
    {
        // arrange
        using var clock = new TestClock();
        using var cts = new CancellationTokenSource(100);

        // act
        var action = async () => await clock.Delay(Timeout.InfiniteTimeSpan, cts.Token);

        // assert
        await action.Should().ThrowAsync<OperationCanceledException>();
    }
}
