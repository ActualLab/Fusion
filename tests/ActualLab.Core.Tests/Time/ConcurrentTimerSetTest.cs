using ActualLab.OS;
using ActualLab.Testing.Collections;
#if !NETFRAMEWORK
using FlakyTest.XUnit.Attributes;
#endif

namespace ActualLab.Tests.Time;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ConcurrentTimerSetTest(ITestOutputHelper @out) : TestBase(@out)
{
    public class Timer
    {
        private readonly ThreadSafe<Moment> _firedAt = new();

        public Moment DueAt { get; init; }

        public Moment FiredAt {
            get => _firedAt.Value;
            set => _firedAt.Value = value;
        }
    }

    private int _runnerId;

#if !NETFRAMEWORK
    [FlakyFact("Time-dependent", 3)]
#else
    [Fact]
#endif
    public async Task BasicTest()
    {
        // arrange
        var clock = MomentClockSet.Default.CpuClock;
        await using var timerSet = new ConcurrentTimerSet<Timer>(
            new() {
                Clock = clock,
                TickSource = new TickSource(TimeSpan.FromMilliseconds(10)),
            },
            timer => timer.FiredAt = clock.Now);

        // act + assert: AddOrUpdateToLater
        var t = new Timer();
        timerSet.AddOrUpdate(t, clock.Now + TimeSpan.FromSeconds(2));
        timerSet.AddOrUpdateToEarlier(t, clock.Now + TimeSpan.FromSeconds(3))
            .Should().BeFalse();
        timerSet.AddOrUpdateToLater(t, clock.Now + TimeSpan.FromSeconds(3))
            .Should().BeTrue();
        t.FiredAt.Should().Be(default);
        await TestExt.When(() => t.FiredAt.Should().NotBe(default), TimeSpan.FromSeconds(5));

        // act + assert: AddOrUpdateToEarlier
        t = new Timer();
        timerSet.AddOrUpdate(t, clock.Now + TimeSpan.FromSeconds(5));
        timerSet.AddOrUpdateToLater(t, clock.Now + TimeSpan.FromSeconds(2))
            .Should().BeFalse();
        timerSet.AddOrUpdateToEarlier(t, clock.Now + TimeSpan.FromSeconds(2))
            .Should().BeTrue();
        t.FiredAt.Should().Be(default);
        await TestExt.When(() => t.FiredAt.Should().NotBe(default), TimeSpan.FromSeconds(5));

        // act + assert: Remove
        t = new Timer();
        timerSet.Remove(t).Should().BeFalse();
        timerSet.AddOrUpdate(t, clock.Now + TimeSpan.FromSeconds(2));
        t.FiredAt.Should().Be(default);
        timerSet.Remove(t).Should().BeTrue();
        t.FiredAt.Should().Be(default);
        await Delay(0.5);
        t.FiredAt.Should().Be(default);
    }

#if !NETFRAMEWORK
    [FlakyFact("Time-dependent", 3)]
#else
    [Fact]
#endif
    public async Task RemoveTest()
    {
        // arrange
        var clock = MomentClockSet.Default.CpuClock;
        await using var timerSet = new ConcurrentTimerSet<Timer>(
            new() {
                Clock = clock,
                TickSource = new TickSource(TimeSpan.FromMilliseconds(10)),
            },
            timer => timer.FiredAt = clock.Now);

        var t = new Timer();

        // act + assert: remove before and after adding
        timerSet.Remove(t).Should().BeFalse();
        timerSet.AddOrUpdate(t, clock.Now + TimeSpan.FromMilliseconds(100));
        timerSet.Remove(t).Should().BeTrue();
        t.FiredAt.Should().Be(default);

        // act + assert: the removed timer never fires
        await clock.Delay(300);
        t.FiredAt.Should().Be(default);
    }

#if !NETFRAMEWORK
    [FlakyFact("Time-dependent", 3)]
#else
    [Fact]
#endif
    [Stress]
    public async Task RandomTimerTest()
    {
        var taskCount = TestRunnerInfo.IsBuildAgent() ? 1 : HardwareInfo.GetProcessorCountFactor(10);
        var maxDelta = 1500;
        var rnd = new Random();
        var tasks = Enumerable.Range(0, (int) MathExt.Max(taskCount / 10, 1))
            .Select(_ => Task.Run(() => OneRandomTest(rnd.Next(100), 3000, maxDelta)))
            .ToArray();
        await Task.WhenAll(tasks).SilentAwait();
        tasks = Enumerable.Range(0, taskCount)
            .Select(_ => Task.Run(() => OneRandomTest(rnd.Next(100), 3000, maxDelta)))
            .ToArray();
        await Task.WhenAll(tasks);
    }

    // [Fact]
    [FullRunOnlyFact]
    public async Task TimerPerformanceTest()
    {
        var clock = MomentClockSet.Default.CpuClock;
        var timerSet = new ConcurrentTimerSet<Timer>(
            new() {
                TickSource = new TickSource(TimeSpan.FromMilliseconds(100)),
            },
            timer => timer.FiredAt = clock.Now);
        await using (timerSet) {
            var tasks = Enumerable.Range(0, HardwareInfo.GetProcessorCountFactor())
#pragma warning disable CA2025 // Ensure tasks using 'IDisposable' instances complete before the instances are disposed
                .Select(_ => Task.Run(() => OneRandomTest(timerSet, 100_000, 5000, 1000)))
#pragma warning restore CA2025
                .ToArray();
            await Task.WhenAll(tasks);
            WriteLine("ConcurrentTimerSet is disposing...");
        }
        WriteLine("ConcurrentTimerSet is disposed.");
    }

    private async Task OneRandomTest(int timerCount, int maxDuration, int maxDelta)
    {
        var clock = MomentClockSet.Default.CpuClock;
        await using var timerSet = new ConcurrentTimerSet<Timer>(
            new() {
                TickSource = new TickSource(TimeSpan.FromMilliseconds(100)),
            },
            timer => timer.FiredAt = clock.Now);
        await OneRandomTest(timerSet, timerCount, maxDuration, maxDelta);
    }

    private async Task OneRandomTest(ConcurrentTimerSet<Timer> timerSet, int timerCount, int maxDuration, int maxDelta)
    {
        var runner = $"Runner {Interlocked.Increment(ref _runnerId)}";
        var rnd = new Random();
        var clock = timerSet.Clock;
        var start = clock.Now + TimeSpan.FromSeconds(0.5);
        var timers = Enumerable
            .Range(0, timerCount)
            .Select(_ => new Timer() {
                DueAt = start + TimeSpan.FromMilliseconds(rnd.Next(maxDuration))
            })
            .ToList();
        WriteLine($"{runner}: Timers created.");

        foreach (var timer in timers)
            timerSet.AddOrUpdate(timer, timer.DueAt);
        WriteLine($"{runner}: Timers enqueued.");

        var maxDueAt = timers.Count != 0 ? timers.Max(t => t.DueAt) : start;
        await clock.Delay(maxDueAt);
        await TestExt.When(() => timerSet.Count.Should().Be(0), TimeSpan.FromSeconds(1));
        WriteLine($"{runner}: All timers should be fired.");

        foreach (var timer in timers) {
            var delta = timer.FiredAt - timer.DueAt;
            delta.Should().BeCloseTo(TimeSpan.Zero, TimeSpan.FromMilliseconds(maxDelta));
        }
        WriteLine($"{runner}: Checks completed.");
    }
}
