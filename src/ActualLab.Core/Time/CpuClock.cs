using ActualLab.Time.Internal;

namespace ActualLab.Time;

// How Now is kept from going backward without a write per read, provided that Source is monotonic
// (it may fail, be replaced, or step back below Checkpoint, though):
// - A reading above State.Checkpoint + CheckpointPeriod is returned only after it becomes the new Checkpoint,
//   so a state never returns anything above this limit.
// - Checkpoint changes only in the current state and only inside the lock, so the limit of a replaced state
//   is final, and the next state starts at or above it.

/// <summary>
/// A <see cref="MomentClock"/> that never goes backward, doesn't depend on system date changes, and counts
/// the time the device sleeps. It reads <see cref="Source"/> and switches to a managed fallback if that fails.
/// </summary>
public sealed class CpuClock : MomentClock
{
    // The order of static fields is important: NewInitialState uses the ones above it
    private static readonly long CheckpointPeriod = TimeSpan.FromMilliseconds(10).Ticks;
#if NET9_0_OR_GREATER
    private static readonly Lock StaticLock = new();
#else
    private static readonly object StaticLock = new();
#endif
    private static readonly SleepDetectingCpuClockSource Fallback = new();
    private static State _state = NewInitialState();

    public static readonly CpuClock Instance = new();

    // Can be changed at any moment: Now stays monotonic, but every change moves it ~10ms forward
    public static CpuClockSource Source {
        get => Volatile.Read(ref _state).Source;
        set {
            if (value is null)
                throw new ArgumentNullException(nameof(value));

            var fallbackReason = ReferenceEquals(value, CpuClockSource.Default)
                ? CpuClockSources.FallbackReason
                : null;
            lock (StaticLock)
                SetSourceFromLock(value, fallbackReason);
        }
    }

    public static bool IsFallback => FallbackReason is not null;
    public static string? FallbackReason => Volatile.Read(ref _state).FallbackReason;

    public override Moment Now {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => new(GetNowTicks());
    }

    private static State NewInitialState()
        => NewState(
            CpuClockSource.Default,
            Moment.Now.EpochOffsetTicks,
            GetFallbackTicks(),
            CpuClockSources.FallbackReason);

    private static State NewState(CpuClockSource source, long startsAt, long fallbackTicks, string? fallbackReason)
    {
        if (TryGetTicks(source, out var ticks, out var error))
            return new State(source, startsAt - ticks, startsAt, fallbackTicks, fallbackReason);

        fallbackReason = GetFallbackReason(source, error);
        return new State(Fallback, startsAt - fallbackTicks, startsAt, fallbackTicks, fallbackReason);
    }

    private CpuClock() { }

    // Protected/internal methods

    internal static long GetNowTicks()
    {
        var state = Volatile.Read(ref _state);
        if (!TryGetTicks(state.Source, out var ticks, out _))
            return GetNowTicksSlow();

        var now = state.Offset + ticks;
        return (ulong)(now - Volatile.Read(ref state.Checkpoint)) <= (ulong)CheckpointPeriod
            ? now
            : GetNowTicksSlow();
    }

    // Private methods

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long GetNowTicksSlow()
    {
        lock (StaticLock) {
            var state = _state;
            if (!TryGetTicks(state.Source, out var ticks, out var error))
                return SetSourceFromLock(Fallback, GetFallbackReason(state.Source, error)).Checkpoint;

            var now = state.Offset + ticks;
            var checkpoint = state.Checkpoint;
            if (now > checkpoint) {
                state.FallbackTicks = GetFallbackTicks();
                Volatile.Write(ref state.Checkpoint, now);
                return now;
            }

            // A source that went back (e.g. after a VM snapshot restore) would freeze Now or move it back
            return now < checkpoint
                ? SetSourceFromLock(state.Source, state.FallbackReason).Checkpoint
                : checkpoint;
        }
    }

    private static State SetSourceFromLock(CpuClockSource source, string? fallbackReason)
    {
        var state = _state;
        var fallbackTicks = GetFallbackTicks();
        var elapsed = Math.Max(0, fallbackTicks - state.FallbackTicks);
        var startsAt = state.Checkpoint + CheckpointPeriod + elapsed;
        var newState = NewState(source, startsAt, fallbackTicks, fallbackReason);
        Volatile.Write(ref _state, newState);
        return newState;
    }

    private static bool TryGetTicks(CpuClockSource source, out long ticks, out Exception? error)
    {
        try {
            error = null;
            return source.TryGetTicks(out ticks);
        }
        catch (Exception e) {
            error = e;
            ticks = 0;
            return false;
        }
    }

    private static long GetFallbackTicks()
    {
        _ = Fallback.TryGetTicks(out var ticks);
        return ticks;
    }

    // Uses the type name rather than CpuClockSource.Name, which is virtual and may throw
    private static string GetFallbackReason(CpuClockSource source, Exception? error)
        => error is null
            ? $"{source.GetType().Name} returned an error."
            : $"{source.GetType().Name} failed with {error.GetType().Name}.";

    // Nested types

    private sealed class State(
        CpuClockSource source,
        long offset,
        long checkpoint,
        long fallbackTicks,
        string? fallbackReason)
    {
        public readonly CpuClockSource Source = source;
        public readonly long Offset = offset;
        public readonly string? FallbackReason = fallbackReason;
        public long Checkpoint = checkpoint;
        public long FallbackTicks = fallbackTicks; // The fallback's reading at the Checkpoint
    }
}
