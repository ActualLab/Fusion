using ActualLab.OS;

namespace ActualLab;

/// <summary>
/// Provides globally accessible <see cref="ILogger"/> instances via a shared <see cref="ILoggerFactory"/>.
/// </summary>
public static class StaticLog
{
#if NET9_0_OR_GREATER
    private static readonly Lock StaticLock = new();
#else
    private static readonly object StaticLock = new();
#endif
    private static readonly ConcurrentDictionary<object, ILogger> Cache = new(HardwareInfo.ProcessorCountPo2, 131);
    private static ILoggerFactory _factory = NullLoggerFactory.Instance;

    public static ILoggerFactory Factory {
        get => _factory;
        set {
            lock (StaticLock) {
                if (ReferenceEquals(_factory, value))
                    return;

                Volatile.Write(ref _factory, value); // Published to the lock-free getter
                Cache.Clear();
            }
        }
    }

    public static ILogger<T> For<T>()
        => (ILogger<T>)Cache.GetOrAdd(TypedLoggerKey<T>.Value,
            static _ => new Logger<T>(Factory)); // See ILoggerFactory.CreateLogger<T>()

    public static ILogger For(Type type)
        => Cache.GetOrAdd(type.NonProxyType(),
            static key => Factory.CreateLogger((Type)key));

    public static ILogger For(string category)
        => Cache.GetOrAdd(category,
            static key => Factory.CreateLogger((string)key));

    // Nested types

    /// <summary>
    /// The <see cref="Cache"/> key for <see cref="ILogger{T}"/>, which never matches
    /// a <see cref="Type"/> key: these may resolve to an untyped logger.
    /// </summary>
    private static class TypedLoggerKey<T>
    {
        public static readonly object Value = new();
    }
}
