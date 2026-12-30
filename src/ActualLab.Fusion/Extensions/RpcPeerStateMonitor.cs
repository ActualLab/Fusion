using ActualLab.Rpc;

namespace ActualLab.Fusion.Extensions;

/// <summary>
/// A background worker that monitors RPC peer connection state changes
/// and exposes the current state via computed properties.
/// </summary>
public class RpcPeerStateMonitor : WorkerBase
{
    private MutableState<RpcPeerRawState> _rawState = null!;

    protected IServiceProvider Services => RpcHub.Services;
    protected ILogger Log => field ??= Services.LogFor(GetType());
    protected Moment Now => RpcHub.CpuClock.Now;

    public RpcHub RpcHub { get; }
    public RpcRef? RpcRef { get; protected set; }
    public TimeSpan JustConnectedPeriod { get; init; } = TimeSpan.FromSeconds(1.5);
    public TimeSpan JustDisconnectedPeriod { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan MinReconnectsIn { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan RestartDelay { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan ExtraInvalidationDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    public IState<RpcPeerRawState> RawState {
        get => _rawState;
        protected set => _rawState = (MutableState<RpcPeerRawState>)value;
    }
    public IState<Moment> LastReconnectDelayCancelledAt { get; protected set; } = null!;
    public IState<RpcPeerState> State { get; protected set; } = null!;

    public RpcPeerStateMonitor(
        RpcHub rpcHub,
        RpcRef? rpcRef,
        bool mustStart = true,
        bool mustCreateStates = true)
    {
        RpcHub = rpcHub;
        RpcRef = rpcRef;
        if (!mustCreateStates)
            return;

        var services = rpcHub.Services;
        var stateFactory = services.StateFactory();
        var connectionState = rpcRef is null ? null : RpcHub.GetPeer(rpcRef).ConnectionState.Value;
        var isConnected = connectionState?.IsConnected() ?? true;

        var initialRawState = isConnected
            ? (RpcPeerRawState)new RpcPeerRawConnectedState(Now)
            : new RpcPeerRawDisconnectedState(Now, default, connectionState?.Error);
        var stateCategory = $"{GetType().Name}.{nameof(RawState)}";
        _rawState = stateFactory.NewMutable(initialRawState, stateCategory);

        stateCategory = $"{GetType().Name}.{nameof(LastReconnectDelayCancelledAt)}";
        LastReconnectDelayCancelledAt = rpcRef is null
            ? stateFactory.NewMutable((Moment)default, stateCategory)
            : stateFactory.NewComputed(
                FixedDelayer.NextTick,
                ComputeLastReconnectDelayCancelledAtState,
                stateCategory);

        stateCategory = $"{GetType().Name}.{nameof(State)}";
        var initialState = initialRawState.IsConnected
            ? new RpcPeerState(rpcRef is null ? RpcPeerStateKind.Connected : RpcPeerStateKind.JustConnected)
            : new RpcPeerState(RpcPeerStateKind.JustDisconnected, connectionState?.Error);
        State = rpcRef is null
            ? stateFactory.NewMutable(initialState, stateCategory)
            : stateFactory.NewComputed(initialState, FixedDelayer.NextTick, ComputeState, stateCategory);
        if (mustStart)
            this.Start();
    }

    protected override async Task DisposeAsyncCore()
    {
        await base.DisposeAsyncCore().ConfigureAwait(false);
        if (State is IDisposable d1)
            d1.Dispose();
        if (LastReconnectDelayCancelledAt is IDisposable d2)
            d2.Dispose();
    }

    protected override async Task OnRun(CancellationToken cancellationToken)
    {
        var rpcRef = RpcRef;
        if (rpcRef is null) // Always connected
            return;

        var lastPeer = (RpcClientPeer?)null;
        while (true) {
            // GetClientPeer resolves the current route generation, so after a reroute
            // the restart below picks up the new generation's peer
            var peer = RpcHub.GetClientPeer(rpcRef);
            if (ReferenceEquals(peer, lastPeer)) {
                // A stopped client peer stays in the hub for a while, so the loop would spin w/o this delay
                await Task.Delay(RestartDelay, cancellationToken).SilentAwait(false);
                peer = RpcHub.GetClientPeer(rpcRef);
            }
            lastPeer = peer;

            Log.LogInformation("'{PeerRef}': monitor (re)started", rpcRef);
            var peerCts = cancellationToken.LinkWith(peer.StopToken);
            var peerCancellationToken = peerCts.Token;
            var error = (Exception?)null;
            try {
                // This delay gives some time for peer to connect
                while (true) {
                    peerCancellationToken.ThrowIfCancellationRequested();
                    var connectionState = peer.ConnectionState;
                    var isConnected = connectionState.Value.IsConnected();
                    var nextConnectionStateTask = connectionState.WhenNext(peerCancellationToken);

                    if (isConnected) {
                        _rawState.Set(_rawState.Value.ToConnected(Now));
                        await nextConnectionStateTask.ConfigureAwait(false);
                    }
                    else {
                        var reconnectsAt = ToOwnTime(peer, peer.ReconnectsAt.Value);
                        var state = _rawState.Value.ToDisconnected(Now, reconnectsAt, connectionState.Value);
                        _rawState.Set(state);
                        // Disconnected -> update ReconnectsAt value until the nextConnectionStateTask completes
                        var stateChangedToken = CancellationTokenExt.FromTask(nextConnectionStateTask, CancellationToken.None);
                        try {
                            var reconnectAtChanges = peer.ReconnectsAt.Changes(stateChangedToken);
                            await foreach (var value in reconnectAtChanges.ConfigureAwait(false)) {
                                reconnectsAt = ToOwnTime(peer, value);
                                if (state.ReconnectsAt != reconnectsAt)
                                    _rawState.Set(state = state with { ReconnectsAt = reconnectsAt });
                            }
                        }
                        catch (OperationCanceledException) when (stateChangedToken.IsCancellationRequested) {
                            // Intended
                        }
                    }
                }
            }
            catch (Exception e) {
                // ReSharper disable once PossiblyMistakenUseOfCancellationToken
                if (e.IsCancellationOf(cancellationToken)) {
                    Log.LogInformation("'{PeerRef}': monitor stopped", rpcRef);
                    return;
                }

                error = e;
                if (peer.Route.IsChanged)
                    Log.LogInformation("'{PeerRef}': peer is rerouted, will restart", rpcRef);
                else if (peer.StopToken.IsCancellationRequested)
                    Log.LogWarning("'{PeerRef}': peer is terminated, will restart", rpcRef);
                else
                    Log.LogError(e, "'{PeerRef}': monitor failed, will restart", rpcRef);
            }
            finally {
                // A peer that stopped before the loop above read its state cancels peerCancellationToken,
                // and the OperationCanceledException that comes out says nothing about why. The error
                // the peer recorded on its final state is what callers are waiting for.
                if (peer.StopToken.IsCancellationRequested && peer.ConnectionState.Value.Error is { } peerError)
                    error = peerError;
                _rawState.Set(_rawState.Value.ToDisconnected(Now, default, error));
                peerCts.CancelAndDisposeSilently();
            }
        }
    }

    protected virtual Task<Moment> ComputeLastReconnectDelayCancelledAtState(CancellationToken cancellationToken)
    {
        var reconnectDelayer = RpcHub.InternalServices.ClientPeerReconnectDelayer;
        var computed = Computed.GetCurrent();
        var registration = reconnectDelayer.CancelDelaysToken.Register(static c => {
            // It makes sense to wait a bit after the cancellation to let RpcPeer do some work
            _ = Task.Delay(50, CancellationToken.None).ContinueWith(
                _ => (c as Computed)?.Invalidate(immediately: true),
                TaskScheduler.Default);
        }, computed);
        // CancelDelaysToken may outlive this monitor
        computed.Invalidated += _ => registration.Unregister();
        return Task.FromResult(Now);
    }

    protected virtual async Task<RpcPeerState> ComputeState(CancellationToken cancellationToken)
    {
        var s = await RawState.Use(cancellationToken).ConfigureAwait(false);
        var now = Now;
        if (s is not RpcPeerRawDisconnectedState d) {
            // Connected case
            var connectedFor = now - s.EnteredAt;
            if (connectedFor >= JustConnectedPeriod)
                return new RpcPeerState(RpcPeerStateKind.Connected);

            InvalidateIn(JustConnectedPeriod - connectedFor);
            return new RpcPeerState(RpcPeerStateKind.JustConnected);
        }

        // Disconnected case
        var disconnectedFor = now - d.DisconnectedAt;
        if (disconnectedFor < JustDisconnectedPeriod) {
            InvalidateIn(JustDisconnectedPeriod - disconnectedFor);
            return new RpcPeerState(RpcPeerStateKind.JustDisconnected, d.LastError);
        }
        var reconnectsIn = d.ReconnectsAt - now;
        if (reconnectsIn < MinReconnectsIn)
            return new RpcPeerState(RpcPeerStateKind.Disconnected, d.LastError);

        // Just to create a dependency that will trigger the recompute
        await LastReconnectDelayCancelledAt.Use(cancellationToken).ConfigureAwait(false);
        InvalidateIn(reconnectsIn - MinReconnectsIn);
        return new RpcPeerState(RpcPeerStateKind.Disconnected, d.LastError, reconnectsIn);
    }

    protected void InvalidateIn(TimeSpan delay)
        => Computed.GetCurrent().Invalidate(delay + ExtraInvalidationDelay);

    // Private methods

    private Moment ToOwnTime(RpcClientPeer peer, Moment reconnectsAt)
    {
        var clock = peer.ReconnectDelayer.Clock;
        return reconnectsAt == default || ReferenceEquals(clock, RpcHub.CpuClock)
            ? reconnectsAt
            : Now + RpcHub.CpuClock.ToLocalDuration(clock.ToRealDuration(reconnectsAt - clock.Now));
    }
}
