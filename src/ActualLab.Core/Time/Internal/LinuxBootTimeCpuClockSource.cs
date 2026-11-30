namespace ActualLab.Time.Internal;

/// <summary>
/// A <see cref="CpuClockSource"/> that reads CLOCK_BOOTTIME on Linux and Android.
/// </summary>
internal sealed unsafe class LinuxBootTimeCpuClockSource : CpuClockSource
{
    private const int ClockBootTime = 7;

    public override bool TryGetTicks(out long ticks)
    {
        var time = default(TimeSpec);
        if (ClockGetTime(ClockBootTime, &time) != 0) {
            ticks = 0;
            return false;
        }

        ticks = ((long)time.Seconds * TimeSpan.TicksPerSecond) + ((long)time.Nanoseconds / 100);
        return true;
    }

    // Private methods

#pragma warning disable CA5392, SYSLIB1054
#if NET5_0_OR_GREATER
    [SuppressGCTransition]
#endif
    [DllImport("libc", EntryPoint = "clock_gettime", ExactSpelling = true)]
    private static extern int ClockGetTime(int clockId, TimeSpec* time);
#pragma warning restore CA5392, SYSLIB1054

    // Nested types

    // Both fields are C "long" on 32-bit systems, too: the time64 version of clock_gettime
    // is exported under another name by 32-bit glibc and musl, and bionic doesn't have it.
    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public IntPtr Seconds;
        public IntPtr Nanoseconds;
    }
}
