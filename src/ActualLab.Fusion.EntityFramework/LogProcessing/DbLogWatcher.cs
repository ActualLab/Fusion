using ActualLab.Fusion.EntityFramework.Operations;
using Microsoft.EntityFrameworkCore;

namespace ActualLab.Fusion.EntityFramework.LogProcessing;

/// <summary>
/// Abstract base for <see cref="IDbLogWatcher{TDbContext, TDbEntry}"/> implementations
/// that manage per-shard watchers to detect log changes.
/// </summary>
public abstract class DbLogWatcher<TDbContext, TDbEntry>(IServiceProvider services)
    : DbWorkerBase<TDbContext>(services), IDbLogWatcher<TDbContext, TDbEntry>
    where TDbContext : DbContext
{
    protected ConcurrentDictionary<string, LazySlim<string, DbLogWatcher<TDbContext, TDbEntry>, DbShardWatcher>>
        ShardWatchers { get; set; } = new(StringComparer.Ordinal);

    public virtual Task NotifyChanged(string shard, CancellationToken cancellationToken = default)
    {
        if (StopToken.IsCancellationRequested)
            return Task.CompletedTask;

        var shardWatcher = GetShardWatcher(shard);
        if (StopToken.IsCancellationRequested)
            return Task.CompletedTask; // The shard watcher is disposed or about to be

        // Wake this host's own readers directly - provider-specific NotifyChanged notifies
        // other hosts but filters out the publisher's own message, so without this a locally
        // produced log entry would wait up to the reader's CheckPeriod to be picked up here.
        shardWatcher.MarkChanged();
        return shardWatcher.NotifyChanged(cancellationToken);
    }

    public virtual Task WhenChanged(string shard, CancellationToken cancellationToken = default)
    {
        StopToken.ThrowIfCancellationRequested();
        var whenChanged = GetShardWatcher(shard).WhenChanged;
        StopToken.ThrowIfCancellationRequested(); // A disposed shard watcher never signals
        return whenChanged.WaitAsync(cancellationToken);
    }

    // Protected methods

    protected abstract DbShardWatcher CreateShardWatcher(string shard);

    // Returns a disposed shard watcher when this watcher is stopped
    protected DbShardWatcher GetShardWatcher(string shard)
    {
        var shardWatcher = ShardWatchers.GetOrAdd(shard,
            static (shard1, self) => self.CreateShardWatcher(shard1),
            this);
        // DisposeShardWatchers runs after StopToken's cancellation, so it either sees
        // this shard watcher, or we see the cancelled token here
        if (StopToken.IsCancellationRequested)
            shardWatcher.Dispose();
        return shardWatcher;
    }

    protected override Task OnRun(CancellationToken cancellationToken)
        => TaskExt.NeverEnding(cancellationToken);

    protected override Task OnStop()
        => DisposeShardWatchers();

    // OnStop runs only if Run was called, and nothing calls it for log watchers
    protected override async Task DisposeAsyncCore()
    {
        await base.DisposeAsyncCore().ConfigureAwait(false);
        await DisposeShardWatchers().ConfigureAwait(false);
    }

    // Private methods

    private Task DisposeShardWatchers()
        => ShardWatchers.Values
            .Where(v => v.HasValue) // GetShardWatcher disposes the ones that are still being created
            .Select(v => v.Value.DisposeAsync().AsTask())
            .Collect(CancellationToken.None);
}
