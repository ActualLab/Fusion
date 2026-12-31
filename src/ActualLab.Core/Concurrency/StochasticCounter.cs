using ActualLab.Generators;
using ActualLab.OS;

namespace ActualLab.Concurrency;

/// <summary>
/// A probabilistic counter that increments or decrements atomically
/// with a configurable sampling precision, reducing contention on hot paths.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public struct StochasticCounter
{
    public const int MaxPrecision = 2048;
    public static int DefaultPrecision => HardwareInfo.ProcessorCountPo2;

    private int _value;

    public int Value {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Volatile.Read(ref _value);
    }

    public readonly int Mask;
    public readonly int Precision;

    public StochasticCounter(int precisionHint)
    {
        if (precisionHint < 1)
            throw new ArgumentOutOfRangeException(nameof(precisionHint));

        precisionHint = Math.Min(MaxPrecision, precisionHint);
        Mask = (int)Bits.GreaterOrEqualPowerOf2((ulong)precisionHint) - 1;
        Precision = Mask + 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Reset(int value = 0)
        => Interlocked.Exchange(ref _value, value);

    // Overloads w/o random

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryIncrement(int max)
        => TryIncrement(RandomShared.Next(), max);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryDecrement(int min)
        => TryDecrement(RandomShared.Next(), min);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int? Increment()
        => Increment(RandomShared.Next());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int? Decrement()
        => Decrement(RandomShared.Next());

    // Overloads with random

    // The value may exceed max by up to Precision - 1: a sampled increment that crosses max must stay,
    // otherwise the value never reaches max, and unsampled calls succeed forever
    public bool TryIncrement(int random, int max)
    {
        if (Volatile.Read(ref _value) >= max)
            return false;

        if (Increment(random) is { } value && value - Precision >= max) {
            Interlocked.Add(ref _value, -Precision); // Revert increment
            return false;
        }

        return true;
    }

    public bool TryDecrement(int random, int min)
    {
        if (Volatile.Read(ref _value) <= min)
            return false;

        if (Decrement(random) is { } value && value + Precision <= min) {
            Interlocked.Add(ref _value, Precision); // Revert decrement
            return false;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int? Increment(int random)
        => (random & Mask) == 0
            ? Interlocked.Add(ref _value, Precision)
            : null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int? Decrement(int random)
        => (random & Mask) == 0
            ? Interlocked.Add(ref _value, -Precision)
            : null;
}
