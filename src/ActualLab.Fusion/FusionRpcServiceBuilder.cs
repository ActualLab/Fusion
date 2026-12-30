using ActualLab.Interception;
using ActualLab.Rpc;

namespace ActualLab.Fusion;

/// <summary>
/// A Fusion-specific <see cref="RpcServiceBuilder"/> that adds compute service proxy creation
/// and command handler registration support.
/// </summary>
public class FusionRpcServiceBuilder : RpcServiceBuilder
{
    public FusionBuilder Fusion { get; }
    public CommanderBuilder Commander => Fusion.Commander;
    public bool MustAddCommandHandlers { get; private set; } = true;

    public FusionRpcServiceBuilder(FusionBuilder fusion, Type type)
        : this(fusion, typeof(IComputeService), type)
    { }

    protected FusionRpcServiceBuilder(FusionBuilder fusion, Type rootType, Type type)
        : base(fusion.Rpc, rootType, type)
    {
        Fusion = fusion;
    }

    // New builder-style methods

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FusionRpcServiceBuilder HasCommandHandlers(bool hasCommandHandlers = true)
    {
        MustAddCommandHandlers = hasCommandHandlers;
        return this;
    }

    // Inject

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume RPC-related code is fully preserved")]
    public override void Inject()
    {
        var serviceType = Type;
        if (Mode is RpcServiceMode.Distributed)
            RequireNoConsolidatingDistributedMethods(serviceType, ImplementationResolver?.Type);
        if (Mode is RpcServiceMode.Client) {
            Services.AddSingleton(serviceType, CreateClient);
            if (MustAddCommandHandlers)
                Commander.AddHandlers(serviceType);
            return;
        }

        // Any server
        var implementationResolver = ImplementationResolver?.Resolver;
        var implementationType = ImplementationResolver?.Type!;
        if (ImplementationResolver?.Type is { } computeServiceType)
            Fusion.ServiceTypeResolver.Register(serviceType, computeServiceType);
        switch (Mode) {
            case RpcServiceMode.Local:
                // Local services are skipped during RpcServiceRegistry construction
                if (implementationResolver is null)
                    Services.AddSingleton(serviceType, CreateComputeService);
                if (MustAddCommandHandlers)
                    Commander.AddHandlers(serviceType, implementationType);
                return; // No alias is needed here
            case RpcServiceMode.Server:
                if (implementationResolver is null)
                    Services.AddSingleton(implementationType, CreateComputeService);
                break;
            case RpcServiceMode.ServerAndClient:
                if (implementationResolver is null)
                    Services.AddSingleton(implementationType, CreateComputeService);
                Services.AddSingleton(Proxies.GetProxyType(serviceType), CreateClient);
                break;
            case RpcServiceMode.Distributed:
                if (implementationResolver is not null)
                    throw ActualLab.Rpc.Internal.Errors.DistributedServicesMustNotHaveImplementationResolver();

                Services.AddSingleton(implementationType, CreateDistributedService);
                break;
            default:
                throw ActualLab.Rpc.Internal.Errors.UnspecifiedServiceMode(serviceType, Mode);
        }
        if (MustAddCommandHandlers)
            Commander.AddHandlers(serviceType);
        if (serviceType != implementationType)
            Services.AddAlias(serviceType, implementationType);
        return;

        object CreateComputeService(IServiceProvider c)
            => c.FusionHub().NewComputeServiceProxy(c, implementationType);

        object CreateClient(IServiceProvider c)
            => c.FusionHub().NewRemoteComputeServiceProxy(serviceType, serviceType);

        object CreateDistributedService(IServiceProvider c)
            => c.FusionHub().NewRemoteComputeServiceProxy(serviceType, implementationType);
    }

    // Builder-style methods from RpcServiceBuilder with "rewritten" return type

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder HasName(string name)
    {
        base.HasName(name);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder ResetMode()
    {
        base.ResetMode();
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder IsClient()
    {
        base.IsClient();
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder IsLocal(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType)
    {
        base.IsLocal(implementationType);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder IsLocal(ServiceResolver serviceResolver)
    {
        base.IsLocal(serviceResolver);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder IsServer(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType)
    {
        base.IsServer(implementationType);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder IsServer(ServiceResolver serviceResolver)
    {
        base.IsServer(serviceResolver);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder IsDistributed(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType)
    {
        base.IsDistributed(implementationType);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder HasClient()
    {
        base.HasClient();
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder HasServer(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType,
        RpcServiceMode mode = RpcServiceMode.Server)
    {
        base.HasServer(implementationType, mode);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder HasServer(
        ServiceResolver serviceResolver,
        RpcServiceMode mode = RpcServiceMode.Server)
    {
        base.HasServer(serviceResolver, mode);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public new FusionRpcServiceBuilder HasLocalExecutionMode(RpcLocalExecutionMode mode)
    {
        base.HasLocalExecutionMode(mode);
        return  this;
    }

    // Private methods

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "We assume RPC-related code is fully preserved")]
    private static void RequireNoConsolidatingDistributedMethods(Type serviceType, Type? implementationType)
    {
        // The filter below mirrors RpcServiceDef.BuildMethods: only such methods become RPC-exposed ones
        var bindingFlags = BindingFlags.Instance | BindingFlags.Public;
        var methods = serviceType.IsInterface
            ? serviceType.GetAllInterfaceMethods(bindingFlags)
            : serviceType.GetMethods(bindingFlags);
        foreach (var method in methods) {
            if (method.DeclaringType == typeof(object) || method.IsGenericMethodDefinition)
                continue;

            RequireNoConsolidation(serviceType, method);
            if (implementationType is null || implementationType == serviceType)
                continue;
            if (!method.ReturnType.IsTaskOrValueTask())
                continue;

            // The attribute can be declared on the implementation's method. It's matched the way
            // RpcServiceDef.FindMethod does it: the other compute methods run locally, so they may consolidate.
            var parameterTypes = GetParameterTypes(method);
            foreach (var implementationMethod in implementationType.GetMethods(bindingFlags))
                if (string.Equals(implementationMethod.Name, method.Name, StringComparison.Ordinal)
                    && !implementationMethod.IsGenericMethodDefinition
                    && GetParameterTypes(implementationMethod).SequenceEqual(parameterTypes))
                    RequireNoConsolidation(implementationType, implementationMethod);
        }
        return;

        static IEnumerable<Type> GetParameterTypes(MethodInfo method)
            => method.GetParameters().Select(p => p.ParameterType);

        static void RequireNoConsolidation(Type type, MethodInfo method) {
            var options = ComputedOptions.Get(type, method);
            if (options is { IsConsolidating: true } or { ConsolidationComparerType: not null })
                throw Internal.Errors.ConsolidationOnDistributedServiceMethod(type, method);
        }
    }
}
