using System.Globalization;
using ActualLab.Concurrency;
using ActualLab.Interception;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization.Internal;
using MessagePack;
using Errors = ActualLab.Internal.Errors;

namespace ActualLab.Rpc;

#pragma warning disable MA0055

/// <summary>
/// Abstract base class for RPC-aware streams that can be serialized across peer boundaries.
/// </summary>
[DataContract]
public abstract class RpcStream : IRpcObject
{
    public const int MaxBatchSize = 1024;

#pragma warning disable CA2201
    // We never throw this error, so it's fine to share its single instance here
    protected static readonly Exception NoMoreItemsTag = new();
#pragma warning restore CA2201
    protected static readonly ConcurrentDictionary<object, Unit> ActiveObjects = new();
    protected static readonly UnboundedChannelOptions RemoteChannelOptions = new() {
        SingleReader = true,
        SingleWriter = true,
        AllowSynchronousContinuations = false, // We don't want sync handlers to "clog" the call processing loop
    };

    [DataMember(Order = 0)]
    public int AckPeriod {
        get;
        init => field = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(AckPeriod), "Ack period must be positive.");
    } = 30;
    [DataMember(Order = 1), Key("AckAdvance")]
    public int AckAdvance {
        get;
        init => field = value is > 0 and < int.MaxValue
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(AckAdvance), "Ack advance must be positive and below Int32.MaxValue.");
    } = 61;
    [DataMember(Order = 3)]
    public bool AllowReconnect { get; init; } = true;
    [DataMember(Order = 4)]
    public bool IsRealTime { get; init; }
    // See BufferSize and BatchSize below as well

    // Non-serialized members
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public RpcObjectId Id { get; protected set; }
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public RpcPeer? Peer { get; protected set; }
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public abstract Type ItemType { get; }
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public abstract RpcObjectKind Kind { get; }

    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public int BufferSize {
        get;
        init => field = value is >= 0 and < int.MaxValue
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(BufferSize), "Buffer size must be non-negative and below Int32.MaxValue.");
    }
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public int BatchSize { get; init => field = value.Clamp(1, MaxBatchSize); } = 64;

    public static RpcStream<T> New<T>(IAsyncEnumerable<T> outgoingSource, bool allowReconnect = true)
        => new(outgoingSource) { AllowReconnect = allowReconnect };
    public static RpcStream<T> New<T>(IEnumerable<T> outgoingSource, bool allowReconnect = true)
#if NET10_0_OR_GREATER
        => new(outgoingSource.ToAsyncEnumerable()) { AllowReconnect = allowReconnect };
#else
        => new(ToAsyncEnumerable(outgoingSource ?? throw new ArgumentNullException(nameof(outgoingSource)))) {
            AllowReconnect = allowReconnect,
        };
#endif

    public override string ToString()
        => $"{GetType().GetName()}({Id} @ {Peer?.Route}, {Kind})";

    public abstract void Disconnect();

    Task IRpcObject.Reconnect(CancellationToken cancellationToken)
        => Reconnect(cancellationToken);

    // Protected methods

    protected internal abstract ArgumentList CreateStreamItemArguments();
    protected internal abstract ArgumentList CreateStreamBatchArguments();
    protected internal abstract void OnItem(long index, object? item);
    protected internal abstract void OnBatch(long index, object? items);
    protected internal abstract void OnEnd(long index, Exception? error);
    protected internal abstract void OnItemDeserializationError(Exception error);
    protected abstract Task Reconnect(CancellationToken cancellationToken);

#if !NET10_0_OR_GREATER
    // Private methods

#pragma warning disable CS1998
    private static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(
        IEnumerable<T> source,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var item in source) {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }
    }
#pragma warning restore CS1998
#endif
}

/// <summary>
/// Typed RPC stream that supports serialization, remote enumeration, and batched delivery of items.
/// </summary>
// Its MessagePack formatter is RpcStreamMessagePackFormatter, see RpcModuleInitializer
[DataContract]
[JsonConverter(typeof(RpcStreamJsonConverter))]
public sealed partial class RpcStream<T> : RpcStream, IAsyncEnumerable<T>
{
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private readonly IAsyncEnumerable<T>? _localSource;
    private Channel<ItemOrBatch>? _remoteChannel;
    private long _nextIndex;
    private long _consumedIndex;
    private int _effectiveAckPeriod;
    // Written under _lock, but the enumerator reads it off-lock
    private int _isResetPending;
    private bool _isRegistered;
    private bool _isDisconnected;

    [DataMember(Order = 2)]
    public RpcObjectId SerializedId {
        get {
            // This member must never be accessed directly - its only purpose is to be called on serialization
            this.RequireKind(RpcObjectKind.Local);
            lock (_lock) {
                if (!Id.IsNone) // Already registered
                    return Id;

                var peer = Peer
                    ?? RpcOutboundContext.Current?.Peer
                    ?? RpcInboundContext.GetCurrent().Peer
                    ?? throw Errors.InternalError($"Cannot serialize {GetType().GetName()}: no RPC context available.");
                // Must go before any change, otherwise the next attempt would return Id of a stream nobody shares
                RequireValidAckSettings(peer);
                Peer = peer;
                var sharedObjects = Peer.SharedObjects;
                Id = sharedObjects.NextId(); // NOTE: Id changes on serialization!
                var sharedStream = new RpcSharedStream<T>(this);
                sharedObjects.Register(sharedStream);
                return Id;
            }
        }
        set {
            this.RequireKind(RpcObjectKind.Remote);
            lock (_lock) {
                if (!Id.IsNone) {
                    if (Id == value)
                        return;
                    throw Errors.AlreadyInitialized(nameof(SerializedId));
                }

                Id = value;
                Peer = RpcInboundContext.GetCurrent().Peer;
            }
        }
    }

    [JsonIgnore, IgnoreMember]
    public override Type ItemType => typeof(T);
    [JsonIgnore, IgnoreMember]
    public override RpcObjectKind Kind => _localSource is not null ? RpcObjectKind.Local : RpcObjectKind.Remote;

    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public Func<T, bool> CanSkipTo { get; init; } = _ => true;

    [JsonConstructor, SerializationConstructor]
    public RpcStream() { }

    public RpcStream(IAsyncEnumerable<T> localSource)
        => _localSource = localSource;

    public override void Disconnect()
    {
        lock (_lock) {
            if (_isDisconnected)
                return;

            _isDisconnected = true;
            CloseFromLock(Internal.Errors.RpcStreamNotFoundOrDisconnected());
        }
    }

    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        if (_localSource is not null)
            return _localSource.GetAsyncEnumerator(cancellationToken);

        lock (_lock) {
            if (_remoteChannel is not null)
                throw Internal.Errors.RemoteRpcStreamCanBeEnumeratedJustOnce();
            if (Peer is null)
                throw Errors.InternalError("RpcStream.Peer is null.");

            _remoteChannel = Channel.CreateUnbounded<ItemOrBatch>(RemoteChannelOptions);
            // AckPeriod is chosen by the sender, and it's a part of the ack window, so it must be limited too.
            // More frequent acks are always fine, and a sender can't go past AckAdvance items without one.
            var limits = Peer.Hub.Limits;
            var maxAckAdvance = limits.MaxAckAdvance;
            _effectiveAckPeriod = Math.Min(AckPeriod, Math.Min(AckAdvance, limits.MaxAckPeriod));
            if (_isDisconnected || _nextIndex == long.MaxValue) // Disconnected or marked as missing
                _remoteChannel.Writer.TryComplete(Internal.Errors.RpcStreamNotFoundOrDisconnected());
            else if (AckAdvance > maxAckAdvance)
                FailFromLock(Internal.Errors.RpcStreamAckAdvanceTooLarge(AckAdvance, maxAckAdvance));
            else {
                try {
                    _isRegistered = true;
                    Peer.RemoteObjects.Register(this);
                    SendResetFromLock(0);
                }
                catch (Exception e) {
                    _isRegistered = false;
                    _remoteChannel.Writer.TryComplete(e);
                    throw;
                }
            }
            return new RemoteChannelEnumerator(this, cancellationToken);
        }
    }

    public static string SerializeToString(RpcStream<T>? stream)
    {
        if (stream is null)
            return "";

        using var formatter = ListFormat.CommaSeparated.CreateFormatter();
        var id = stream.SerializedId;
        formatter.Append(id.HostId.ToString());
        formatter.Append(id.LocalId.ToString(CultureInfo.InvariantCulture));
        formatter.Append(stream.AckPeriod.ToString(CultureInfo.InvariantCulture));
        formatter.Append(stream.AckAdvance.ToString(CultureInfo.InvariantCulture));
        formatter.Append(stream.AllowReconnect ? "1" : "0");
        formatter.Append(stream.IsRealTime ? "1" : "0");
        formatter.AppendEnd();
        return formatter.Output;
    }

    public static RpcStream<T>? DeserializeFromString(string? source)
    {
        if (source.IsNullOrEmpty())
            return null;

        using var parser = ListFormat.CommaSeparated.CreateParser(source);
        parser.ParseNext();
        var hostId = Guid.Parse(parser.Item);
        parser.ParseNext();
        var localId = long.Parse(parser.Item, CultureInfo.InvariantCulture);
        var id = new RpcObjectId(hostId, localId);
        parser.ParseNext();
        var ackPeriod = int.Parse(parser.Item, CultureInfo.InvariantCulture);
        parser.ParseNext();
        var ackAdvance = int.Parse(parser.Item, CultureInfo.InvariantCulture);
        var allowReconnect = !parser.TryParseNext() || !parser.Item.Equals("0", StringComparison.Ordinal);
        var isRealTime = parser.TryParseNext() && parser.Item.Equals("1", StringComparison.Ordinal);
        return new RpcStream<T>() {
            AckPeriod = ackPeriod,
            AckAdvance = ackAdvance,
            SerializedId = id,
            AllowReconnect = allowReconnect,
            IsRealTime = isRealTime,
        };
    }

    // Protected methods

    internal IAsyncEnumerable<T> GetLocalSource()
    {
        this.RequireKind(RpcObjectKind.Local);
        return _localSource!;
    }

    protected internal override ArgumentList CreateStreamItemArguments()
        => ArgumentList.New<long, T>(0L, default!);

    protected internal override ArgumentList CreateStreamBatchArguments()
        => ArgumentList.New<long, T[]>(0L, default!);

    protected internal override void OnItem(long index, object? item)
    {
        lock (_lock) {
            if (_remoteChannel is null)
                return;
            if (index < _nextIndex) {
                OnDuplicateFromLock(index);
                return;
            }
            if (index > _nextIndex) {
                RequestResetFromLock();
                return;
            }

            if (IsBeyondAckWindow(index + 1)) {
                FailFromLock(Internal.Errors.RpcStreamAckWindowExceeded(
                    index + 1, InterlockedExt.VolatileRead(ref _consumedIndex), AckAdvance));
                return;
            }

            // Debug.WriteLine($"{Id}: +#{index} (ack @ {ackIndex})");
            _remoteChannel.Writer.TryWrite(new ItemOrBatch((T)item!)); // Must always succeed for unbounded channel
            _nextIndex++;
        }
    }

    protected internal override void OnBatch(long index, object? items)
    {
        lock (_lock) {
            if (_remoteChannel is null)
                return;
            if (index < _nextIndex) {
                OnDuplicateFromLock(index);
                return;
            }
            if (index > _nextIndex) {
                RequestResetFromLock();
                return;
            }

            var typedItems = (T[])items!;
            if (typedItems.Length > MaxBatchSize) {
                FailFromLock(Internal.Errors.RpcStreamBatchTooLarge(typedItems.Length));
                return;
            }
            if (IsBeyondAckWindow(index + typedItems.Length)) {
                FailFromLock(Internal.Errors.RpcStreamAckWindowExceeded(
                    index + typedItems.Length, InterlockedExt.VolatileRead(ref _consumedIndex), AckAdvance));
                return;
            }

            if (typedItems.Length != 0) {
                // Must always succeed for unbounded channel
                _remoteChannel.Writer.TryWrite(new ItemOrBatch(typedItems));
                _nextIndex += typedItems.Length;
            }
        }
    }

    protected internal override void OnEnd(long index, Exception? error)
    {
        lock (_lock) {
            if (_remoteChannel is null)
                return;
            if (index < _nextIndex) {
                OnDuplicateFromLock(index);
                return;
            }
            if (index > _nextIndex) {
                RequestResetFromLock();
                return;
            }

            // Debug.WriteLine($"{Id}: +{index} (ended!)");
            CloseFromLock(error);
        }
    }

    protected internal override void OnItemDeserializationError(Exception error)
    {
        // The item's index can't be read, and asking for a resend would only repeat the failure
        lock (_lock) {
            if (_remoteChannel is not null)
                CloseFromLock(error);
        }
    }

    protected override Task Reconnect(CancellationToken cancellationToken)
    {
        lock (_lock) {
            if (_remoteChannel is not null && !_isDisconnected) {
                if (AllowReconnect)
                    RequestResetFromLock();
                else {
                    // Same order constraint as in Disconnect(): close (and thus
                    // send $sys.AckEnd) BEFORE flipping _isDisconnected.
                    CloseFromLock(Internal.Errors.RpcStreamNotFoundOrDisconnected());
                    _isDisconnected = true;
                }
            }
        }
        return Task.CompletedTask;
    }

    // Private methods

    private void RequireValidAckSettings(RpcPeer peer)
    {
        var limits = peer.Hub.Limits;
        if (AckAdvance > limits.MaxAckAdvance)
            throw Internal.Errors.RpcStreamAckAdvanceTooLarge(AckAdvance, limits.MaxAckAdvance);
        if (AckPeriod > limits.MaxAckPeriod)
            throw Internal.Errors.RpcStreamAckPeriodTooLarge(AckPeriod, limits.MaxAckPeriod);
        if (AckPeriod > AckAdvance)
            throw Internal.Errors.RpcStreamAckPeriodExceedsAckAdvance(AckPeriod, AckAdvance);
    }

    private void Close(Exception? error)
    {
        lock (_lock)
            CloseFromLock(error);
    }

    private void CloseFromLock(Exception? error)
    {
        Volatile.Write(ref _isResetPending, 0);
        if (_remoteChannel is not null) {
            if (_nextIndex != long.MaxValue)
                SendCloseFromLock();
            _remoteChannel.Writer.TryComplete(error);
        }
        if (_isRegistered) {
            _isRegistered = false;
            Peer?.RemoteObjects.Unregister(this);
        }
    }

    private void SendCloseFromLock()
    {
        _nextIndex = long.MaxValue;
        // No _isDisconnected check here - we try to send close no matter what
        Peer!.Hub.SystemCallSender.AckEnd(Peer, Id.LocalId, Id.HostId);
    }

    private void OnItemConsumed(long consumedIndex)
    {
        // The ack window is credited by consumption only. Crediting it from any sender-supplied
        // index - a reset (which re-bases to what we've received) or a duplicate - would let a
        // flooding peer ratchet up its own limit by forcing gaps.
        InterlockedExt.ExchangeIfGreater(ref _consumedIndex, consumedIndex);
        if (Volatile.Read(ref _isResetPending) != 0 && TrySendPendingReset())
            return; // The reset acknowledges a later position than consumedIndex

        MaybeSendAckFromLock(consumedIndex);
    }

    // Acknowledges only what's consumed: a received position would extend the sender's window
    private void OnDuplicateFromLock(long index)
        => MaybeSendAckFromLock(Math.Min(index, InterlockedExt.VolatileRead(ref _consumedIndex)));

    private void MaybeSendAckFromLock(long index)
    {
        if (index % _effectiveAckPeriod == 0 && index > 0)
            SendAckFromLock(index);
    }

    // A reset lets the sender run AckAdvance items past _nextIndex no matter how many items are still unread.
    // So if there are too many of them, e.g. after a few reconnects in a row, the reset waits for the consumer.
    private void RequestResetFromLock()
    {
        if (!CanSendResetFromLock()) {
            // The full fence pairs with the one in OnItemConsumed: either we see the consumer's progress,
            // or the consumer sees the flag
            Interlocked.Exchange(ref _isResetPending, 1);
            if (!CanSendResetFromLock())
                return;
        }

        SendResetFromLock(_nextIndex);
    }

    private bool TrySendPendingReset()
    {
        lock (_lock) {
            if (_isResetPending == 0 || !CanSendResetFromLock())
                return false;

            SendResetFromLock(_nextIndex);
            return true;
        }
    }

    private bool CanSendResetFromLock()
        => _nextIndex == long.MaxValue
            || _nextIndex - InterlockedExt.VolatileRead(ref _consumedIndex) <= AckAdvance;

    private void SendResetFromLock(long index)
    {
        Volatile.Write(ref _isResetPending, 0);
        SendAckFromLock(index, mustReset: true);
    }

    private void SendAckFromLock(long index, bool mustReset = false)
    {
        // Debug.WriteLine($"{Id}: <- ACK: ({index}, {mustReset})");
        if (_isDisconnected)
            return;

        if (index != long.MaxValue)
            Peer!.Hub.SystemCallSender.Ack(Peer, Id.LocalId, index, mustReset ? Id.HostId : default);
        else
            Peer!.Hub.SystemCallSender.AckEnd(Peer, Id.LocalId, mustReset ? Id.HostId : default);
    }

    private void FailFromLock(Exception error)
    {
        RpcInstruments.RegisterResourceLimitBreach("stream");
        CloseFromLock(error);
    }

    private bool IsBeyondAckWindow(long nextIndex)
    {
        // A conforming sender runs at most AckAdvance past the index we last acknowledged, and a
        // reset re-bases it to what we've already received - hence twice AckAdvance. The ack period
        // covers the lag of _consumedIndex behind actual consumption: it's written off-lock by
        // the enumerator, and acks themselves only go out once per AckPeriod items.
        var window = (2L * AckAdvance) + _effectiveAckPeriod;
        var consumedIndex = InterlockedExt.VolatileRead(ref _consumedIndex);
        return consumedIndex < long.MaxValue - window && nextIndex > consumedIndex + window;
    }

    // Nested types

    /// <summary>
    /// A remote stream's channel entry: either a single item or a non-empty batch of items,
    /// so that a batch takes one channel write and a single item needs no array.
    /// </summary>
    [StructLayout(LayoutKind.Auto)]
    private readonly struct ItemOrBatch
    {
        public readonly T Item;
        public readonly T[]? Batch;

        public ItemOrBatch(T item)
            => Item = item;

        public ItemOrBatch(T[] batch)
        {
            Item = default!;
            Batch = batch;
        }
    }

    /// <summary>
    /// Enumerates items from a remote <see cref="RpcStream{T}"/>, sending acknowledgements as items are consumed.
    /// </summary>
    private sealed class RemoteChannelEnumerator : IAsyncEnumerator<T>
    {
        private readonly ChannelReader<ItemOrBatch> _reader;
        private T[] _batch = [];
        private int _batchIndex;
        private long _nextIndex;
        private Result<T> _current;
        private readonly RpcStream<T> _stream;
        private readonly RpcRoute _route;
        private readonly CancellationTokenRegistration _routeChangedRegistration;
        private readonly CancellationToken _cancellationToken;

        public RemoteChannelEnumerator(RpcStream<T> stream, CancellationToken cancellationToken)
        {
            _stream = stream;
            _cancellationToken = cancellationToken;
            _reader = stream._remoteChannel!.Reader;
            // A stream is pinned to the peer it came from, so once the peer's route changes,
            // the stream fails instead of following the reroute. The registration only wakes up
            // a reader waiting for the next item: MoveNextAsync checks the route for every item it returns,
            // so a stream that ended before the route changed still ends normally.
            _route = stream.Peer!.Route;
            if (!_route.IsStatic) {
                using var _ = ExecutionContextExt.TrySuppressFlow();
                _routeChangedRegistration = _route.ChangedToken.Register(
                    static state => ((ChannelWriter<ItemOrBatch>)state!).TryComplete(Internal.Errors.RpcStreamPeerRerouted()),
                    stream._remoteChannel.Writer);
            }
            ActiveObjects.TryAdd(this, default);
        }

        public T Current {
            get {
                if (_nextIndex == 0)
                    throw new InvalidOperationException($"{nameof(CompleteMoveNextAsync)} should be called first.");
                if (_current.HasError)
                    throw new InvalidOperationException($"Last {nameof(CompleteMoveNextAsync)} returned false or failed.");

                return _current.ValueOrDefault!;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!ActiveObjects.TryRemove(this, out _))
                return default;

            _routeChangedRegistration.Dispose();
            _stream.Close(Errors.AlreadyDisposed(GetType()));
            return default;
        }

        public ValueTask<bool> MoveNextAsync()
        {
            // This method shouldn't throw no matter what,
            // but should return a faulted ValueTask<bool>
            // when the stream terminates with an error.

            if (_current.Error is { } error)
                return GetMoveNextValueTask(error);

            var batch = _batch;
            var batchIndex = _batchIndex;
            if ((uint)batchIndex < (uint)batch.Length) {
                if (_route.IsChanged) {
                    _current = Result.NewError<T>(Internal.Errors.RpcStreamPeerRerouted());
                    return GetMoveNextValueTask(_current.Error);
                }

                _current = batch[batchIndex];
                _batchIndex = batchIndex + 1;
                _stream.OnItemConsumed(_nextIndex++);
                return ValueTaskExt.TrueTask;
            }

            _batch = []; // Releases the consumed batch
            try {
                if (!_reader.TryRead(out var entry))
                    return CompleteMoveNextAsync(); // Never throws directly (i.e. only via ValueTask.Result)
                if (_route.IsChanged)
                    throw Internal.Errors.RpcStreamPeerRerouted();

                SetCurrent(entry);
            }
            catch (Exception e) {
                _current = Result.NewError<T>(e);
            }

            _stream.OnItemConsumed(_nextIndex++);
            return GetMoveNextValueTask(_current.Error);
        }

        // Private methods

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetCurrent(ItemOrBatch entry)
        {
            if (entry.Batch is not { } batch) {
                _current = entry.Item;
                return;
            }

            _batch = batch;
            _batchIndex = 1;
            _current = batch[0];
        }

        private static ValueTask<bool> GetMoveNextValueTask(Exception? error)
            => error is null
                ? ValueTaskExt.TrueTask
                : ReferenceEquals(error, NoMoreItemsTag)
                    ? default
                    : ValueTaskExt.FromException<bool>(error);

        private async ValueTask<bool> CompleteMoveNextAsync()
        {
            try {
                _stream.OnItemConsumed(_nextIndex);

                if (!await _reader.WaitToReadAsync(_cancellationToken).ConfigureAwait(false)) {
                    _current = Result.NewError<T>(NoMoreItemsTag);
                    _nextIndex++;
                    return false;
                }

                if (_route.IsChanged)
                    throw Internal.Errors.RpcStreamPeerRerouted();
                if (!_reader.TryRead(out var entry))
                    throw Errors.InternalError("Couldn't read after successful WaitToReadAsync call.");

                SetCurrent(entry);
                _nextIndex++;
                return true;
            }
            catch (Exception e) {
                // The peer of a changed route gets disposed, so the disconnect error may arrive first.
                // The caller's own cancellation is still reported as is.
                var isCancelledByCaller = e is OperationCanceledException && _cancellationToken.IsCancellationRequested;
                if (_route.IsChanged && e is not RpcRerouteException && !isCancelledByCaller) {
                    var rerouteError = Internal.Errors.RpcStreamPeerRerouted();
                    _current = Result.NewError<T>(rerouteError);
                    _nextIndex++;
                    throw rerouteError;
                }

                _current = Result.NewError<T>(e);
                _nextIndex++;
                throw;
            }
        }
    }
}
