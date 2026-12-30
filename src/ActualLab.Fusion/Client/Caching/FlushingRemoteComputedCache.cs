using ActualLab.Rpc.Caching;

namespace ActualLab.Fusion.Client.Caching;

/// <summary>
/// A <see cref="RemoteComputedCache"/> that batches write operations
/// and flushes them periodically for better performance.
/// </summary>
public abstract class FlushingRemoteComputedCache : RemoteComputedCache
{
    /// <summary>
    /// Configuration options for <see cref="FlushingRemoteComputedCache"/>.
    /// </summary>
    public new record Options(string Version = "") : RemoteComputedCache.Options(Version)
    {
        public static new Options Default { get; set; } = new();

        public TimeSpan FlushDelay { get; init; } = TimeSpan.FromSeconds(0.25);
        public MomentClock? Clock { get; init; }
    }

#if NET9_0_OR_GREATER
    protected readonly Lock Lock = new();
#else
    protected readonly object Lock = new();
#endif
    protected readonly MomentClock Clock;
    protected Dictionary<RpcCacheKey, RpcCacheValue?> FlushQueue = new();
    protected Dictionary<RpcCacheKey, RpcCacheValue?> FlushingQueue = new();
    protected Task? FlushTask;
    protected Task FlushingTask = Task.CompletedTask;
    protected CancellationTokenSource FlushCts = new();
    private long _swapCount;

    public new Options Settings { get; }

    protected FlushingRemoteComputedCache(Options settings, IServiceProvider services, bool initialize = true)
        : base(settings, services, false)
    {
        Settings = settings;
        Clock = settings.Clock ?? services.Clocks().CpuClock;
        if (initialize)
            // ReSharper disable once VirtualMemberCallInConstructor
            WhenInitialized = Initialize(settings.Version);
    }

    public override ValueTask<RpcCacheValue?> Get(RpcCacheKey key, CancellationToken cancellationToken = default)
    {
        lock (Lock) {
            if (FlushQueue.TryGetValue(key, out var value))
                return new ValueTask<RpcCacheValue?>(value);
            if (FlushingQueue.TryGetValue(key, out value))
                return new ValueTask<RpcCacheValue?>(value);
        }
        return Fetch(key, cancellationToken);
    }

    public override void Set(RpcCacheKey key, RpcCacheValue value)
    {
        DefaultLog?.Log(Settings.LogLevel, "[+] {Key} = {Entry}", key, value);
        lock (Lock) {
            FlushQueue[key] = value;
            _ = ScheduleFlush(null, FlushCts.Token);
        }
    }

    public override void Remove(RpcCacheKey key)
    {
        DefaultLog?.Log(Settings.LogLevel, "[-] {Key}", key);
        lock (Lock) {
            FlushQueue[key] = null;
            _ = ScheduleFlush(null, FlushCts.Token);
        }
    }

    public Task Flush()
    {
        lock (Lock) {
            FlushCts.CancelAndDisposeSilently();
            FlushCts = new CancellationTokenSource();
            return ScheduleFlush(TimeSpan.Zero, CancellationToken.None);
        }
    }

    // Protected methods

    protected abstract ValueTask<RpcCacheValue?> Fetch(RpcCacheKey key, CancellationToken cancellationToken);
    protected abstract Task Flush(Dictionary<RpcCacheKey, RpcCacheValue?> flushingQueue);

    protected async Task DelayedFlush(TimeSpan? flushDelay, CancellationToken cancellationToken)
    {
        // An explicit flush doesn't wait: Initialize may be the one that awaits it (via Clear)
        if (flushDelay is null && !WhenInitialized.IsCompleted)
            await WhenInitialized.WaitAsync(cancellationToken).SilentAwait(false);

        var delay = flushDelay ?? Settings.FlushDelay;
        if (delay > TimeSpan.Zero) {
            try {
                await Clock.Delay(delay, cancellationToken).SilentAwait(false);
            }
            catch {
                // Intended
            }
        }

        Task selectedFlushingTask;
#if NET9_0_OR_GREATER
        Lock.Enter();
#else
        Monitor.Enter(Lock);
#endif
        try {
            while (true) {
                var flushingTask = FlushingTask;
                if (flushingTask.IsCompleted)
                    break;

#if NET9_0_OR_GREATER
                Lock.Exit();
#else
                Monitor.Exit(Lock);
#endif
                try {
                    await flushingTask.SilentAwait(false);
                }
                finally {
#if NET9_0_OR_GREATER
                    Lock.Enter();
#else
                    Monitor.Enter(Lock);
#endif
                }
            }
            _swapCount++;
            var flushingQueue = FlushingQueue = FlushQueue;
            selectedFlushingTask = FlushingTask = flushingQueue.Count == 0
                ? Task.CompletedTask
                : Task.Run(() => Flush(flushingQueue), CancellationToken.None);
            FlushQueue = new();
            FlushTask = null;
        }
        finally {
#if NET9_0_OR_GREATER
            Lock.Exit();
#else
            Monitor.Exit(Lock);
#endif
        }
        try {
            await selectedFlushingTask.ConfigureAwait(false);
        }
        finally {
            // The flushed entries are in the store now (or lost, if Flush failed), so Get must stop
            // serving them from FlushingQueue: the store may drop them later, e.g. on Clear.
            // A newer flush may have replaced FlushingQueue already, and then it owns it.
            lock (Lock) {
                if (ReferenceEquals(FlushingTask, selectedFlushingTask) && FlushingQueue.Count != 0)
                    FlushingQueue = new();
            }
        }
    }

    // Private methods

    // Must be called under Lock
    private Task ScheduleFlush(TimeSpan? flushDelay, CancellationToken cancellationToken)
    {
        if (FlushTask is { } flushTask)
            return flushTask;

        var swapCount = _swapCount;
        flushTask = DelayedFlush(flushDelay, cancellationToken);
        // DelayedFlush may complete its swap synchronously (no delay, idle flush), and then it has already
        // reset FlushTask: storing its task there would block every later flush.
        if (_swapCount == swapCount)
            FlushTask = flushTask;
        return flushTask;
    }
}
