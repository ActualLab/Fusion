using ActualLab.Internal;

namespace ActualLab.Time.Testing;

/// <summary>
/// A <see cref="MomentClock"/> for testing that supports time offsetting, scaling,
/// and on-the-fly settings changes with proper delay recalculation.
/// </summary>
public sealed class TestClock : MomentClock, IDisposable
{
    // Task.Delay may not count the sleep of the device, so an overdue delay may last this long after it
    private static readonly TimeSpan MaxDelaySlice = TimeSpan.FromSeconds(10);

    private TestClockSettings _settings;

    public TestClockSettings Settings {
        get => Volatile.Read(ref _settings);
        set {
            if (!value.IsUsable)
                throw Errors.AlreadyUsed();
            var oldSettings = Interlocked.Exchange(ref _settings, value);
            oldSettings.Changed();
            oldSettings.Dispose();
        }
    }

    public override Moment Now
        => ToLocalTime(Moment.CpuNow);

    [JsonConstructor]
    public TestClock(TestClockSettings settings)
        => _settings = settings;
    public TestClock(TimeSpan localOffset = default, TimeSpan realOffset = default, double multiplier = 1)
        => _settings = new TestClockSettings(localOffset, realOffset, multiplier);
    public void Dispose() => Volatile.Read(ref _settings).Dispose();

    public override string ToString()
        => $"{GetType().Name}({Settings.LocalOffset} + {Settings.Multiplier} * (t - {Settings.RealOffset}))";

    // Operations

    public override Moment ToRealTime(Moment localTime) => Settings.ToRealTime(localTime);
    public override Moment ToLocalTime(Moment realTime) => Settings.ToLocalTime(realTime);
    public override TimeSpan ToRealDuration(TimeSpan localDuration) => Settings.ToRealDuration(localDuration);
    public override TimeSpan ToLocalDuration(TimeSpan realDuration) => Settings.ToLocalDuration(realDuration);

    public override async Task Delay(TimeSpan dueIn, CancellationToken cancellationToken = default)
    {
        if (dueIn == Timeout.InfiniteTimeSpan) {
            await Task.Delay(dueIn, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (dueIn < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(dueIn));

        TestClockSettings? settings = Settings;
        var dueAt = settings.Now + dueIn;
        while (true) {
            settings ??= Settings;
            var settingsChangedToken = settings.ChangedToken;
            var delta = (settings.ToRealTime(dueAt) - Moment.CpuNow).Positive();
            var slice = TimeSpanExt.Min(delta, MaxDelaySlice);
            try {
                if (!cancellationToken.CanBeCanceled) {
                    await Task.Delay(slice, settingsChangedToken).ConfigureAwait(false);
                }
                else {
                    using var cts = cancellationToken.LinkWith(settingsChangedToken);
                    await Task.Delay(slice, cts.Token).ConfigureAwait(false);
                }
                if (slice == delta)
                    return;
            }
            catch (OperationCanceledException) {
                if (!settingsChangedToken.IsCancellationRequested)
                    throw;
            }
            settings = null;
        }
    }

    // Helpers

    public TestClock SetTo(Moment now)
    {
        var s = Settings;
        var realNow = Moment.CpuNow;
        var delta = now - s.ToLocalTime(realNow);
        Settings = (s.LocalOffset + delta, s.RealOffset, s.Multiplier);
        return this;
    }

    public TestClock OffsetBy(long offsetInMilliseconds)
        => OffsetBy(TimeSpan.FromMilliseconds(offsetInMilliseconds));

    public TestClock OffsetBy(TimeSpan offset)
    {
        var s = Settings;
        Settings = (offset + s.LocalOffset, s.RealOffset, s.Multiplier);
        return this;
    }

    public TestClock SpeedupBy(double multiplier)
    {
        var s = Settings;
        var realNow = Moment.CpuNow;
        var localNow = s.ToLocalTime(realNow);
        Settings = (localNow.EpochOffset, -realNow.EpochOffset, multiplier * s.Multiplier);
        return this;
    }
}
