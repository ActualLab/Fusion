namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A <see cref="ShardOwner"/> that owns every shard the mesh state maps to this node,
/// i.e., it trusts the shard map and doesn't use any locks.
/// </summary>
public sealed class MapShardOwner : ShardOwner
{
    public MapShardOwner(MeshHub meshHub, ShardScheme scheme) : base(meshHub, scheme)
        => _ = Apply(meshHub.Membership.State.Value); // Nothing is owned yet, so it completes synchronously

    // Protected/internal methods

    protected internal override Task OnMeshStateChanged(MeshState state, CancellationToken cancellationToken)
        => Apply(state);

    // Private methods

    private Task Apply(MeshState state)
    {
        List<Task>? tasks = null;
        for (var i = 0; i < States.Count; i++) {
            var isMapped = IsMappedToThisNode(state, i);
            var isOwned = States[i].Value.IsOwned;
            if (isMapped && !IsStopped) {
                if (!isOwned)
                    SetOwned(i);
            }
            else if (isOwned)
                (tasks ??= []).Add(SetNotOwned(i, isMapped));
            else
                SetMapped(i, isMapped);
        }
        return tasks is null ? Task.CompletedTask : Task.WhenAll(tasks);
    }
}
