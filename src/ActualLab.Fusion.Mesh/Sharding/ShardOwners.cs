namespace ActualLab.Fusion.Mesh;

/// <summary>
/// The <see cref="ShardOwner"/>-s of a <see cref="MeshHub"/>, one per <see cref="ShardScheme"/>.
/// </summary>
public sealed class ShardOwners
{
    private readonly ImmutableDictionary<ShardScheme, ShardOwner> _owners;

    public MeshHub MeshHub { get; }
    public IEnumerable<ShardOwner> All => _owners.Values;

    public ShardOwner this[ShardScheme scheme]
        => _owners.TryGetValue(scheme, out var owner)
            ? owner
            : throw new KeyNotFoundException($"Shard scheme '{scheme}' isn't registered.");

    public ShardOwners(MeshHub meshHub)
    {
        MeshHub = meshHub;
        var factory = meshHub.Options.ShardOwnerFactory;
        _owners = meshHub.Options.GetShardSchemes().ToImmutableDictionary(x => x, x => factory.Invoke(meshHub, x));
    }

    public Task Stop()
        => Task.WhenAll(_owners.Values.Select(x => x.Stop()));

    // Protected/internal methods

    internal Task OnMeshStateChanged(MeshState state, CancellationToken cancellationToken)
        => Task.WhenAll(_owners.Values.Select(x => {
            try {
                return x.OnMeshStateChanged(state, cancellationToken);
            }
            catch (Exception e) {
                return Task.FromException(e); // Other owners must still see the state
            }
        }));
}
