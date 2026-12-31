using ActualLab.Plugins.Metadata;

namespace ActualLab.Plugins.Internal;

/// <summary>
/// Provides access to a lazily-created plugin instance by its implementation type.
/// </summary>
public interface IPluginInstanceHandle : IDisposable
{
    public object Instance { get; }
}

/// <summary>
/// Typed version of <see cref="IPluginInstanceHandle"/> for a specific plugin implementation type.
/// </summary>
public interface IPluginInstanceHandle<out TPluginImpl> : IPluginInstanceHandle
    where TPluginImpl : notnull
{
    public new TPluginImpl Instance { get; }
}

/// <summary>
/// Default <see cref="IPluginInstanceHandle{TPluginImpl}"/> that lazily creates and manages the plugin instance.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "We assume plugin types are fully preserved")]
public class PluginInstanceHandle<TPluginImpl> : IPluginInstanceHandle<TPluginImpl>
    where TPluginImpl : notnull
{
    private readonly object _lock = new();
    private Lazy<TPluginImpl>? _lazyInstance;

    public TPluginImpl Instance {
        get {
            if (_lazyInstance is { IsValueCreated: true } lazyInstance)
                return lazyInstance.Value;

            lock (_lock) // Dispose must wait for the running plugin constructor
                return (_lazyInstance ?? throw new ObjectDisposedException(GetType().Name)).Value;
        }
    }

    // ReSharper disable once HeapView.BoxingAllocation
    object IPluginInstanceHandle.Instance => Instance;

    public PluginInstanceHandle(PluginSetInfo plugins,
        IPluginFactory pluginFactory, IEnumerable<IPluginFilter> pluginFilters)
    {
        var pluginType = typeof(TPluginImpl);
        var pluginInfo = plugins.InfoByType.GetValueOrDefault(pluginType);
        if (pluginInfo is null)
            throw Errors.UnknownPluginImplementationType(pluginType);
        if (pluginFilters.Any(f => !f.IsEnabled(pluginInfo)))
            throw Errors.PluginDisabled(pluginType);
        _lazyInstance = new Lazy<TPluginImpl>(
            () => (TPluginImpl) pluginFactory.Create(pluginType)!);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing) return;

        Lazy<TPluginImpl>? lazyInstance;
        lock (_lock) {
            lazyInstance = _lazyInstance;
            _lazyInstance = null;
        }
        if (lazyInstance is { IsValueCreated: true, Value: IDisposable disposable })
            disposable.Dispose();
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
