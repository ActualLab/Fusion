using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Internal;

namespace ActualLab.Rpc;

/// <summary>
/// Represents the server side of an RPC peer connection, waiting for incoming connections.
/// </summary>
public class RpcServerPeer(RpcHub hub, RpcRoute route, VersionSet? versions = null)
    : RpcPeer(hub, route, versions)
{
    private AsyncState<RpcConnection?> _nextConnection = new(null); // Always accessed under Lock
    private RpcConnection? _dequeuedConnection; // The last one GetConnection returned, always accessed under Lock
    private bool _isGone; // Set by OnRun under Lock, never reset
    private CpuTimestamp? _connectedAt; // Used only by OnRun
    private bool _hasEverConnected;
    private long _totalConnectedTicks;
    private long _lastSeenReconnectCounter;

    // Minted here, so it exists before any handshake and is stable for the peer's whole lifetime.
    // ReconnectSecret and _lastSeenReconnectCounter are both instance state with no reset path, which
    // is what makes "the counter never resets while the paired secret survives" true by construction.
    public string ReconnectSecret { get; } = RpcReconnectProof.NewSecret();
    // True once any handshake is completed
    public bool HasEverConnected => Volatile.Read(ref _hasEverConnected);
    // The total over all connections of this peer, i.e. of its clientId. Excludes the current connection.
    public TimeSpan TotalConnectedTime => TimeSpan.FromTicks(Interlocked.Read(ref _totalConnectedTicks));
    public long LastSeenReconnectCounter => Interlocked.Read(ref _lastSeenReconnectCounter);

    public async Task SetNextConnection(RpcConnection connection, CancellationToken cancellationToken = default)
    {
        RpcConnection? oldQueuedConnection = null;
        bool isStopped;
        lock (Lock) {
            if (_nextConnection.Value == connection)
                return; // We already set the next connection to the specified one

            isStopped = IsStoppedFromLock();
            if (!isStopped) {
                oldQueuedConnection = _nextConnection.Value;
                _nextConnection = _nextConnection.SetNext(connection);
            }
        }
        if (isStopped) {
            // Nothing is ever going to read from this connection
            _ = connection.DisposeAsync();
            throw new ChannelClosedException();
        }

        // Dispose any previously-queued connection we just overwrote (it would otherwise
        // leak its WebSocket — its Invoke caller is parked on transport.WhenClosed).
        if (oldQueuedConnection is not null && !ReferenceEquals(oldQueuedConnection, connection))
            _ = oldQueuedConnection.DisposeAsync();

        // Disconnect any IN-FLIGHT connection that isn't ours. We can't pin an
        // expectedState (the previous connection's handshake may complete in the gap
        // between the lock release above and Disconnect's lock acquisition; that path
        // would leave our connection queued behind a now-Connected old one). Instead
        // re-check under Disconnect's own lock. Only the connection that is still the
        // queued winner may cancel stale in-flight work; if a newer accept overwrote
        // ours, that newer SetNextConnection call owns the teardown.
        while (true) {
            CancellationTokenSource? oldReaderTokenSource;
            Task whenDisconnected;
            lock (Lock) {
                if (IsStoppedFromLock())
                    throw new ChannelClosedException(); // Our connection is already disposed or about to be

                var queued = _nextConnection.Value;
                var connectionState = ConnectionState;
                var inFlight = connectionState.Value.Connection;
                if (ReferenceEquals(inFlight, connection))
                    return; // OnRun picked up ours

                // An empty queue means OnRun picked up either ours or the one that replaced it
                var ownConnection = inFlight is null ? queued ?? _dequeuedConnection : queued;
                if (inFlight is null && ReferenceEquals(ownConnection, connection))
                    return; // Nothing to disconnect

                if (!ReferenceEquals(ownConnection, connection)) {
                    // Ours was superseded by a newer accept. Returning success here would be wrong:
                    // local/test clients treat SetNextConnection success as "the server side is
                    // accepted" and start handshaking on a connection the server will never consume.
                    // Report it as closed so the client connect attempt retries instead.
                    throw new ChannelClosedException();
                }

                oldReaderTokenSource = connectionState.Value.ReaderTokenSource;
                whenDisconnected = connectionState.Value.WhenDisconnected;
            }
            oldReaderTokenSource?.CancelAndDisposeSilently();
            try {
                await whenDisconnected.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch {
                // The caller abandons this connection, so OnRun must not pick it up
                if (TryDequeueConnection(connection) is { } abandonedConnection)
                    _ = abandonedConnection.DisposeAsync();
                throw;
            }
            // Re-check: another stale connection may have raced in.
        }
    }

    public bool TryAdvanceReconnectCounter(long counter)
    {
        // A CAS loop rather than lock (Lock): this runs on the pre-auth request path, before the
        // peer is otherwise touched, so it must not contend with SetNextConnection's lock.
        while (true) {
            var lastCounter = Interlocked.Read(ref _lastSeenReconnectCounter);
            if (counter <= lastCounter)
                return false;
            if (Interlocked.CompareExchange(ref _lastSeenReconnectCounter, counter, lastCounter) == lastCounter)
                return true;
        }
    }

    // Protected methods

    protected override async Task OnStop()
    {
        await base.OnStop().ConfigureAwait(false);
        DisposeQueuedConnection();
    }

    protected override Task DisposeAsyncCore()
    {
        DisposeQueuedConnection(); // OnStop isn't called for a peer that never ran
        return base.DisposeAsyncCore();
    }

    protected override bool IsTerminalError(Exception error)
        => _isGone || base.IsTerminalError(error);

    protected override RpcHandshake CreateHandshake(int index)
        => base.CreateHandshake(index) with { Secret = ReconnectSecret };

    protected override async Task<RpcConnection> GetConnection(
        RpcPeerConnectionState connectionState,
        CancellationToken cancellationToken)
    {
        RegisterDisconnect();
        lock (Lock) {
            _dequeuedConnection = TryDequeueConnection();
            if (_dequeuedConnection is not null)
                return _dequeuedConnection;
        }

        // Both the timeout and the eviction from the pool cancel waitCts
        var closeTimeout = Hub.PeerOptions.ServerPeerShutdownTimeoutProvider.Invoke(this);
        using var waitCts = cancellationToken.CreateLinkedTokenSource(closeTimeout);
        using var poolEntry = Hub.ServerPeerPool.Add(this, waitCts);
        while (true) {
            AsyncState<RpcConnection?> nextConnection;
            lock (Lock) {
                nextConnection = _nextConnection;
                var connection = nextConnection.Value;
                if (connection is not null) {
                    _nextConnection = nextConnection.SetNext(null); // This allows SetConnection to work properly
                    _dequeuedConnection = connection;
                    return connection;
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (waitCts.IsCancellationRequested) {
                    _isGone = true; // SetNextConnection rejects any connection from now on, so this has to be final
                    throw RpcReconnectFailedException.ClientIsGone();
                }
            }
            await nextConnection.WhenNext(waitCts.Token).SilentAwait(false);
        }
    }

    // SetNextConnection sees no in-flight connection until it's exposed via ConnectionState, so a connection
    // queued between GetConnection and that moment would wait for the handshake of the one it replaces
    protected override bool IsConnectionSuperseded(RpcConnection connection)
    {
        lock (Lock)
            return _nextConnection.Value is not null;
    }

    protected override void OnHandshake(RpcHandshake handshake, RpcHandshake ownHandshake)
    {
        base.OnHandshake(handshake, ownHandshake);
        _connectedAt = CpuTimestamp.Now;
        Volatile.Write(ref _hasEverConnected, true);
    }

    // Private methods

    // StopToken is cancelled before the queue is drained in OnStop and DisposeAsyncCore,
    // so checking it under the same Lock guarantees nothing gets queued after that
    private bool IsStoppedFromLock()
        => _isGone || StopToken.IsCancellationRequested || ConnectionState.IsFinal;

    private void RegisterDisconnect()
    {
        if (_connectedAt is not { } connectedAt)
            return;

        _connectedAt = null;
        Interlocked.Add(ref _totalConnectedTicks, connectedAt.Elapsed.Ticks);
    }

    private void DisposeQueuedConnection()
    {
        // DisposeAsyncCore is called under Lock, and connection's disposal shouldn't run under it
        if (TryDequeueConnection() is { } connection)
            _ = Task.Run(connection.DisposeAsync, CancellationToken.None);
    }

    private RpcConnection? TryDequeueConnection(RpcConnection? expectedConnection = null)
    {
        lock (Lock) {
            var connection = _nextConnection.Value;
            if (connection is null)
                return null;
            if (expectedConnection is not null && !ReferenceEquals(connection, expectedConnection))
                return null;

            _nextConnection = _nextConnection.SetNext(null);
            return connection;
        }
    }
}
