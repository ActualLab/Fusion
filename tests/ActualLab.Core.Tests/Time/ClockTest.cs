using System.Reactive.Linq;
using ActualLab.Testing.Collections;
using ActualLab.Time.Testing;
#if !NETFRAMEWORK
using FlakyTest.XUnit.Attributes;
#endif

namespace ActualLab.Tests.Time;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ClockTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static double ToleranceMultiplier => TestRunnerInfo.IsBuildAgent() ? 5 : 1;

#if !NETFRAMEWORK
    [FlakyFact("Time-dependent", 3)]
#else
    [Fact]
#endif
    public async Task BasicTest()
    {
        // arrange
        var epsilon = TimeSpan.FromSeconds(1 * ToleranceMultiplier);
        var epsilon10 = epsilon.MultiplyBy(10);
        using var clock = new TestClock().SpeedupBy(10).OffsetBy(1000);
        var realStart = Moment.CpuNow;
        var clockStart = clock.Now;

        // assert: initial state
        ShouldEqual(Moment.Now, DateTime.Now.ToMoment(), epsilon);
        ShouldEqual(realStart, clock.ToRealTime(clockStart), epsilon);
        ShouldEqual(clockStart, clock.ToLocalTime(realStart), epsilon10);
        ShouldEqual(clockStart, realStart + TimeSpan.FromSeconds(1), epsilon);

        // act: delay
        await clock.Delay(TimeSpan.FromSeconds(5));

        // assert
        ShouldEqual(realStart + TimeSpan.FromSeconds(0.5), Moment.CpuNow, epsilon);
        ShouldEqual(clockStart + TimeSpan.FromSeconds(5), clock.Now, epsilon10);
        WriteLine(clock.Now.ToString());

        // act: offset
        clock.OffsetBy(1000);

        // assert
        ShouldEqual(clockStart + TimeSpan.FromSeconds(6), clock.Now, epsilon10);

        // act: slow down, then delay
        clock.SpeedupBy(0.1);
        await clock.Delay(TimeSpan.FromSeconds(0.5));

        // assert
        ShouldEqual(realStart + TimeSpan.FromSeconds(1), Moment.CpuNow, epsilon);
        ShouldEqual(clockStart + TimeSpan.FromSeconds(6.5), clock.Now, epsilon10);
    }

#if !NETFRAMEWORK
    [FlakyFact("Time-dependent", 3)]
#else
    [Fact]
#endif
    public async Task TimerTest1()
    {
        // arrange
        using var clock = new TestClock().SpeedupBy(10).OffsetBy(1000);
        var clockStart = clock.Now;

        // act
        // ReSharper disable once AccessToDisposedClosure
        var firedAt = clock.Timer(3000).Select(_ => clock.Now).ToEnumerable().Single();

        // assert
        ShouldEqual(firedAt, clockStart + TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3 * ToleranceMultiplier));

        await Task.Yield(); // Just to suppress warning.
    }

#if !NETFRAMEWORK
    [FlakyFact("Time-dependent", 3)]
#else
    [Fact]
#endif
    public async Task TimerTest2()
    {
        // arrange
        var epsilon = TimeSpan.FromSeconds(0.9 * ToleranceMultiplier);
        using var clock = new TestClock().SpeedupBy(10).OffsetBy(1000);
        var realStart = Moment.CpuNow;
        var clockStart = clock.Now;

        var m = 100.0;
        clock.SpeedupBy(1/m);
        var speedupTask = Task.Run<Task>(async () => {
            await Task.Delay(100);
            clock.SpeedupBy(m);
        });

        // act
        var firedAt = clock.Timer(1000).Select(i => Moment.CpuNow).ToEnumerable().Single();

        // assert
        // O.2 = 0.1s in Task.Delay + 0.1s to wait for the remainder of the timer,
        // b/c the end time was set when the clock was ticking 10x slower than normal
        ShouldEqual(firedAt, realStart + TimeSpan.FromSeconds(0.2), epsilon);

        await speedupTask;
    }

    [Fact]
    public async Task IntervalTest()
    {
        // arrange
        var epsilon = TimeSpan.FromSeconds(1 * ToleranceMultiplier);
        using var clock = new TestClock();
        var realStart = Moment.CpuNow;

        var m = 10.0;
        clock.SpeedupBy(1/m);
        var speedupTask = Task.Run<Task>(async () => {
            await Task.Delay(350);
            clock.SpeedupBy(m);
        });

        // act
        var timings = clock.Interval(10)
            .Select(i => Moment.CpuNow - realStart)
            .Take(10)
            .ToEnumerable().ToArray();
        var deltas = timings.Zip(timings.Skip(1), (a, b) => b - a).ToArray();

        WriteLine(deltas.Select(d => (long)d.TotalMilliseconds).ToDelimitedString());

        // assert
        foreach (var d in deltas.Take(2))
            ShouldEqual(TimeSpan.FromMilliseconds(100), d, epsilon);
        foreach (var d in deltas.Skip(3))
            ShouldEqual(TimeSpan.FromMilliseconds(10), d, epsilon);

        await speedupTask;
    }

    [Fact]
    public async Task SpecialValuesTest()
    {
        var m = ToleranceMultiplier;
        async Task Test(MomentClock clock1)
        {
            // Negative value (but not infinity)
            await ((Func<Task>) (async () => {
                var cts = new CancellationTokenSource((int)(100 * m));
                await clock1.Delay(-2, cts.Token);
            })).Should().ThrowAsync<ArgumentOutOfRangeException>();
            await ((Func<Task>) (async () => {
                var cts = new CancellationTokenSource((int)(100 * m));
                await clock1.Delay(TimeSpan.FromMilliseconds(-2), cts.Token);
            })).Should().ThrowAsync<ArgumentOutOfRangeException>();

            // Infinity
            await ((Func<Task>) (async () => {
                var cts = new CancellationTokenSource((int)(100 * m));
                await clock1.Delay(Timeout.Infinite, cts.Token).SuppressCancellationAwait();
            })).Should().CompleteWithinAsync(TimeSpan.FromMilliseconds(1000 * m));
            await ((Func<Task>) (async () => {
                var cts = new CancellationTokenSource((int)(100 * m));
                await clock1.Delay(Timeout.InfiniteTimeSpan, cts.Token).SuppressCancellationAwait();
            })).Should().CompleteWithinAsync(TimeSpan.FromMilliseconds(1000 * m));

            // Zero
            await ((Func<Task>) (async () => {
                var cts = new CancellationTokenSource((int)(1000 * m));
                await clock1.Delay(0, cts.Token).SuppressCancellationAwait();
            })).Should().CompleteWithinAsync(TimeSpan.FromMilliseconds(500 * m));
            await ((Func<Task>) (async () => {
                var cts = new CancellationTokenSource((int)(1000 * m));
                await clock1.Delay(TimeSpan.Zero, cts.Token).SuppressCancellationAwait();
            })).Should().CompleteWithinAsync(TimeSpan.FromMilliseconds(500 * m));
        }

        await Test(MomentClockSet.Default.SystemClock);
        await Test(new TestClock());
    }

    protected static void ShouldEqual(TimeSpan a, TimeSpan b, TimeSpan epsilon)
        => Math.Abs((a - b).Ticks).Should().BeLessThan(epsilon.Ticks);

    protected static void ShouldEqual(Moment a, Moment b, TimeSpan epsilon)
        => Math.Abs((a - b).Ticks).Should().BeLessThan(epsilon.Ticks);
}
