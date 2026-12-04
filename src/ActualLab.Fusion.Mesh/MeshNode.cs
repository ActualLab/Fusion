namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A member of the mesh: its identity, the endpoint it's reachable at, and its roles.
/// <see cref="ToString"/> returns the identity only, so shard map builders hash nodes by identity.
/// </summary>
public record MeshNode(MeshNodeId Id, string Endpoint)
{
    public ImmutableHashSet<string> Roles { get; init; } = ImmutableHashSet<string>.Empty;

    public MeshNode(MeshNodeId id, string endpoint, params string[] roles)
        : this(id, endpoint)
        => Roles = roles.ToImmutableHashSet(StringComparer.Ordinal);

    public override string ToString()
        => Id.Value;

    public bool HasRole(string? role)
        => role is null || Roles.Contains(role);

    // Two nodes with the same identity are different instances when their endpoints differ
    public bool IsSameInstance(MeshNode? other)
        => other is not null && Id == other.Id && string.Equals(Endpoint, other.Endpoint, StringComparison.Ordinal);

    // Equality

    public virtual bool Equals(MeshNode? other)
        => ReferenceEquals(this, other)
        || (other is not null
            && EqualityContract == other.EqualityContract
            && IsSameInstance(other)
            && Roles.SetEquals(other.Roles));

    public override int GetHashCode()
        => HashCode.Combine(Id, StringComparer.Ordinal.GetHashCode(Endpoint));
}
