namespace ActualLab.Time.Internal;

/// <summary>
/// Selects the <see cref="CpuClockSource"/> for the current OS.
/// </summary>
internal static class CpuClockSources
{
    public static readonly CpuClockSource Default;
    public static readonly string? FallbackReason;

    private static CpuClockSource? New()
    {
#if NET5_0_OR_GREATER
        if (OperatingSystem.IsWindows())
            return new StopwatchCpuClockSource();
        if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            return new LinuxBootTimeCpuClockSource();
        // IsIOS() is true on Mac Catalyst as well
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS())
            return new AppleContinuousCpuClockSource();
#else
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return new StopwatchCpuClockSource();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return new LinuxBootTimeCpuClockSource();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return new AppleContinuousCpuClockSource();
#endif
        return null;
    }

    static CpuClockSources()
    {
        try {
            var source = New();
            if (source is not null && Probe(source)) {
                Default = source;
                return;
            }

            FallbackReason = source is null
                ? "There is no suitable native clock on this OS."
                : $"{source.Name} returned an error.";
        }
        catch (Exception e) {
            FallbackReason = $"{e.GetType().Name}: {e.Message}";
        }
        Default = new SleepDetectingCpuClockSource();
    }

    // Private methods

    private static bool Probe(CpuClockSource source)
        => source.TryGetTicks(out var ticks1)
            && source.TryGetTicks(out var ticks2)
            && ticks2 >= ticks1;
}
