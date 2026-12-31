using ActualLab.Fusion.Internal;

namespace ActualLab.Fusion.Mesh;

/// <summary>
/// Tracks which shards of a <see cref="ShardScheme"/> this node owns, one <see cref="ShardState"/> per shard.
/// Implementations decide when a mapped shard becomes owned (e.g., once a lock is acquired) and must await
/// <see cref="SetNotOwned"/> before they release whatever backs their ownership.
/// </summary>
public abstract class ShardOwner
{
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private readonly MutableState<ShardState>[] _states;
    private readonly CancellationTokenSource?[] _ownershipSources;
    private int _isStopped;
    private Task? _whenStopped;

    public MeshHub MeshHub { get; }
    public ShardScheme Scheme { get; }
    public IReadOnlyList<IState<ShardState>> States => _states;
    public bool IsStopped => Volatile.Read(ref _isStopped) != 0;

    protected ShardOwner(MeshHub meshHub, ShardScheme scheme)
    {
        MeshHub = meshHub;
        Scheme = scheme;
        _ownershipSources = new CancellationTokenSource?[scheme.ShardCount];
        _states = new MutableState<ShardState>[scheme.ShardCount];
        var meshState = meshHub.Membership.State.Value;
        for (var i = 0; i < _states.Length; i++) {
            var status = IsMappedToThisNode(meshState, i)
                ? ShardOwnershipStatus.MappedToThisNode
                : ShardOwnershipStatus.MappedToOtherNode;
            _states[i] = meshHub.StateFactory.NewMutable(new ShardState(i, status, CancellationToken.None));
        }
    }

    public override string ToString()
        => $"{GetType().GetName()}({Scheme})";

    // Completes once this node owns the shard; throws RpcRerouteException if the latest mesh state
    // maps the shard to another node. With addDependency = true, Computed.Current gets a dependency
    // on the shard state, so it's invalidated once the ownership ends.
    public ValueTask<Computed<ShardState>> RequireOwnership(
        int shardIndex, bool addDependency, CancellationToken cancellationToken = default)
    {
        var computed = _states[shardIndex].Computed;
        if (!computed.Value.IsOwned || !IsMappedToThisNode(MeshHub.Membership.State.Value, shardIndex))
            return RequireOwnershipAsync(shardIndex, addDependency, cancellationToken);

        if (addDependency && Computed.Current is { } current)
            ComputedImpl.AddDependency(current, computed);
        return new ValueTask<Computed<ShardState>>(computed);
    }

    public Task Stop()
    {
        lock (_lock) {
            if (_whenStopped is not null)
                return _whenStopped;

            Volatile.Write(ref _isStopped, 1);
            // Task.Run: SetNotOwned cancels tokens and notifies refs, which must not happen under the lock
            return _whenStopped = Task.Run(StopAsync, CancellationToken.None);
        }
    }

    // Protected/internal methods

    // Must return promptly: MeshHub awaits it before it publishes the applied state.
    // Long-running work (e.g., lock acquisition) should run in the background and call SetOwned later.
    protected internal abstract Task OnMeshStateChanged(MeshState state, CancellationToken cancellationToken);

    // Runs once every shard is released; a lock-based owner releases its locks here
    protected virtual Task OnStop()
        => Task.CompletedTask;

    protected bool IsMappedToThisNode(MeshState state, int shardIndex)
        => state.GetShardMap(Scheme)[shardIndex]?.Id == MeshHub.ThisNode.Id;

    protected void SetMapped(int shardIndex, bool isMappedToThisNode)
    {
        lock (_lock) {
            if (_ownershipSources[shardIndex] is not null)
                throw new InvalidOperationException($"Shard {Scheme}#{shardIndex} is owned: call SetNotOwned first.");

            var status = isMappedToThisNode
                ? ShardOwnershipStatus.MappedToThisNode
                : ShardOwnershipStatus.MappedToOtherNode;
            var state = _states[shardIndex];
            if (state.Value.Status != status)
                state.Value = new ShardState(shardIndex, status, CancellationToken.None);
        }
    }

    // Returns a cancelled token when the owner is stopped, i.e., the shard can't be owned anymore
    protected CancellationToken SetOwned(int shardIndex)
    {
        lock (_lock) {
            if (_ownershipSources[shardIndex] is { } existingSource)
                return existingSource.Token;
            if (IsStopped)
                return new CancellationToken(canceled: true);

            var ownershipSource = new CancellationTokenSource();
            _ownershipSources[shardIndex] = ownershipSource;
            _states[shardIndex].Value = new ShardState(
                shardIndex, ShardOwnershipStatus.OwnedByThisNode, ownershipSource.Token);
            return ownershipSource.Token;
        }
    }

    // Cancels the OwnershipToken before the returned task completes
    protected Task SetNotOwned(int shardIndex, bool isMappedToThisNode)
    {
        CancellationTokenSource? ownershipSource;
        lock (_lock) {
            ownershipSource = _ownershipSources[shardIndex];
            if (ownershipSource is null)
                return Task.CompletedTask;

            // The state is written under the lock, as it's what orders SetOwned and SetNotOwned
            _ownershipSources[shardIndex] = null;
            var status = isMappedToThisNode
                ? ShardOwnershipStatus.MappedToThisNode
                : ShardOwnershipStatus.MappedToOtherNode;
            _states[shardIndex].Value = new ShardState(shardIndex, status, CancellationToken.None);
        }
        // Token callbacks may call SetOwned & co., so they must run outside the lock
        ownershipSource.CancelAndDisposeSilently();
        MeshHub.RpcRefs.OnOwnershipLost(Scheme, shardIndex);
        return Task.CompletedTask;
    }

    // Private methods

    private async Task StopAsync()
    {
        var meshState = MeshHub.Membership.State.Value;
        var tasks = new List<Task>();
        for (var i = 0; i < _states.Length; i++)
            tasks.Add(SetNotOwned(i, IsMappedToThisNode(meshState, i)));
        await Task.WhenAll(tasks).ConfigureAwait(false);
        await OnStop().ConfigureAwait(false);
    }

    private async ValueTask<Computed<ShardState>> RequireOwnershipAsync(
        int shardIndex, bool addDependency, CancellationToken cancellationToken)
    {
        var state = _states[shardIndex];
        var membershipState = MeshHub.Membership.State;
        while (true) {
            var computed = state.Computed;
            var membershipComputed = membershipState.Computed;
            if (!IsMappedToThisNode(membershipComputed.Value, shardIndex))
                throw RpcRerouteException.MustReroute($"shard {Scheme}#{shardIndex} is mapped to another node");

            if (computed.Value.IsOwned) {
                if (addDependency && Computed.Current is { } current)
                    ComputedImpl.AddDependency(current, computed);
                return computed;
            }

            // Mapped here, but not owned yet. Membership changes may coalesce before the owner sees them,
            // so the shard may move away without any change of its state - that's why we watch both.
            // A stopped owner waits here too: the call reroutes once the shard is mapped to another node.
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            await Task.WhenAny(
                computed.WhenInvalidated(waitCts.Token),
                membershipComputed.WhenInvalidated(waitCts.Token)
                ).ConfigureAwait(false);
            waitCts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
