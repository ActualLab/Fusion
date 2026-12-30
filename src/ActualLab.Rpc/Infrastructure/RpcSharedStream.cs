using ActualLab.Concurrency;
using ActualLab.Interception.Serialization;
using ActualLab.Rpc.Internal;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Rpc.Infrastructure;

#pragma warning disable MA0042

/// <summary>
/// Server-side representation of a shared RPC stream that delivers items to a remote consumer.
/// </summary>
public abstract class RpcSharedStream(RpcStream stream) : WorkerBase, IRpcSharedObject
{
#pragma warning disable CA2201
    // We never throw this error, so it's fine to share its single instance here
    protected static readonly Exception NoMoreItemsTag = new();
#pragma warning restore CA2201

    private long _lastKeepAliveAt = Moment.CpuNow.EpochOffsetTicks;

    protected ILogger Log => field ??= Peer.Hub.Services.LogFor(GetType());

    public RpcObjectId Id { get; } = stream.Id;
    public RpcObjectKind Kind { get; } = stream.Kind;
    public bool AllowReconnect { get; } = stream.AllowReconnect;
    public RpcStream Stream { get; } = stream;
    public RpcPeer Peer { get; } = stream.Peer!;
    public Moment LastKeepAliveAt {
        get => new(InterlockedExt.VolatileRead(ref _lastKeepAliveAt));
        set => InterlockedExt.ExchangeIfGreater(ref _lastKeepAliveAt, value.EpochOffsetTicks);
    }

    Task IRpcObject.Reconnect(CancellationToken cancellationToken)
        => throw ActualLab.Internal.Errors.InternalError(
            $"This method should never be called on {nameof(RpcSharedStream)}.");

    void IRpcObject.Disconnect()
        => throw ActualLab.Internal.Errors.InternalError(
            $"This method should never be called on {nameof(RpcSharedStream)}.");

    public void KeepAlive()
        => LastKeepAliveAt = Moment.CpuNow;

    public abstract void OnAck(long nextIndex, Guid hostId);
}

/// <summary>
/// Typed server-side shared stream that reads from a local source and delivers items to the remote consumer.
/// </summary>
public sealed class RpcSharedStream<T> : RpcSharedStream
{
    private readonly RpcSystemCallSender _systemCallSender;
    private readonly Channel<(long NextIndex, bool MustReset)> _acks = Channel.CreateUnbounded<(long, bool)>(
        new() {
            SingleReader = true,
            SingleWriter = true,
        });
    private readonly Batcher _batcher;
    private readonly int _bufferSize;

    public new RpcStream<T> Stream { get; }

    public RpcSharedStream(RpcStream stream) : base(stream)
    {
        Stream = (RpcStream<T>)stream;
        _systemCallSender = stream.Peer!.Hub.SystemCallSender;
        _batcher = new(this);

        var ackAdvance = Stream.AckAdvance;
        var requested = Stream.BufferSize;
        _bufferSize = requested >= ackAdvance ? requested : ackAdvance;
        if (requested != 0 && requested < ackAdvance)
            // In a constructor the compiler tracks Log's backing field as unassigned,
            // even though its lazy getter can't return null
            Log!.LogWarning(
                "RpcStream BufferSize ({BufferSize}) is below AckAdvance ({AckAdvance}); using AckAdvance as buffer size",
                requested, ackAdvance);
    }

    public override void OnAck(long nextIndex, Guid hostId)
    {
        var mustReset = hostId != default;

        // Host mismatch - client reconnected to a different server instance
        if (mustReset && !Equals(Stream.Id.HostId, hostId)) {
            SendDisconnect();
            return;
        }

        LastKeepAliveAt = Moment.CpuNow;
        lock (Lock) {
            var whenRunning = WhenRunning;
            if (nextIndex == long.MaxValue) { // The client is done w/ this stream
                if (whenRunning is null)
                    Release();
                else
                    _acks.Writer.TryWrite((nextIndex, mustReset));
                return;
            }

            if (whenRunning is null) {
                if (mustReset && nextIndex == 0)
                    this.Start(); // Initial connect - always allowed
                else {
                    SendDisconnect();
                    return;
                }
            }
            else if (whenRunning.IsCompleted) {
                SendDisconnect();
                return;
            }
            else if (mustReset && !AllowReconnect) {
                // Reconnect attempt on non-reconnectable stream - reject
                SendDisconnect();
                return;
            }

            _acks.Writer.TryWrite((nextIndex, mustReset)); // Must always succeed for unbounded channel
        }
    }

    // Protected & private methods

    protected override async Task OnRun(CancellationToken cancellationToken)
    {
        var isRealTime = Stream.IsRealTime;
        var canSkipTo = isRealTime ? Stream.CanSkipTo : null;
        var isFullyBuffered = false;
        var ackReader = _acks.Reader;
        var buffer = new RingBuffer<Result<T>>(_bufferSize + 1);
        var bufferStart = 0L;
        var index = 0L;
        var maxSentIndex = 0L;
        var ackedIndex = 0L;
        var mustReset = false;
        var whenAckReady = ackReader.WaitToReadAsync(cancellationToken).AsTask();
        var enumerator = (IAsyncEnumerator<T>?)null;
        // Its result can be consumed just once, so mustConsumeMove is reset right before that
        var whenMovedNext = default(ValueTask<bool>);
        var whenMovedNextAsTask = (Task<bool>?)null;
        var mustConsumeMove = false;
        try {
            try {
                enumerator = Stream.GetLocalSource().GetAsyncEnumerator(cancellationToken);
                whenMovedNext = SafeMoveNext(enumerator);
                mustConsumeMove = true;
            }
            catch (Exception e) {
                buffer.PushTail(NewErrorItem(e));
                isFullyBuffered = true;
            }

            while (true) {
                nextAck:
                // 1. Await for an acknowledgement & process accumulated acknowledgements
                _batcher.Flush(index);
                maxSentIndex = Math.Max(maxSentIndex, index);
                if (!whenAckReady.IsCompletedSuccessfully) {
                    // Debug.WriteLine($"{Id}: ?ACK");
                    await whenAckReady.ConfigureAwait(false);
                }
                var hasAck = false;
                while (ackReader.TryRead(out var ack)) {
                    hasAck = true;
                    // Debug.WriteLine($"{Id}: +ACK: {ack}");
                    if (ack.NextIndex == long.MaxValue)
                        return; // Client tells us it's done w/ this stream

                    if (ack.NextIndex < 0 || ack.NextIndex > maxSentIndex) {
                        // The client can't acknowledge what we've never sent
                        SendDisconnect();
                        return;
                    }

                    // A reconnect's reset ack may be drained in one batch with regular
                    // consumption acks the client sends right after it, so the flag must
                    // stick for the whole batch - the last ack alone can't represent it
                    mustReset |= ack.MustReset;
                    // Only a reset may move the acknowledged position back
                    if (ack.MustReset || ackedIndex < ack.NextIndex)
                        ackedIndex = ack.NextIndex;
                    if (ack.MustReset || index < ack.NextIndex)
                        index = ack.NextIndex;
                }
                if (!hasAck) {
                    Log.LogWarning("Something is off: couldn't read an acknowledgement");
                    return;
                }

                whenAckReady = ackReader.WaitToReadAsync(cancellationToken).AsTask();
                if (whenAckReady.IsCompletedSuccessfully)
                    goto nextAck;

                // 1.1. Reconnect: clear stale buffer and skip to next CanSkipTo item.
                // mustReset is cleared only when it's found: an ack may interrupt the search,
                // which must go on after it.
                if (isRealTime && mustReset && !isFullyBuffered) {
                    buffer.Clear();
                    bufferStart = index;
                    while (true) {
                        if (whenAckReady.IsCompleted)
                            goto nextAck;

                        if (!whenMovedNext.IsCompleted) {
                            whenMovedNextAsTask ??= whenMovedNext.AsTaskSafely();
                            await Task.WhenAny(whenAckReady, whenMovedNextAsTask).ConfigureAwait(false);
                            continue;
                        }

                        try {
                            mustConsumeMove = false;
                            if (whenMovedNext.Result) {
                                var candidate = enumerator!.Current;
                                whenMovedNext = SafeMoveNext(enumerator);
                                whenMovedNextAsTask = null;
                                mustConsumeMove = true;
                                if (canSkipTo!.Invoke(candidate)) {
                                    buffer.PushTail(candidate);
                                    break;
                                }
                            }
                            else {
                                buffer.PushTail(Result.NewError<T>(NoMoreItemsTag));
                                isFullyBuffered = true;
                                break;
                            }
                        }
                        catch (Exception e) {
                            buffer.PushTail(NewErrorItem(e));
                            isFullyBuffered = true;
                            break;
                        }
                    }
                }
                mustReset = false;

                // 2. Remove what's useless from buffer
                {
                    var bufferShift = (int)(ackedIndex - bufferStart).Clamp(0, buffer.Count);
                    buffer.MoveHead(bufferShift);
                    bufferStart += bufferShift;
                }

                // 3. Recalculate the next range to send
                if (index < bufferStart) {
                    // The requested item is somewhere before the buffer start position
                    SendInvalidPosition(index);
                    goto nextAck;
                }

                var bufferOffset = index - bufferStart;
                if (bufferOffset > buffer.Count) {
                    SendInvalidPosition(index);
                    goto nextAck;
                }

                var bufferIndex = (int)bufferOffset;

                // 3. Send as much as we can
                var maxIndex = GetMaxIndex(ackedIndex, Stream.AckAdvance);
                while (index < maxIndex) {
                    Result<T> item;

                    // 3.1. Buffer as much as we can
                    while (buffer.HasRemainingCapacity && !isFullyBuffered) {
                        if (!whenMovedNext.IsCompleted) {
                            whenMovedNextAsTask ??= whenMovedNext.AsTaskSafely();
                            break;
                        }

                        try {
                            mustConsumeMove = false;
                            if (whenMovedNext.Result) {
                                item = enumerator!.Current;
                                whenMovedNext = SafeMoveNext(enumerator);
                                whenMovedNextAsTask = null;
                                mustConsumeMove = true;
                            }
                            else {
                                item = Result.NewError<T>(NoMoreItemsTag);
                                isFullyBuffered = true;
                            }
                        }
                        catch (Exception e) {
                            item = NewErrorItem(e);
                            isFullyBuffered = true;
                        }
                        buffer.PushTail(item);
                    }

                    if (isRealTime && ackedIndex > 0) {
                        try {
                            CompactBufferedUnsentSuffix(canSkipTo!, ref buffer, bufferIndex);
                        }
                        catch (Exception e) {
                            // The error replaces every unsent item, and the sent ones must stay available for resending
                            while (buffer.Count > bufferIndex)
                                buffer.PullTail();
                            buffer.PushTail(NewErrorItem(e));
                            isFullyBuffered = true;
                        }
                    }

                    // 3.2. Add all buffered items to the batcher
                    while (index < maxIndex && bufferIndex < buffer.Count) {
                        item = buffer[bufferIndex++];
                        _batcher.Add(index++, item);
                        if (item.HasError) {
                            // It's the last item -> all we can do now is to wait for Ack;
                            // Note that Batcher.Add automatically flushes on error.
                            goto nextAck;
                        }
                    }
                    if (isFullyBuffered)
                        goto nextAck;
                    if (whenMovedNextAsTask is null)
                        continue;

                    // 3.3. Flush & wait. An ack may arrive while the source is pending, and it must be
                    // processed right away: the client may need a replay, or tell it's done w/ this stream.
                    _batcher.Flush(index);
                    await Task.WhenAny(whenAckReady, whenMovedNextAsTask).ConfigureAwait(false);
                    if (whenAckReady.IsCompleted)
                        goto nextAck;
                }

                // 4. Ceiling hit: wait for ACK. Real-time streams compact only the
                // already-buffered unsent suffix; they don't pull ahead just to
                // discover a future skip target.
            }
        }
        finally {
            if (enumerator is not null) {
                // The source may ignore the cancellation, so nothing should wait for it from here
                StopTokenSource.CancelAndDisposeSilently();
                Peer.SharedObjects.Unregister(this);
                // An enumerator can't be disposed while its MoveNextAsync is running
                if (mustConsumeMove)
                    await (whenMovedNextAsTask ?? whenMovedNext.AsTask()).SilentAwait(false);
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }
        }

        Result<T> NewErrorItem(Exception error)
            => Result.NewError<T>(error.IsCancellationOf(cancellationToken)
                ? Errors.RpcStreamNotFoundOrDisconnected()
                : error);
    }

    protected override Task OnStop()
    {
        Peer.SharedObjects.Unregister(this);
        return Task.CompletedTask;
    }

    private void SendDisconnect()
    {
        _systemCallSender.Disconnect(Peer, [Id.LocalId]);
        Release();
    }

    private void Release()
    {
        Peer.SharedObjects.Unregister(this); // OnStop isn't called for a stream that never started
        Dispose();
    }

    private void SendInvalidPosition(long index)
        => Send(index, Result.NewError<T>(Errors.RpcStreamInvalidPosition()));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long GetMaxIndex(long nextIndex, int ackAdvance)
        => nextIndex >= long.MaxValue - ackAdvance
            ? long.MaxValue
            : nextIndex + ackAdvance;

    private void Send(long index, Result<T> item)
    {
        // Debug.WriteLine($"{Id}: <- #{index} (ack @ {ackIndex})");
        var (value, error) = item;
        if (error is null) {
            _systemCallSender.Item(Peer, Id.LocalId, index, value);
            return;
        }

        if (ReferenceEquals(item.Error, NoMoreItemsTag))
            error = null;
        _systemCallSender.End(Peer, Id.LocalId, index, error);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ValueTask<bool> SafeMoveNext(IAsyncEnumerator<T> enumerator)
    {
        try {
            return enumerator.MoveNextAsync();
        }
        catch (Exception e) {
            return ValueTaskExt.FromException<bool>(e);
        }
    }

    private static void CompactBufferedUnsentSuffix(
        Func<T, bool> canSkipTo,
        ref RingBuffer<Result<T>> buffer,
        int firstUnsentIndex)
    {
        // Keep items that have already been assigned RPC stream indexes, then
        // collapse the unsent suffix to the latest buffered restart point. The
        // surviving suffix is intentionally sent under fresh RPC stream indexes;
        // item-level timestamps/frame indexes are the caller's responsibility.
        var skipToIndex = -1;
        for (var i = firstUnsentIndex; i < buffer.Count; i++) {
            var (value, error) = buffer[i];
            if (error is null && canSkipTo(value))
                skipToIndex = i;
        }
        if (skipToIndex <= firstUnsentIndex)
            return;

        var items = buffer.ToArray();
        buffer.Clear();
        for (var i = 0; i < firstUnsentIndex; i++)
            buffer.PushTail(items[i]);
        for (var i = skipToIndex; i < items.Length; i++)
            buffer.PushTail(items[i]);
    }

    // Nested types

    /// <summary>
    /// Accumulates stream items and flushes them as batches to reduce per-item overhead.
    /// </summary>
    private sealed class Batcher
    {

        private readonly int _batchSize;
        private readonly bool _isPolymorphic = ArgumentListSerializer.IsPolymorphic(typeof(T));
        private readonly List<T> _items;
        private Type? _itemType;
        private readonly RpcSharedStream<T> _stream;

        public Batcher(RpcSharedStream<T> stream)
        {
            _batchSize = stream.Stream.BatchSize.Clamp(1, RpcStream.MaxBatchSize);
            _stream = stream;
            _items = new List<T>(capacity: Math.Max(1, _batchSize / 4));
        }

        public void Add(long index, Result<T> item)
        {
            var (value, error) = item;
            if (error is not null) {
                Flush(index);
                _stream.Send(index, item);
                return;
            }

            if (_isPolymorphic) {
                if (value is ValueType) {
                    // An array of value types isn't a T[], so such items can't be sent as a batch
                    Flush(index);
                    _stream.Send(index, item);
                    return;
                }

                var itemType = value?.GetType();
                if (_items.Count >= _batchSize || (itemType is not null && itemType != _itemType))
                    Flush(index);
                _itemType ??= itemType;
            }
            else if (_items.Count >= _batchSize)
                Flush(index);

            _items.Add(item);
        }

        public void Flush(long nextIndex)
        {
            var count = _items.Count;
            if (count == 0)
                return;

            if (count == 1) {
                _stream.Send(nextIndex - count, _items[0]);
                _items.Clear();
                _itemType = null;
                return;
            }

            {
                var items = _isPolymorphic
                    ? Unsafe.As<T[]>(Array.CreateInstance(_itemType ?? typeof(T), count))
#if NET5_0_OR_GREATER
                    : GC.AllocateUninitializedArray<T>(count);
#else
                    : new T[count];
#endif
                _items.CopyTo(items);
                _stream._systemCallSender.Batch(
                    _stream.Peer, _stream.Id.LocalId, nextIndex - count, items);
                _items.Clear();
                _itemType = null;
            }
        }
    }
}
