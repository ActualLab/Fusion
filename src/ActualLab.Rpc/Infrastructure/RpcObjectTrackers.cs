using ActualLab.Concurrency;
using ActualLab.Internal;
using ActualLab.OS;
using ActualLab.Rpc.Diagnostics;

namespace ActualLab.Rpc.Infrastructure;

/// <summary>
/// Base class for tracking RPC objects (shared or remote) associated with a peer.
/// </summary>
public abstract class RpcObjectTracker
{
    protected RpcLimits Limits { get; private set; } = null!;

    [field: AllowNull, MaybeNull]
    public RpcPeer Peer {
        get;
        protected set {
            if (field is not null)
                throw Errors.AlreadyInitialized(nameof(Peer));

            field = value;
            Limits = field.Hub.Limits;
        }
    }

    public abstract int Count { get; }

    public virtual void Initialize(RpcPeer peer)
        => Peer = peer;
}

/// <summary>
/// Tracks remote <see cref="IRpcObject"/> instances using weak references, with periodic keep-alive signaling.
/// </summary>
public class RpcRemoteObjectTracker : RpcObjectTracker, IEnumerable<IRpcObject>
{
    private readonly ConcurrentDictionary<long, WeakReference<IRpcObject>> _storage
        = new(HardwareInfo.ProcessorCountPo2, 17);

    public override int Count => _storage.Count;

    public IRpcObject? Get(long localId)
        => _storage.TryGetValue(localId, out var weakRef) && weakRef.TryGetTarget(out var target)
            ? target
            : null;

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IEnumerator<IRpcObject> GetEnumerator()
    {
        foreach (var (_, weakRef) in _storage) {
            if (weakRef.TryGetTarget(out var target))
                yield return target;
        }
    }

    public void Register(IRpcObject obj)
    {
        // See ComputedRegistry.Register, it's the same logic here

        obj.RequireKind(RpcObjectKind.Remote);
        var id = obj.Id;
        if (id.IsNone)
            throw new ArgumentOutOfRangeException(nameof(obj));


        var spinWait = new SpinWait();
        var newWeakRef = (WeakReference<IRpcObject>?)null;
        while (true) {
            if (_storage.TryGetValue(id.LocalId, out var weakRef)) {
                weakRef.TryGetTarget(out var target);
                if (ReferenceEquals(obj, target))
                    return; // Already registered

                if (target is not null) {
                    // Another object with the same id.LocalId is registered,
                    // which means we switched to another peer instance (e.g. via LB),
                    // and got an object with the same LocalId as we already have.
                    // The only reasonable thing here is to remove the old one,
                    // which is already unusable at this point.
                    target.Disconnect(); // This call must unregister it
                }

                _storage.TryRemove(id.LocalId, weakRef);
            }
            else {
                newWeakRef ??= new WeakReference<IRpcObject>(obj);
                if (_storage.TryAdd(id.LocalId, newWeakRef))
                    return;
            }

            spinWait.SpinOnce(); // Safe for WASM
        }
    }

    public bool Unregister(IRpcObject obj)
    {
        // See ComputedRegistry.Unregister, it's the same logic here

        obj.RequireKind(RpcObjectKind.Remote);
        var localId = obj.Id.LocalId;
        if (!_storage.TryGetValue(localId, out var weakRef))
            return false; // Already unregistered or never was

        weakRef.TryGetTarget(out var target);
        if (!(ReferenceEquals(target, obj) || ReferenceEquals(target, null)))
            return false; // Points to some other object

        // weakRef.Target is null (is gone, i.e. to be pruned)
        // or pointing to the right object
        return _storage.TryRemove(localId, weakRef);
    }

    public Task Maintain(RpcPeerConnectionState connectionState, CancellationToken cancellationToken)
        => Maintain(connectionState, GetObjectsToReconnect(), cancellationToken);

    internal async Task Maintain(
        RpcPeerConnectionState connectionState,
        ICollection<WeakReference<IRpcObject>> objectsToReconnect,
        CancellationToken cancellationToken)
    {
        try {
            var remotePeerId = connectionState.Handshake!.RemotePeerId;
            foreach (var weakRef in objectsToReconnect)
                if (weakRef.TryGetTarget(out var target)) {
                    // The synchronous part of Reconnect still runs before the first keep-alive
                    if (target.Id.HostId == remotePeerId)
                        _ = Reconnect(target, cancellationToken);
                    else
                        target.Disconnect();
                }

            var hub = Peer.Hub;
            var systemCallSender = hub.SystemCallSender;
            while (true) {
                await Task.Delay(Limits.KeepAlivePeriod, cancellationToken).ConfigureAwait(false);
                try {
                    var localIds = GetAliveLocalIds();
                    systemCallSender.KeepAlive(Peer, localIds);
                }
                catch (Exception e) when (!cancellationToken.IsCancellationRequested) {
                    // The remote side drops the connection after KeepAliveTimeout of silence,
                    // so a single failed send must not end this loop.
                    Peer.Log.LogWarning(e, "'{Route}': failed to send keep-alive", Peer.Route);
                }
            }
        }
        catch {
            // Intended
        }
        foreach (var (_, weakRef) in _storage)
            if (weakRef.TryGetTarget(out var target) && !target.AllowReconnect)
                target.Disconnect();
    }

    public void Disconnect(params long[] localIds)
    {
        foreach (var localId in localIds)
            Get(localId)?.Disconnect();
    }

    public void Abort()
    {
        var objects = _storage.Values
            .Select(h => {
                h.TryGetTarget(out var target);
                return target;
            }).ToList();
        _storage.Clear();
        foreach (var obj in objects)
            obj?.Disconnect();
    }

    // Protected/internal methods

    // Must be called before the first message of a new connection is processed: any object registered after that
    // may belong to this connection, so there is nothing to reconnect
    internal ICollection<WeakReference<IRpcObject>> GetObjectsToReconnect()
        => _storage.Values; // It's a snapshot

    // Private methods

    // Keep-alives must not wait for this: a reconnect that hangs or fails would otherwise
    // leave the peer silent until the remote side drops the connection.
    private async Task Reconnect(IRpcObject target, CancellationToken cancellationToken)
    {
        try {
            await target.Reconnect(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested) {
            Peer.Log.LogWarning(e, "'{Route}': failed to reconnect {Object}, disconnecting it", Peer.Route, target);
            target.Disconnect();
        }
    }

    private long[] GetAliveLocalIds()
    {
        var buffer = ArrayBuffer<long>.Lease(false);
        var purgeBuffer = ArrayBuffer<(long, WeakReference<IRpcObject>)>.Lease(false);
        try {
            foreach (var (id, weakRef) in _storage) {
                if (weakRef.TryGetTarget(out _))
                    buffer.Add(id);
                else
                    purgeBuffer.Add((id, weakRef));
            }

            foreach (var (id, weakRef) in purgeBuffer)
                _storage.TryRemove(id, weakRef);
            return buffer.ToArray();
        }
        finally {
            purgeBuffer.Release();
            buffer.Release();
        }
    }
}

/// <summary>
/// Tracks locally shared <see cref="IRpcSharedObject"/> instances with keep-alive timeout and automatic disposal.
/// </summary>
public sealed class RpcSharedObjectTracker : RpcObjectTracker, IEnumerable<IRpcSharedObject>
{
    private long _lastId;
    private long _lastKeepAliveAt; // Moment
    // Survives reconnects: otherwise a peer reconnecting more often than ObjectReleasePeriod is never checked.
    // Only Maintain uses it, and RpcPeer starts a new Maintain only after the previous one ends.
    private Moment _nextCheckAt;
    private readonly ConcurrentDictionary<long, IRpcSharedObject> _objects = new(HardwareInfo.ProcessorCountPo2, 17);

    public override int Count => _objects.Count;

    public Moment LastKeepAliveAt {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => new(InterlockedExt.VolatileRead(ref _lastKeepAliveAt));
        set => InterlockedExt.ExchangeIfGreater(ref _lastKeepAliveAt, value.EpochOffsetTicks);
    }

    public RpcObjectId NextId()
        => new(Peer.Id, Interlocked.Increment(ref _lastId));

    public IRpcSharedObject? Get(long id)
        => _objects.GetValueOrDefault(id);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IEnumerator<IRpcSharedObject> GetEnumerator()
        // ReSharper disable once NotDisposedResourceIsReturned
        => _objects.Values.GetEnumerator();

    public void Register(IRpcSharedObject obj)
    {
        obj.RequireKind(RpcObjectKind.Local);
        var id = obj.Id;
        if (id.IsNone)
            throw new ArgumentOutOfRangeException(nameof(obj));

        if (!_objects.TryAdd(id.LocalId, obj))
            throw Internal.Errors.RpcObjectIsAlreadyUsed();
    }

    public bool Unregister(IRpcSharedObject obj)
    {
        obj.RequireKind(RpcObjectKind.Local);
        return _objects.TryRemove(obj.Id.LocalId, obj);
    }

    public async Task Maintain(RpcPeerConnectionState connectionState, CancellationToken cancellationToken)
    {
        var connectedAt = Moment.CpuNow;
        var period = Limits.ObjectReleasePeriod;
        LastKeepAliveAt = connectedAt;
        if (_nextCheckAt == default)
            _nextCheckAt = connectedAt + period;
        try {
            while (!cancellationToken.IsCancellationRequested) {
                var delay = _nextCheckAt - Moment.CpuNow;
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                var now = Moment.CpuNow;
                _nextCheckAt = now + period;
                // Right after an outage, our outbound calls still hold the backlog queued during it, and the remote
                // peer hasn't re-acked the streams it reconnects to, so a connection younger than the period counts
                // only what the remote peer controls and releases nothing. A peer that always reconnects within
                // the period thus never gets its stale objects released: ObjectCountLimit bounds them.
                var isMature = now - connectedAt >= period;
                var keepAliveDelay = now - LastKeepAliveAt;
                if (keepAliveDelay > Limits.KeepAliveTimeout) {
                    // Disconnect drops the error, so without this the cut looks like a graceful close in the log
                    Peer.Log.LogWarning(
                        "'{Route}': no keep-alive for {KeepAliveDelay} (limit: {KeepAliveTimeout}), disconnecting",
                        Peer.Route, keepAliveDelay, Limits.KeepAliveTimeout);
                    await Peer
                        .Disconnect(Internal.Errors.KeepAliveTimeout(), cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (GetCountLimitError(isMature) is { } countLimitError) {
                    // Reset first: it's what frees the trackers even if the same client reconnects
                    // (an unchanged peer never hits the RpcPeer.Reset call in OnRun). Reset also aborts
                    // in-flight inbound calls. The Disconnect that follows cancels the reader token,
                    // which ends this loop - the next connection starts a fresh Maintain.
                    await Peer.Reset(countLimitError).ConfigureAwait(false);
                    await Peer.Disconnect(countLimitError, cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (isMature) {
                    var minLastKeepAliveAt = now - Limits.ObjectReleaseTimeout;
                    foreach (var (_, obj) in _objects)
                        if (obj.LastKeepAliveAt < minLastKeepAliveAt && Unregister(obj))
                            TryDispose(obj);
                }
            }
        }
        catch {
            // Intended
        }
        foreach (var (_, obj) in _objects)
            if (!obj.AllowReconnect && Unregister(obj))
                TryDispose(obj);
    }


    public void KeepAlive(long[] localIds)
    {
        LastKeepAliveAt = Moment.CpuNow;
        var buffer = new RefArrayPoolBuffer<long>(ArrayPools.SharedInt64Pool, localIds.Length, mustClear: false);
        try {
            foreach (var id in localIds) {
                if (Get(id) is { } obj)
                    obj.KeepAlive();
                else
                    buffer.Add(id);
            }
            if (buffer.Count > 0)
                Peer.Hub.SystemCallSender.Disconnect(Peer, buffer.ToArray());
        }
        finally {
            buffer.Release();
        }
    }

    public async Task Abort(Exception error)
    {
        var abortedIds = new HashSet<long>();
        for (int cycleIndex = 0;; cycleIndex++) {
            var abortedCountBefore = abortedIds.Count;
            foreach (var obj in this)
                if (abortedIds.Add(obj.Id.LocalId))
                    TryDispose(obj);
            var isDisposeHappened = abortedCountBefore != abortedIds.Count;
            if (!isDisposeHappened || cycleIndex >= Limits.ObjectAbortCycleCount)
                break;

            await Task.Delay(Limits.ObjectAbortCyclePeriod).ConfigureAwait(false);
        }
    }

    // Private methods

    // mustCountOwnItems = false counts only what the remote peer controls: inbound calls and shared objects
    private RpcResourceLimitExceededException? GetCountLimitError(bool mustCountOwnItems)
    {
        var peer = Peer;
        var callCountLimit = Limits.CallCountLimit;
        if (callCountLimit != int.MaxValue) {
            var inboundCallCount = peer.InboundCalls.Count;
            var outboundCallCount = peer.OutboundCalls.Count;
            var callCount = mustCountOwnItems ? (long)inboundCallCount + outboundCallCount : inboundCallCount;
            if (callCount > callCountLimit) {
                RpcInstruments.RegisterResourceLimitBreach("call");
                peer.Log.LogWarning(
                    "'{Route}': call count limit is exceeded, resetting the peer: "
                    + "{InboundCallCount} inbound + {OutboundCallCount} outbound > {CallCountLimit}",
                    peer.Route, inboundCallCount, outboundCallCount, callCountLimit);
                return RpcResourceLimitExceededException.CallCountLimitExceeded(
                    peer.Ref, inboundCallCount, outboundCallCount, callCountLimit);
            }
        }

        var objectCountLimit = Limits.ObjectCountLimit;
        if (objectCountLimit != int.MaxValue) {
            var sharedObjectCount = Count;
            var remoteObjectCount = peer.RemoteObjects.Count;
            var objectCount = mustCountOwnItems ? (long)sharedObjectCount + remoteObjectCount : sharedObjectCount;
            if (objectCount > objectCountLimit) {
                RpcInstruments.RegisterResourceLimitBreach("object");
                peer.Log.LogWarning(
                    "'{Route}': object count limit is exceeded, resetting the peer: "
                    + "{SharedObjectCount} shared + {RemoteObjectCount} remote > {ObjectCountLimit}",
                    peer.Route, sharedObjectCount, remoteObjectCount, objectCountLimit);
                return RpcResourceLimitExceededException.ObjectCountLimitExceeded(
                    peer.Ref, sharedObjectCount, remoteObjectCount, objectCountLimit);
            }
        }
        return null;
    }

    private void TryDispose(IRpcSharedObject obj)
    {
        // A shared object that was never started (e.g. a stream the remote peer never
        // enumerated) has no OnStop to run, so disposal alone won't unregister it.
        Unregister(obj);
        if (obj is IAsyncDisposable ad)
            _ = ad.DisposeAsync();
        else if (obj is IDisposable d)
            d.Dispose();
    }
}
