using MessagePack;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// A MessagePack formatter factory that serves the [MessagePackObject] / [DataContract] types
/// <see cref="TypeFilter"/> accepts with <see cref="StringKeyObjectMessagePackFormatter{TWriteBuffer,TReadBuffer,T}"/>,
/// which writes their members by name as a string-keyed map. It requires dynamic code.
/// </summary>
public sealed class StringKeyMessagePackFormatterFactory : MessagePackFormatterFactory
{
    private static readonly ConcurrentDictionary<Assembly, bool> IsFrameworkAssemblyCache = new();

    public static readonly StringKeyMessagePackFormatterFactory Instance = new();

    // ActualLab's own types (the ones in assemblies marked with "ActualLab.Framework" metadata) keep
    // their [Key(N)] layout: e.g. RPC system calls carry them, and every peer reads them the same way
    public static Func<Type, bool> TypeFilter { get; set; } = static type => !IsFrameworkAssembly(type.Assembly);

    private StringKeyMessagePackFormatterFactory()
    { }

    public static bool IsFrameworkAssembly(Assembly assembly)
        => IsFrameworkAssemblyCache.GetOrAdd(assembly, static a => a
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(x => string.Equals(x.Key, "ActualLab.Framework", StringComparison.Ordinal)));

#if NET9_0_OR_GREATER
    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
        => CreateFormatter(typeof(TWriteBuffer), typeof(TReadBuffer), type);
#endif

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume serializable types are fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "We assume serializable types are fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "We assume serializable types are fully preserved")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Keyed MessagePack formats require dynamic code")]
    public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
    {
        if (!IsKeyed(valueType))
            return null;

        var formatterType = typeof(StringKeyObjectMessagePackFormatter<,,>)
            .MakeGenericType(writeBufferType, readBufferType, valueType);
        return Activator.CreateInstance(formatterType);
    }

    // Private methods

    private static bool IsKeyed(Type type)
    {
        if (type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition || type.IsPrimitive || type.IsEnum)
            return false;
        // Types with a formatter of their own keep it: ActualLab's types without [MessagePackObject]
        // (Option<T>, ApiArray<T>, ...) have one registered with MessagePack
        if (type.IsDefined(typeof(MessagePackFormatterAttribute), false))
            return false;
        var isMessagePackObject = type.IsDefined(typeof(MessagePackObjectAttribute), false);
        if (!isMessagePackObject && !type.IsDefined(typeof(DataContractAttribute), false))
            return false;
        if (!isMessagePackObject && IsFrameworkAssembly(type.Assembly))
            return false;

        return TypeFilter.Invoke(type);
    }
}
