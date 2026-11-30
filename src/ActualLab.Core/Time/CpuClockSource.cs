using ActualLab.Time.Internal;

namespace ActualLab.Time;

/// <summary>
/// A monotonic tick source for <see cref="CpuClock"/>.
/// Assign a custom one to <see cref="CpuClock.Source"/> to replace the built-in choice.
/// </summary>
public abstract class CpuClockSource
{
    // The built-in choice for the current OS
    public static CpuClockSource Default => CpuClockSources.Default;

    public virtual string Name => GetType().Name;
    public virtual bool IsSleepAware => true;

    public override string ToString()
        => $"{Name}({nameof(IsSleepAware)} = {IsSleepAware})";

    // Ticks are 100ns each, their origin is arbitrary. They must be monotonic across threads: CpuClock doesn't
    // hide backward steps under 10ms. On false or an exception it switches to its fallback.
    // The implementation must not use CpuClock or Moment.CpuNow.
    public abstract bool TryGetTicks(out long ticks);
}
