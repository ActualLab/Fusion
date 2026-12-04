using ActualLab.Interception;

namespace ActualLab.Fusion.Mesh;

public enum MeshNodeMissingMode
{
    // A call to a node that isn't in the mesh fails with MeshNodeGoneException
    Fail = 0,
    // Such a call waits until the node appears or the call's ConnectTimeout expires
    Wait,
}

public record MeshOptions
{
    public static MeshOptions Default { get; set; } = new();

    public ShardScheme? DefaultShardScheme { get; init; }
    // Services routed by the mesh in addition to the distributed ones; a null scheme means DefaultShardScheme
    public ImmutableDictionary<Type, ShardScheme?> Services { get; init; }
        = ImmutableDictionary<Type, ShardScheme?>.Empty;
    // Extra schemes to own shards of, i.e., the ones no service is mapped to
    public ImmutableArray<ShardScheme> ShardSchemes { get; init; } = ImmutableArray<ShardScheme>.Empty;
    public ShardKeyResolvers ShardKeyResolvers { get; init; } = ShardKeyResolvers.Default;
    public MeshNodeMissingMode NodeMissingMode { get; init; } = MeshNodeMissingMode.Fail;
    public Func<MeshHub, ShardScheme, ShardOwner> ShardOwnerFactory { get; init; }
        = static (meshHub, scheme) => new MapShardOwner(meshHub, scheme);
    public Func<MeshHub, MeshRpcRefs> RpcRefsFactory { get; init; }
        = static meshHub => new MeshRpcRefs(meshHub);
    public Func<RpcMethodDef, Func<ArgumentList, RpcRef>> FallbackRouterFactory { get; init; }
        = RpcOutboundCallOptions.Default.RouterFactory;

    public MeshOptions WithService<TService>(ShardScheme? shardScheme = null)
        => this with { Services = Services.SetItem(typeof(TService), shardScheme) };

    public IEnumerable<ShardScheme> GetShardSchemes()
    {
        var result = new HashSet<ShardScheme>();
        if (DefaultShardScheme is not null)
            result.Add(DefaultShardScheme);
        foreach (var scheme in Services.Values)
            if (scheme is not null)
                result.Add(scheme);
        foreach (var scheme in ShardSchemes)
            result.Add(scheme);
        return result;
    }
}
