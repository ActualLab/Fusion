using System.Diagnostics;
using ActualLab.OS;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Time;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class CpuClockTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    [Fact]
    public void DefaultSourceShouldBeSleepAware()
    {
        // act
        var source = CpuClock.Source;
        WriteLine($"{source}, fallback reason: {CpuClock.FallbackReason ?? "none"}");

        // assert
        source.Should().BeSameAs(CpuClockSource.Default);
        source.IsSleepAware.Should().BeTrue();
        CpuClock.IsFallback.Should().BeFalse(); // Tests run only on OSes with a native source
        if (OSInfo.IsWindows)
            source.Should().BeOfType<StopwatchCpuClockSource>();
    }

    [Theory]
    [InlineData("default")]
    [InlineData("stopwatch")]
    [InlineData("sleep-detecting")]
    public void NowShouldAdvanceAtStopwatchRate(string sourceName)
    {
        // arrange
        using var _ = RestoreSource();
        CpuClock.Source = sourceName switch {
            "default" => CpuClockSource.Default,
            "stopwatch" => new StopwatchCpuClockSource(),
            _ => new SleepDetectingCpuClockSource(),
        };

        // act
        var stopwatch = Stopwatch.StartNew();
        var startedAt = CpuClock.Instance.Now;
        Thread.Sleep(1500);
        var elapsed = Moment.CpuNow - startedAt;

        // assert
        elapsed.Should().BeCloseTo(stopwatch.Elapsed, TimeSpan.FromMilliseconds(100));
        (Moment.CpuNow - CpuClock.Instance.Now).Should().BeCloseTo(TimeSpan.Zero, TimeSpan.FromMilliseconds(100));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailingSourceShouldBeReplacedWithFallback(bool mustThrow)
    {
        // arrange
        using var _ = RestoreSource();
        var source = new TestSource();
        CpuClock.Source = source;
        CpuClock.Source.Should().BeSameAs(source);
        CpuClock.IsFallback.Should().BeFalse();

        // act
        var before = Moment.CpuNow;
        if (mustThrow)
            source.Error = new EntryPointNotFoundException();
        else
            source.IsFailing = true;
        var after = Moment.CpuNow;

        // assert
        after.Should().BeGreaterThanOrEqualTo(before);
        (after - before).Should().BeLessThan(Second);
        CpuClock.IsFallback.Should().BeTrue();
        CpuClock.FallbackReason.Should().Contain(nameof(TestSource));
        CpuClock.Source.Should().BeOfType<SleepDetectingCpuClockSource>();

        // act + assert: the fallback keeps going
        Thread.Sleep(200);
        (Moment.CpuNow - after).Should().BeGreaterThan(TimeSpan.FromMilliseconds(150));

        // act + assert: the fallback can be replaced
        CpuClock.Source = CpuClockSource.Default;
        CpuClock.IsFallback.Should().BeFalse();
        Moment.CpuNow.Should().BeGreaterThan(after);
    }

    [Fact]
    public void FailingSourceShouldNotBeAssigned()
    {
        // arrange
        using var _ = RestoreSource();
        var before = Moment.CpuNow;

        // act
        CpuClock.Source = new TestSource() { Error = new DllNotFoundException() };

        // assert
        CpuClock.IsFallback.Should().BeTrue();
        CpuClock.FallbackReason.Should().Contain(nameof(DllNotFoundException));
        Moment.CpuNow.Should().BeGreaterThanOrEqualTo(before);
    }

    [Fact]
    public void NowShouldFollowForwardJump()
    {
        // arrange
        using var _ = RestoreSource();
        var source = new TestSource();
        CpuClock.Source = source;
        var before = Moment.CpuNow;

        // act
        source.Offset += TimeSpan.FromMilliseconds(300).Ticks; // It's never undone, so must be small
        var after = Moment.CpuNow;

        // assert
        (after - before).Should().BeCloseTo(TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void NowShouldIgnoreBackwardJumpBelowCheckpoint()
    {
        // arrange
        using var _ = RestoreSource();
        var source = new TestSource() { IsFrozen = true };
        CpuClock.Source = source;
        source.Offset += TimeSpan.FromMilliseconds(9).Ticks; // Doesn't move the checkpoint
        var before = Moment.CpuNow;

        // act
        source.Offset -= TimeSpan.FromMilliseconds(15).Ticks;
        var after = Moment.CpuNow;

        // assert
        after.Should().BeGreaterThanOrEqualTo(before);
    }

    [Fact]
    public void NowShouldIgnoreBackwardJump()
    {
        // arrange
        using var _ = RestoreSource();
        var source = new TestSource();
        CpuClock.Source = source;
        var before = Moment.CpuNow;

        // act
        source.Offset -= TimeSpan.FromHours(8).Ticks;
        var after = Moment.CpuNow;

        // assert
        after.Should().BeGreaterThanOrEqualTo(before);
        (after - before).Should().BeLessThan(Second);
        Thread.Sleep(200);
        (Moment.CpuNow - after).Should().BeGreaterThan(TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public void NowShouldStayMonotonicOnConcurrentSwitch()
    {
        // arrange
        using var _ = RestoreSource();
        var isCompleted = 0;
        var lastSeen = Moment.CpuNow.EpochOffsetTicks;
        var errorCount = 0;
        var readers = Enumerable.Range(0, Math.Max(2, Environment.ProcessorCount / 2))
            .Select(_ => new Thread(() => {
                while (Volatile.Read(ref isCompleted) == 0) {
                    // Any value published before the read starts must not exceed the read value
                    var seen = Interlocked.Read(ref lastSeen);
                    var now = Moment.CpuNow.EpochOffsetTicks;
                    if (now < seen)
                        Interlocked.Increment(ref errorCount);
                    while (now > seen) {
                        var oldSeen = Interlocked.CompareExchange(ref lastSeen, now, seen);
                        if (oldSeen == seen)
                            break;

                        seen = oldSeen;
                    }
                }
            }))
            .ToList();

        // act
        readers.ForEach(x => x.Start());

        // Every switch moves the clock forward by ~10ms, so their number is limited
        for (var i = 0; i < 48; i++) {
            var source = new TestSource();
            CpuClock.Source = (i % 4) switch {
                0 => source,
                1 => new SleepDetectingCpuClockSource(),
                2 => new StopwatchCpuClockSource(),
                _ => CpuClockSource.Default,
            };
            Thread.SpinWait(100_000);
            switch (i % 12) {
            case 0:
                source.Error = new InvalidOperationException();
                break;
            case 4:
                source.IsFailing = true;
                break;
            case 8:
                source.Offset -= TimeSpan.FromMinutes(1).Ticks;
                break;
            }
            Thread.SpinWait(100_000);
        }
        Volatile.Write(ref isCompleted, 1);
        readers.ForEach(x => x.Join());

        // assert
        errorCount.Should().Be(0);
    }

    // SleepDetectingCpuClockSource

    [Fact]
    public void SleepDetectingSourceShouldCountSleepOnce()
    {
        // arrange
        var source = new TestSleepDetectingSource();
        var t0 = source.GetTicks();

        // act + assert: awake
        source.Advance(TimeSpan.FromSeconds(5));
        (source.GetTicks() - t0).Should().Be(TimeSpan.FromSeconds(5).Ticks);

        // act + assert: sleep, observed by the first read after it
        source.Sleep(TimeSpan.FromHours(8));
        (source.GetTicks() - t0).Should().Be((TimeSpan.FromHours(8) + TimeSpan.FromSeconds(5)).Ticks);

        // act + assert: it must be counted once
        source.Advance(Second);
        (source.GetTicks() - t0).Should().Be((TimeSpan.FromHours(8) + TimeSpan.FromSeconds(6)).Ticks);

        // act + assert: two sleeps in a row
        source.Sleep(TimeSpan.FromMinutes(1));
        _ = source.GetTicks();
        source.Sleep(TimeSpan.FromMinutes(1));
        (source.GetTicks() - t0).Should().Be((TimeSpan.FromHours(8) + TimeSpan.FromSeconds(126)).Ticks);
    }

    [Fact]
    public void SleepDetectingSourceShouldIgnoreBackwardDateChange()
    {
        // arrange
        var source = new TestSleepDetectingSource();
        var t0 = source.GetTicks();

        // act + assert: date change
        source.Advance(TimeSpan.FromSeconds(5));
        source.System -= TimeSpan.FromDays(1).Ticks;
        (source.GetTicks() - t0).Should().Be(TimeSpan.FromSeconds(5).Ticks);

        // act + assert: the sleep that follows is still detected
        source.Sleep(TimeSpan.FromHours(1));
        (source.GetTicks() - t0).Should().Be((TimeSpan.FromHours(1) + TimeSpan.FromSeconds(5)).Ticks);
    }

    [Fact]
    public void SleepDetectingSourceShouldIgnoreClockDrift()
    {
        // arrange
        var source = new TestSleepDetectingSource();
        var t0 = source.GetTicks();

        // act + assert: 0.05% drift with rare reads
        source.Advance(TimeSpan.FromHours(10));
        source.System += TimeSpan.FromSeconds(18).Ticks;
        (source.GetTicks() - t0).Should().Be(TimeSpan.FromHours(10).Ticks);

        // act + assert: 2% drift with frequent reads
        for (var i = 0; i < 1000; i++) {
            source.Advance(Second);
            source.System += TimeSpan.FromMilliseconds(20).Ticks;
            _ = source.GetTicks();
        }
        (source.GetTicks() - t0).Should().Be((TimeSpan.FromHours(10) + TimeSpan.FromSeconds(1000)).Ticks);
    }

    [Fact]
    public void SleepDetectingSourceShouldIgnorePausedThread()
    {
        // arrange
        var source = new TestSleepDetectingSource();
        var t0 = source.GetTicks();
        // The thread is paused between the two readings for 1 minute, the device is awake
        source.BeforeSystemRead = () => {
            source.BeforeSystemRead = null;
            source.Advance(TimeSpan.FromMinutes(1));
        };

        // act
        var elapsedTicks = source.GetTicks() - t0;

        // assert
        elapsedTicks.Should().Be(TimeSpan.FromMinutes(1).Ticks);
    }

    // Private methods

    private static Disposable<CpuClockSource> RestoreSource()
        => new(CpuClock.Source, static source => CpuClock.Source = source);

    // Nested types

    private sealed class TestSource : CpuClockSource
    {
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private long _offset = TimeSpan.FromDays(1).Ticks;

        public override bool IsSleepAware => false;
        public volatile bool IsFailing;
        public volatile Exception? Error;
        public bool IsFrozen { get; init; }

        public long Offset {
            get => Interlocked.Read(ref _offset);
            set => Interlocked.Exchange(ref _offset, value);
        }

        public override bool TryGetTicks(out long ticks)
        {
            if (Error is { } error)
                throw error;

            ticks = (IsFrozen ? 0 : _stopwatch.Elapsed.Ticks) + Offset;
            return !IsFailing;
        }
    }

    private sealed class TestSleepDetectingSource : SleepDetectingCpuClockSource
    {
        public long Awake = TimeSpan.FromMinutes(1).Ticks;
        public long System = DateTime.UtcNow.Ticks;
        public Action? BeforeSystemRead;

        public long GetTicks()
        {
            TryGetTicks(out var ticks).Should().BeTrue();
            return ticks;
        }

        public void Advance(TimeSpan duration)
        {
            Awake += duration.Ticks;
            System += duration.Ticks;
        }

        public void Sleep(TimeSpan duration)
            => System += duration.Ticks;

        protected override long GetAwakeTicks()
            => Awake;

        protected override long GetSystemTicks()
        {
            BeforeSystemRead?.Invoke();
            return System;
        }
    }
}
