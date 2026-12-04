namespace ActualLab.Fusion.Mesh;

/// <summary>
/// The mesh services of a node. It applies every change of this node's <see cref="MeshMembership"/> view
/// to <see cref="ShardOwners"/> and <see cref="RpcRefs"/>, then publishes it as <see cref="AppliedState"/>.
/// </summary>
public class MeshHub : WorkerBase
{
    private readonly MutableState<MeshState> _appliedState;

    protected ILogger Log { get; }

    public IServiceProvider Services { get; }
    public MeshOptions Options { get; }
    public MeshMembership Membership { get; }
    public MeshNode ThisNode => Membership.ThisNode;
    public StateFactory StateFactory { get; }
    public MeshRpcRefs RpcRefs { get; }
    public ShardOwners ShardOwners { get; }
    public IState<MeshState> AppliedState => _appliedState;

    // Call Run() to start applying membership changes; MeshFusionBuilderExt.AddMesh does it
    public MeshHub(IServiceProvider services)
    {
        Services = services;
        Log = services.LogFor(GetType());
        Options = services.GetRequiredService<MeshOptions>();
        Membership = services.GetRequiredService<MeshMembership>();
        StateFactory = services.StateFactory();
        // Everything below is built from the current state, so it's applied
        _appliedState = StateFactory.NewMutable(Membership.State.Value);
        RpcRefs = Options.RpcRefsFactory.Invoke(this);
        ShardOwners = new ShardOwners(this);
    }

    public override string ToString()
        => $"{GetType().GetName()}({ThisNode})";

    public Task WhenApplied(MeshState state, CancellationToken cancellationToken = default)
        => WhenApplied(state.Version, cancellationToken);

    public Task WhenApplied(long version, CancellationToken cancellationToken = default)
        => _appliedState.Computed.When(x => x.Version >= version, cancellationToken);

    // Protected methods

    protected override async Task OnRun(CancellationToken cancellationToken)
    {
        var changes = Membership.State.Computed.Changes(cancellationToken);
        await foreach (var computed in changes.ConfigureAwait(false))
            await Apply(computed.Value, cancellationToken).ConfigureAwait(false);
    }

    protected override Task OnStop()
        => ShardOwners.Stop();

    protected virtual async Task Apply(MeshState state, CancellationToken cancellationToken)
    {
        if (state.Version <= _appliedState.Value.Version)
            return;

        // Owners may take a while, and routes must not wait for them, so they run concurrently
        Task ownersTask;
        try {
            ownersTask = ShardOwners.OnMeshStateChanged(state, cancellationToken);
        }
        catch (Exception e) {
            ownersTask = Task.FromException(e);
        }
        RpcRefs.OnMeshStateChanged(state);
        try {
            await ownersTask.ConfigureAwait(false);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested) {
            Log.LogError(e, "{MeshHub}: shard owners failed to apply {MeshState}", this, state);
        }
        _appliedState.Value = state;
    }
}
