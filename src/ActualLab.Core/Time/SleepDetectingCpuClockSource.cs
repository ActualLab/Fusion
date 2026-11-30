using System.Diagnostics;

namespace ActualLab.Time;

/// <summary>
/// A purely managed <see cref="CpuClockSource"/> that adds the time of sleep to <see cref="Stopwatch"/> time.
/// A significant advance of the system clock relative to the <see cref="Stopwatch"/> is considered a sleep,
/// so a forward date change looks like a sleep, and a backward one may hide it.
/// </summary>
public class SleepDetectingCpuClockSource : CpuClockSource
{
    private const int MaxReadAttempts = 5;
    private const int DriftShift = 10; // The two clocks may drift apart by ~0.1%, which isn't a sleep

    private static readonly long MinSleep = TimeSpan.FromSeconds(1).Ticks;
    private static readonly long BaselinePeriod = TimeSpan.FromSeconds(1).Ticks;
    private static readonly long MaxReadDuration = TimeSpan.FromMilliseconds(100).Ticks;

    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private Baseline? _baseline;

    public override bool TryGetTicks(out long ticks)
    {
        for (var attempt = 1;; attempt++) {
            var baseline = Volatile.Read(ref _baseline);
            var awakeTicks = GetAwakeTicks();
            var systemTicks = GetSystemTicks();
            if (baseline is null) {
                _ = Interlocked.CompareExchange(ref _baseline, new Baseline(awakeTicks, systemTicks, 0), null);
                continue;
            }

            ticks = awakeTicks + baseline.SleepTicks;
            var awakeDelta = awakeTicks - baseline.AwakeTicks;
            var gap = systemTicks - baseline.SystemTicks - awakeDelta;
            var isSleep = gap > MinSleep + (awakeDelta >> DriftShift);
            if (!isSleep && awakeDelta < BaselinePeriod)
                return true;

            // A thread that was paused between the two readings sees a gap as well
            if (GetAwakeTicks() - awakeTicks > MaxReadDuration) {
                if (attempt < MaxReadAttempts)
                    continue;

                return true;
            }

            var sleepTicks = baseline.SleepTicks + (isSleep ? gap : 0);
            var newBaseline = new Baseline(awakeTicks, systemTicks, sleepTicks);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _baseline, newBaseline, baseline), baseline)) {
                ticks = awakeTicks + sleepTicks;
                return true;
            }
        }
    }

    // Protected methods

    protected virtual long GetAwakeTicks()
        => _stopwatch.Elapsed.Ticks;

    protected virtual long GetSystemTicks()
        => DateTime.UtcNow.Ticks;

    // Nested types

    private sealed class Baseline(long awakeTicks, long systemTicks, long sleepTicks)
    {
        public readonly long AwakeTicks = awakeTicks;
        public readonly long SystemTicks = systemTicks;
        public readonly long SleepTicks = sleepTicks;
    }
}
