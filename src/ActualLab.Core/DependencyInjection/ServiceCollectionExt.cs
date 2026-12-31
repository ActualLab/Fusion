using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ActualLab.DependencyInjection.Internal;
using ActualLab.Internal;

namespace ActualLab.DependencyInjection;

/// <summary>
/// Extension methods for <see cref="IServiceCollection"/>.
/// </summary>
public static class ServiceCollectionExt
{
    // HasService

    public static bool HasService<TService>(this IServiceCollection services)
        => services.HasService(typeof(TService));
    public static bool HasService(this IServiceCollection services, Type serviceType)
        => services.Any(d => d.ServiceType == serviceType);

    // RemoveAll

    public static IServiceCollection RemoveAll(this IServiceCollection services, Func<ServiceDescriptor, bool> predicate)
    {
        for (var i = services.Count - 1; i >= 0; i--) {
            var service = services[i];
            if (predicate.Invoke(service))
                services.RemoveAt(i);
        }
        return services;
    }

    // Options

    public static IServiceCollection Configure<TOptions>(
        this IServiceCollection services,
        Action<IServiceProvider, string?, TOptions> configureOptions)
        where TOptions : class
    {
        if (services is null)
            throw new ArgumentNullException(nameof(services));
        if (configureOptions is null)
            throw new ArgumentNullException(nameof(configureOptions));

        services.AddOptions();
        services.TryAddSingleton<IConfigureOptions<TOptions>>(
            c => new ConfigureAllNamedOptions<TOptions>(c, configureOptions));
        return services;
    }

    // AddSingleton

    public static IServiceCollection AddSingleton<TService>(
        this IServiceCollection services,
        Func<IServiceProvider, TService>? factory,
        Func<IServiceProvider, TService> defaultFactory)
        where TService : class
    {
        if (factory is not null)
            services.AddSingleton(factory);
        else
            services.TryAddSingleton(defaultFactory);
        return services;
    }

    // AddScopedOrSingleton

    public static IServiceCollection AddScopedOrSingleton<TService>(
        this IServiceCollection services,
        Func<IServiceProvider, bool, TService> factory)
        where TService : class
    {
        services.AddSingleton(c => {
            var lazy = new LazySlim<TService>(() => factory.Invoke(c, false));
            return new ScopedOrSingleton<LazySlim<TService>>.Singleton(c, lazy);
        });
        services.AddScoped(c => {
            var lazy = new LazySlim<TService>(() => factory.Invoke(c, true));
            return new ScopedOrSingleton<LazySlim<TService>>.Scoped(c, lazy);
        });
        services.AddTransient<TService>(static c => {
            var singleton = c.GetRequiredService<ScopedOrSingleton<LazySlim<TService>>.Singleton>();
            var isScoped = !ReferenceEquals(c, singleton.Services);
            var lazy = isScoped
                ? c.GetRequiredService<ScopedOrSingleton<LazySlim<TService>>.Scoped>().Value
                : singleton.Value;
            return lazy.Value;
        });
        return services;
    }

    // AddAlias

    public static IServiceCollection AddAlias<TAlias, TService>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
        where TAlias : class
        where TService : class, TAlias
    {
        var descriptor = new ServiceDescriptor(typeof(TAlias),
            c => c.GetRequiredService<TService>(),
            lifetime);
        services.Add(descriptor);
        return services;
    }

    public static IServiceCollection TryAddAlias<TAlias, TService>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
        where TAlias : class
        where TService : class, TAlias
    {
        var descriptor = new ServiceDescriptor(typeof(TAlias),
            c => c.GetRequiredService<TService>(),
            lifetime);
        services.TryAdd(descriptor);
        return services;
    }

    public static IServiceCollection AddAlias(
        this IServiceCollection services,
        Type aliasType,
        Type serviceType,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
    {
        var descriptor = new ServiceDescriptor(aliasType, c => c.GetRequiredService(serviceType), lifetime);
        services.Add(descriptor);
        return services;
    }

    public static IServiceCollection TryAddAlias(
        this IServiceCollection services,
        Type aliasType,
        Type serviceType,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
    {
        var descriptor = new ServiceDescriptor(aliasType, c => c.GetRequiredService(serviceType), lifetime);
        services.TryAdd(descriptor);
        return services;
    }

    // AddSettings

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static IServiceCollection AddSettings<TSettings>(
        this IServiceCollection services,
        bool mustValidate = true)
        where TSettings : class, new()
        => services.AddSingleton<TSettings>(c => {
            var cfg = c.GetRequiredService<IConfiguration>();
            return cfg.GetSettings<TSettings>(mustValidate);
        });

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static IServiceCollection AddSettings<TSettings>(
        this IServiceCollection services,
        string? sectionName,
        bool mustValidate = true)
        where TSettings : class, new()
        => services.AddSingleton<TSettings>(c => {
            var cfg = c.GetRequiredService<IConfiguration>();
            return cfg.GetSettings<TSettings>(sectionName, mustValidate);
        });

    // FindInstance, AddInstance

    public static T? FindInstance<T>(this IServiceCollection services)
        where T : class
        => services.FindInstance(typeof(T)) as T;

    public static object? FindInstance(this IServiceCollection services, Type type)
    {
        foreach (var d in services) {
            if (d.ServiceType != type)
                continue;
#if NET8_0_OR_GREATER
            if (d is not { Lifetime: ServiceLifetime.Singleton, IsKeyedService: false })
                continue;
#else
            if (d is not { Lifetime: ServiceLifetime.Singleton })
                continue;
#endif

            return d.ImplementationInstance;
        }
        return null;
    }

    public static T FindOrAddInstance<T>(
        this IServiceCollection services, Func<T> instanceFactory, bool addInFront = false)
        where T : class
        => services.FindInstance<T>() ?? services.AddInstance(instanceFactory.Invoke(), addInFront);

    public static T AddInstance<T>(
        this IServiceCollection services, T instance, bool addInFront = false)
        where T : class
    {
        var descriptor = new ServiceDescriptor(typeof(T), instance);
        if (addInFront)
            services.Insert(0, descriptor);
        else
            services.Add(descriptor);
        return instance;
    }

    // ReplaceFactory

    // Wraps the last non-keyed registration of T, i.e., the one that is resolved.
    // If newFactory returns a wrapped instance as is, the container owns it, i.e., disposes it.
    public static IServiceCollection ReplaceFactory<T>(
        this IServiceCollection services,
        Func<IServiceProvider, Func<T>, T> newFactory)
        where T : class
    {
        // Last registration wins, so we need to go backwards
        for (var i = services.Count - 1; i >= 0; i--) {
            var descriptor = services[i];
            if (descriptor.ServiceType != typeof(T))
                continue;
#if NET8_0_OR_GREATER
            if (descriptor.IsKeyedService)
                continue;
#endif

            if (GetFactory(descriptor) is not { } factory)
                continue; // A keyed service on a target framework w/o IsKeyedService

            services[i] = new ServiceDescriptor(
                descriptor.ServiceType,
                c => newFactory.Invoke(c, () => (T)factory.Invoke(c)),
                descriptor.Lifetime);
            return services;
        }

        throw new KeyNotFoundException($"'{typeof(T).GetName()}' service is not registered.");

        static Func<IServiceProvider, object>? GetFactory(ServiceDescriptor descriptor) {
            if (descriptor.ImplementationFactory is { } factory)
                return factory;
            if (descriptor.ImplementationInstance is { } instance)
                return _ => instance;

            // CreateFactory can't be used here: it doesn't support types with multiple suitable constructors
            return descriptor.ImplementationType is { } implementationType
                ? c => ActivatorUtilities.CreateInstance(c, implementationType)
                : null;
        }
    }
}
