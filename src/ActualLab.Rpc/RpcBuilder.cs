using Microsoft.Extensions.DependencyInjection.Extensions;
using ActualLab.Rpc.Clients;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Internal;
using ActualLab.Rpc.Middlewares;

namespace ActualLab.Rpc;

/// <summary>
/// Fluent builder for registering and configuring RPC services in a DI container.
/// </summary>
public readonly struct RpcBuilder
{
    public IServiceCollection Services { get; }
    public RpcConfiguration Configuration { get; }
    public RpcWireFormatConfiguration WireFormats => Configuration.WireFormats;
    public RpcServiceMode DefaultServiceMode { get; }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "CodeKeepers are used only to retain the code")]
    [UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "CodeKeepers are used only to retain the code")]
    static RpcBuilder()
        => RpcModuleInitializer.Touch();

    internal RpcBuilder(
        IServiceCollection services,
        Action<RpcBuilder>? configure,
        RpcServiceMode defaultServiceMode,
        bool saveDefaultServiceMode)
    {
        Services = services;
        if (services.FindInstance<RpcConfiguration>() is { } configuration) {
            DefaultServiceMode = defaultServiceMode.Or(configuration.DefaultServiceMode);
            if (saveDefaultServiceMode)
                configuration.DefaultServiceMode = DefaultServiceMode;

            // Already configured
            Configuration = configuration;
            configure?.Invoke(this);
            return;
        }

        DefaultServiceMode = defaultServiceMode.Or(RpcServiceMode.Server);
        Configuration = configuration = services.AddInstance(new RpcConfiguration());
        if (saveDefaultServiceMode)
            Configuration.DefaultServiceMode = DefaultServiceMode;

        // HostId & clocks
        services.AddSingleton(_ => new HostId());
        services.TryAddSingleton(_ => MomentClockSet.Default);
        services.AddSingleton(c => c.GetRequiredService<MomentClockSet>().SystemClock);

        // Options
        services.AddSingleton(_ => RpcRegistryOptions.Default);
        services.AddSingleton(_ => RpcPeerOptions.Default);
        services.AddSingleton(_ => RpcInboundCallOptions.Default);
        services.AddSingleton(_ => RpcOutboundCallOptions.Default);
        services.AddSingleton(_ => RpcWebSocketClientOptions.Default);
#if NET5_0_OR_GREATER
        services.AddSingleton(_ => RpcHttpClientOptions.Default);
#endif
        services.AddSingleton(_ => RpcDiagnosticsOptions.Default);
        services.AddSingleton(_ => RpcInterceptor.Options.Default);
        services.AddSingleton(_ => RpcLimits.Default);

        // Core services
        services.AddSingleton(c => new RpcHub(c));
        services.AddSingleton(c => new RpcServiceRegistry(c));
        services.AddTransient(_ => new RpcInboundCallTracker());
        services.AddTransient(_ => new RpcOutboundCallTracker());
        services.AddTransient(_ => new RpcRemoteObjectTracker());
        services.AddTransient(_ => new RpcSharedObjectTracker());
        services.AddSingleton(c => new RpcClientPeerReconnectDelayer(c));

        // System services
        AddServerAndClient(typeof(IRpcSystemCalls), typeof(RpcSystemCalls), RpcSystemCalls.Name);
        services.AddSingleton(c => new RpcSystemCallSender(c));

        // Middlewares
        AddMiddleware(_ => new RpcArgumentNullabilityValidator());
        AddMiddleware(_ => new RpcRouteValidator());

        // Wire formats
        services.AddSingleton(_ => new RpcWireFormatResolver(configuration.WireFormats));

        // And finally, invoke the configuration action
        configure?.Invoke(this);
    }

    // WithXxx

    public RpcBuilder WithServiceMode(
        RpcServiceMode serviceMode,
        bool makeDefault = false)
        => new(Services, null, serviceMode, makeDefault);

    // Wire formats

    public RpcBuilder ConfigureWireFormats(Action<RpcWireFormatConfiguration> configure)
    {
        configure.Invoke(Configuration.WireFormats);
        return this;
    }

    // WebSocket client

    public RpcBuilder AddWebSocketClient(Uri hostUri)
        => AddWebSocketClient(_ => hostUri.ToString());

    public RpcBuilder AddWebSocketClient(string hostNameOrUrl)
        => AddWebSocketClient(_ => hostNameOrUrl);

    public RpcBuilder AddWebSocketClient(Func<IServiceProvider, string> hostUrlResolver)
        => AddWebSocketClient(c => RpcWebSocketClientOptions.Default with {
            HostUrlResolver = _ => hostUrlResolver.Invoke(c),
        });

    public RpcBuilder AddWebSocketClient(Func<IServiceProvider, RpcWebSocketClientOptions>? optionsFactory = null)
    {
        var services = Services;
        services.AddSingleton(optionsFactory, _ => RpcWebSocketClientOptions.Default);
        if (services.HasService<RpcWebSocketClient>())
            return this;

        services.AddSingleton(c => new RpcWebSocketClient(c));
        services.AddAlias<RpcClient, RpcWebSocketClient>();
        return this;
    }

#if NET5_0_OR_GREATER

    // HTTP client

    public RpcBuilder AddHttpClient(Uri hostUri)
        => AddHttpClient(_ => hostUri.ToString());

    public RpcBuilder AddHttpClient(string hostNameOrUrl)
        => AddHttpClient(_ => hostNameOrUrl);

    public RpcBuilder AddHttpClient(Func<IServiceProvider, string> hostUrlResolver)
        => AddHttpClient(c => RpcHttpClientOptions.Default with {
            HostUrlResolver = _ => hostUrlResolver.Invoke(c),
        });

    public RpcBuilder AddHttpClient(Func<IServiceProvider, RpcHttpClientOptions>? optionsFactory = null)
    {
        var services = Services;
        services.AddSingleton(optionsFactory, _ => RpcHttpClientOptions.Default);
        if (services.HasService<RpcHttpClient>())
            return this;

        services.AddSingleton(c => new RpcHttpClient(c));
        services.AddAlias<RpcClient, RpcHttpClient>();
        return this;
    }

#endif

    // AddService & its specific variants

    public RpcBuilder AddService<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService>
        (RpcServiceMode mode = default, string name = "")
        where TService : class, IRpcService
        => AddService(typeof(TService), mode, name);
    public RpcBuilder AddService<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TImplementation>
        (RpcServiceMode mode = default, string name = "")
        where TService : class, IRpcService
        where TImplementation : class, TService
        => AddService(typeof(TService), typeof(TImplementation), mode, name);
    public RpcBuilder AddService(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        RpcServiceMode mode = default, string name = "")
        => AddService(serviceType, serviceType, mode, name);
    public RpcBuilder AddService(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType,
        RpcServiceMode mode = default, string name = "")
    {
        mode = mode.Or(DefaultServiceMode);
        return mode switch {
            RpcServiceMode.Local => AddLocalService(serviceType, implementationType),
            RpcServiceMode.Client => AddClient(serviceType, name),
            RpcServiceMode.Server => AddServer(serviceType, implementationType, name),
            RpcServiceMode.Distributed => AddDistributedService(serviceType, implementationType, name),
            RpcServiceMode.ServerAndClient => AddServerAndClient(serviceType, implementationType, name),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
    }

    public RpcBuilder AddLocalService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService>()
        where TService : class, IRpcService
        => AddLocalService(typeof(TService));
    public RpcBuilder AddLocalService<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TImplementation>()
        where TService : class, IRpcService
        where TImplementation : class, TService
        => AddLocalService(typeof(TService), typeof(TImplementation));
    public RpcBuilder AddLocalService([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType)
        => AddLocalService(serviceType, serviceType);
    public RpcBuilder AddLocalService(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType)
    {
        // DI container:
        // - TImplementation is a singleton
        // - IService as its alias, if IService != TImplementation
        // RPC:
        // - no configuration changes

        if (!serviceType.IsAssignableFrom(implementationType))
            throw ActualLab.Internal.Errors.MustBeAssignableTo(implementationType, serviceType, nameof(implementationType));
        if (!implementationType.IsClass)
            throw ActualLab.Internal.Errors.MustBeClass(implementationType, nameof(implementationType));

        Services.AddSingleton(implementationType);
        if (serviceType != implementationType)
            Services.AddAlias(serviceType, implementationType);
        return this;
    }

    public RpcBuilder AddClient<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService>
        (string name = "")
        where TService : class, IRpcService
        => AddClient(typeof(TService), name);
    public RpcBuilder AddClient(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        string name = "")
    {
        Configure(serviceType, tryGetExisting: false)
            .HasName(name)
            .IsClient()
            .Inject();
        return this;
    }

    public RpcBuilder AddServer<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService>
        (string name = "")
        where TService : class, IRpcService
        => AddServer(typeof(TService), name);
    public RpcBuilder AddServer<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TImplementation>
        (string name = "")
        where TService : class, IRpcService
        where TImplementation : class, TService
        => AddServer(typeof(TService), typeof(TImplementation), name);
    public RpcBuilder AddServer(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        string name = "")
        => AddServer(serviceType, serviceType, name);
    public RpcBuilder AddServer(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType,
        string name = "")
    {
        Configure(serviceType, tryGetExisting: false)
            .HasName(name)
            .IsServer(implementationType)
            .Inject();
        return this;
    }

    public RpcBuilder AddDistributedService<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TImplementation>
        (string name = "")
        where TService : class, IRpcService
        where TImplementation : class, TService
        => AddDistributedService(typeof(TService), typeof(TImplementation), name);
    public RpcBuilder AddDistributedService(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType,
        string name = "")
    {
        Configure(serviceType, tryGetExisting: false)
            .HasName(name)
            .IsDistributed(implementationType)
            .Inject();
        return this;
    }

    public RpcBuilder AddServerAndClient<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TImplementation>
        (string name = "")
        where TService : class, IRpcService
        where TImplementation : class, TService
        => AddServerAndClient(typeof(TService), typeof(TImplementation), name);
    public RpcBuilder AddServerAndClient(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type implementationType,
        string name = "")
    {
        Configure(serviceType, tryGetExisting: false)
            .HasName(name)
            .IsServer(implementationType)
            .HasClient()
            .Inject();
        return this;
    }

    // More low-level configuration options stuff

    public RpcServiceBuilder Configure<TService>(bool tryGetExisting = true)
        => Configure(typeof(TService), tryGetExisting);

    public RpcServiceBuilder Configure(Type serviceType, bool tryGetExisting = true)
    {
        if (tryGetExisting && Configuration.Services.TryGetValue(serviceType, out var service))
            return service;

        service = new RpcServiceBuilder(this, serviceType);
        Configuration.Services[serviceType] = service;
        return service;
    }

    // Add/Remove IRpcMiddleware

    public RpcBuilder AddMiddleware<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TMiddleware>
        (Func<IServiceProvider, TMiddleware>? factory = null)
        where TMiddleware : class, IRpcMiddleware
        => AddMiddleware(typeof(TMiddleware), factory, mustValidate: false);

    public RpcBuilder AddMiddleware(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type middlewareType,
        Func<IServiceProvider, IRpcMiddleware>? factory = null,
        bool mustValidate = true)
    {
        if (mustValidate && !typeof(IRpcMiddleware).IsAssignableFrom(middlewareType))
            throw ActualLab.Internal.Errors.MustBeAssignableTo<IRpcMiddleware>(middlewareType, nameof(middlewareType));

        var descriptor = factory is not null
            ? ServiceDescriptor.Singleton(typeof(IRpcMiddleware), factory)
            : ServiceDescriptor.Singleton(typeof(IRpcMiddleware), middlewareType);
        Services.TryAddEnumerable(descriptor);
        return this;
    }

    public RpcBuilder RemoveMiddleware<TMiddleware>()
        where TMiddleware : class, IRpcMiddleware
        => RemoveMiddleware(typeof(TMiddleware), mustValidate: false);

    public RpcBuilder RemoveMiddleware(Type middlewareType, bool mustValidate = true)
    {
        if (mustValidate && !typeof(IRpcMiddleware).IsAssignableFrom(middlewareType))
            throw ActualLab.Internal.Errors.MustBeAssignableTo<IRpcMiddleware>(middlewareType, nameof(middlewareType));

        Services.RemoveAll(d => d.ServiceType == typeof(IRpcMiddleware) && GetMiddlewareType(d) == middlewareType);
        return this;

        // The return type of a factory delegate is all we can tell without invoking it
        static Type? GetMiddlewareType(ServiceDescriptor d)
            => d.ImplementationType
                ?? d.ImplementationInstance?.GetType()
                ?? d.ImplementationFactory?.GetType().GenericTypeArguments[1];
    }
}
