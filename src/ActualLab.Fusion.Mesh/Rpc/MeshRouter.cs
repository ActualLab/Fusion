using ActualLab.Interception;

namespace ActualLab.Fusion.Mesh;

/// <summary>
/// Builds the outbound call routers of mesh services: a <see cref="MeshNodeId"/> first argument routes
/// the call to that node, any other first argument is a shard key resolved by <see cref="ShardKeyResolvers"/>.
/// Other services fall back to <see cref="MeshOptions.FallbackRouterFactory"/>.
/// </summary>
public class MeshRouter(IServiceProvider services)
{
    // MeshHub is resolved only for mesh services, so non-mesh ones don't start it
    public MeshHub MeshHub => field ??= services.GetRequiredService<MeshHub>();
    public MeshOptions Options { get; } = services.GetRequiredService<MeshOptions>();

    // Use it as RpcOutboundCallOptions.RouterFactory
    public static Func<ArgumentList, RpcRef> RouterFactory(RpcMethodDef methodDef)
        => methodDef.Hub.Services.GetRequiredService<MeshRouter>().CreateRouter(methodDef);

    public virtual Func<ArgumentList, RpcRef> CreateRouter(RpcMethodDef methodDef)
    {
        var serviceDef = methodDef.Service;
        if (!IsMeshService(serviceDef))
            return Options.FallbackRouterFactory.Invoke(methodDef);

        var rpcRefs = MeshHub.RpcRefs;
        var arg0Type = methodDef.ParameterTypes.Length > 0 ? methodDef.ParameterTypes[0] : null;
        if (arg0Type == typeof(MeshNodeId))
            return args => rpcRefs.GetNodeRef(args.Get0<MeshNodeId>());

        var shardScheme = GetShardScheme(serviceDef)
            ?? throw new InvalidOperationException($"No shard scheme for '{serviceDef}' service.");
        var shardKeyResolver = (arg0Type is null ? null : Options.ShardKeyResolvers.Find(arg0Type))
            ?? throw new InvalidOperationException(
                $"Can't route '{methodDef}': no shard key resolver for its first argument type "
                + $"({arg0Type?.GetName() ?? "none"}).");

        return args => {
            var shardIndex = shardScheme.GetShardIndex(shardKeyResolver.Invoke(args));
            return rpcRefs.GetShardRef(shardScheme, shardIndex);
        };
    }

    // Protected methods

    protected virtual bool IsMeshService(RpcServiceDef serviceDef)
        => serviceDef.Mode is RpcServiceMode.Distributed || Options.Services.ContainsKey(serviceDef.Type);

    protected virtual ShardScheme? GetShardScheme(RpcServiceDef serviceDef)
        => Options.Services.GetValueOrDefault(serviceDef.Type) ?? Options.DefaultShardScheme;
}
