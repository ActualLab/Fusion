namespace ActualLab.Async;

/// <summary>
/// Options of <see cref="AsyncEnumerableExt.Batch{T}"/> and <see cref="AsyncEnumerableExt.BatchAndFlatten{T}"/>.
/// A batch is released when it gets <see cref="MaxSize"/> items, when its first item is delayed
/// for <see cref="MaxDelay"/>, or when the source ends.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct BatchOptions(int MaxSize, TimeSpan MaxDelay)
{
    // Task.Delay doesn't support longer delays on older frameworks
    private static readonly TimeSpan MaxDelayLimit = TimeSpan.FromMilliseconds(int.MaxValue);

    public MomentClock? Clock { get; init; } // null = CpuClock

    public void Validate()
    {
        if (MaxSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxSize));
        if (MaxDelay < TimeSpan.Zero || MaxDelay > MaxDelayLimit)
            throw new ArgumentOutOfRangeException(nameof(MaxDelay));
    }
}
