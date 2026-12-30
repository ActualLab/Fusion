using ActualLab.OS;

namespace ActualLab.Rpc;

/// <summary>
/// Limits the number of disconnected server peers an <see cref="RpcHub"/> keeps for reconnection.
/// Short-living and long-living peers have separate LRU lists, so a flood of new clients
/// can't evict the peers of clients that were connected for a while.
/// </summary>
public class RpcServerPeerPool(RpcServerPeerPool.Options settings)
{
    /// <summary>
    /// Configuration options for <see cref="RpcServerPeerPool"/>.
    /// </summary>
    public record Options
    {
        public static Options Default { get; set; } = new();

        public int ShortLivingCapacity { get; init; } = 500 * Math.Min(16, HardwareInfo.ProcessorCount);
        public int LongLivingCapacity { get; init; } = 1000 * Math.Min(16, HardwareInfo.ProcessorCount);
        // A peer is long-living once its total connected time reaches this value
        public TimeSpan MinLongLivingConnectedTime { get; init; } = TimeSpan.FromMinutes(1);
    }

    private readonly LinkedList<Entry> _shortLiving = new(); // Always accessed under lock (_lock)
    private readonly LinkedList<Entry> _longLiving = new(); // Always accessed under lock (_lock)
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif

    public Options Settings { get; } = settings;

    public int ShortLivingCount {
        get {
            lock (_lock)
                return _shortLiving.Count;
        }
    }

    public int LongLivingCount {
        get {
            lock (_lock)
                return _longLiving.Count;
        }
    }

    public virtual bool MustPool(RpcServerPeer peer)
        => peer.ConnectionKind == RpcPeerConnectionKind.Remote && !peer.Ref.IsBackend;

    public virtual bool IsLongLiving(RpcServerPeer peer)
        => peer.TotalConnectedTime >= Settings.MinLongLivingConnectedTime;

    // Must not be called under peer's Lock. The eviction cancels evictionSource;
    // the caller must dispose the entry once the peer is connected or gone.
    public IDisposable? Add(RpcServerPeer peer, CancellationTokenSource evictionSource)
    {
        if (!MustPool(peer))
            return null;

        var isLongLiving = IsLongLiving(peer);
        var list = isLongLiving ? _longLiving : _shortLiving;
        var capacity = isLongLiving ? Settings.LongLivingCapacity : Settings.ShortLivingCapacity;
        var entry = new Entry(this, evictionSource);
        Entry? evictedEntry = null;
        lock (_lock) {
            list.AddLast(entry.Node);
            if (list.Count > capacity) {
                evictedEntry = list.First!.Value;
                list.RemoveFirst();
            }
        }
        // The cancellation may synchronously run the evicted peer's code
        if (evictedEntry is not null)
            _ = Task.Run(evictedEntry.EvictionSource.CancelSilently, CancellationToken.None);
        return entry;
    }

    // Private methods

    private void Remove(Entry entry)
    {
        lock (_lock)
            entry.Node.List?.Remove(entry.Node);
    }

    // Nested types

    private sealed class Entry : IDisposable
    {
        private readonly RpcServerPeerPool _pool;

        public CancellationTokenSource EvictionSource { get; }
        public LinkedListNode<Entry> Node { get; }

        public Entry(RpcServerPeerPool pool, CancellationTokenSource evictionSource)
        {
            _pool = pool;
            EvictionSource = evictionSource;
            Node = new LinkedListNode<Entry>(this);
        }

        public void Dispose()
            => _pool.Remove(this);
    }
}
