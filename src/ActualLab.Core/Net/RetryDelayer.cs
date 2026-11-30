namespace ActualLab.Net;

/// <summary>
/// Default <see cref="IRetryDelayer"/> implementation with configurable delay
/// sequences and retry limits.
/// </summary>
public class RetryDelayer : IRetryDelayer
{
    // Task.Delay may not count the sleep of the device, so an overdue delay may last this long after it
    private static readonly TimeSpan MaxDelaySlice = TimeSpan.FromSeconds(10);

    private CancellationTokenSource _cancelDelaysCts = new();

#if NET9_0_OR_GREATER
    protected readonly Lock Lock = new();
#else
    protected readonly object Lock = new();
#endif

    public Func<MomentClock> ClockProvider { get; set; } = static () => CpuClock.Instance;

    public MomentClock Clock {
        get => field ??= ClockProvider.Invoke();
        set;
    }

    public RetryDelaySeq Delays { get; set; } = RetryDelaySeq.Fixed(1);
    public int? Limit { get; set; }

    public CancellationToken CancelDelaysToken {
        get {
            lock (Lock)
                return _cancelDelaysCts.Token;
        }
    }

    public virtual RetryDelay GetDelay(int tryIndex, CancellationToken cancellationToken = default)
    {
        if (Limit is { } limit && tryIndex >= limit)
            return RetryDelay.LimitExceeded;

        var delay = Delays[tryIndex];
        if (tryIndex == 0 || delay <= TimeSpan.Zero)
            return RetryDelay.None;

        delay = TimeSpanExt.Max(TimeSpan.FromMilliseconds(1), delay);
        var clock = Clock;
        var endsAt = clock.Now + delay;
        return (DelayImpl(), endsAt);

        async Task DelayImpl() {
            var cancelDelaysToken = CancelDelaysToken;
            using var commonCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, cancelDelaysToken);
            var commonToken = commonCts.Token;
            try {
                // maxDelay caps the total, so a clock that goes back can't extend it
                var maxDelay = delay;
                while (TimeSpanExt.Min(maxDelay, endsAt - clock.Now) is var remaining && remaining > TimeSpan.Zero) {
                    var slice = TimeSpanExt.Min(remaining, MaxDelaySlice);
                    await clock.Delay(slice, commonToken).ConfigureAwait(false);
                    maxDelay -= slice;
                }
            }
            catch (OperationCanceledException) when (cancelDelaysToken.IsCancellationRequested) {
                // We complete normally in this case
            }
        }
    }

    public virtual void CancelDelays()
    {
        CancellationTokenSource oldCancelDelaysCts;
        lock (Lock) {
            oldCancelDelaysCts = _cancelDelaysCts;
            _cancelDelaysCts = new();
        }
        oldCancelDelaysCts.CancelAndDisposeSilently();
    }
}
