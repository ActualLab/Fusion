namespace ActualLab.Time.Internal;

/// <summary>
/// A <see cref="CpuClockSource"/> that reads CLOCK_MONOTONIC_RAW on Apple OSes, i.e. mach_continuous_time().
/// </summary>
internal sealed class AppleContinuousCpuClockSource : CpuClockSource
{
    private const int ClockMonotonicRaw = 4;

    public override bool TryGetTicks(out long ticks)
    {
        ticks = (long)(ClockGetTimeNanoseconds(ClockMonotonicRaw) / 100);
        return ticks != 0; // Zero means an error
    }

    // Private methods

#pragma warning disable CA5392, SYSLIB1054
#if NET5_0_OR_GREATER
    [SuppressGCTransition]
#endif
    [DllImport("libc", EntryPoint = "clock_gettime_nsec_np", ExactSpelling = true)]
    private static extern ulong ClockGetTimeNanoseconds(int clockId);
#pragma warning restore CA5392, SYSLIB1054
}
