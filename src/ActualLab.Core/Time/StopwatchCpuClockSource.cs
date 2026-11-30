using System.Diagnostics;
using ActualLab.OS;

namespace ActualLab.Time;

/// <summary>
/// A <see cref="CpuClockSource"/> based on <see cref="Stopwatch"/>, which counts sleep only on Windows.
/// </summary>
public sealed class StopwatchCpuClockSource : CpuClockSource
{
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public override bool IsSleepAware => OSInfo.IsWindows;

    public override bool TryGetTicks(out long ticks)
    {
        ticks = _stopwatch.Elapsed.Ticks;
        return true;
    }
}
