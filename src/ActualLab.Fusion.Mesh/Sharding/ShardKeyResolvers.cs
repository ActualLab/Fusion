using ActualLab.Interception;

namespace ActualLab.Fusion.Mesh;

/// <summary>
/// An immutable registry of shard key resolvers keyed by the type of an RPC method's first argument.
/// A resolver registered for a base type or an interface also serves the types deriving from it.
/// </summary>
public sealed record ShardKeyResolvers
{
    public static ShardKeyResolvers Default { get; } = new ShardKeyResolvers()
        .Add<int>(static x => x)
        .Add<uint>(static x => unchecked((int)x))
        .Add<long>(static x => unchecked((int)(x ^ (x >> 32))))
        .Add<string>(static x => x?.GetXxHash3() ?? 0)
        .Add<IHasShardKey>(static x => x?.ShardKey ?? 0);

    public ImmutableDictionary<Type, Func<ArgumentList, int>> Resolvers { get; init; }
        = ImmutableDictionary<Type, Func<ArgumentList, int>>.Empty;

    // Get0<T> doesn't box value types, so the resolver must be typed rather than Func<object?, int>
    public ShardKeyResolvers Add<T>(Func<T, int> resolver)
    {
        Func<ArgumentList, int> untypedResolver = args => resolver.Invoke(args.Get0<T>());
        return this with { Resolvers = Resolvers.SetItem(typeof(T), untypedResolver) };
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070",
        Justification = "We assume RPC-related code is fully preserved")]
    public Func<ArgumentList, int>? Find(Type type)
    {
        if (Resolvers.TryGetValue(type, out var resolver))
            return resolver;

        for (var baseType = type.BaseType; baseType is not null; baseType = baseType.BaseType)
            if (Resolvers.TryGetValue(baseType, out resolver))
                return resolver;

        foreach (var interfaceType in type.GetInterfaces())
            if (Resolvers.TryGetValue(interfaceType, out resolver))
                return resolver;

        return null;
    }
}
