using System.Reflection;
using MessagePack;

namespace ActualLab.Serialization;

/// <summary>
/// Serves the closed uses of the generic types mapped with <see cref="MessagePackGenericFormatterAttribute"/>
/// ahead of every other factory, including MessagePack's generated formatters of generic [MessagePackObject] types,
/// so a mapped type always gets its own formatter. The serialization roots register these uses here.
/// </summary>
public sealed class PrecompiledMessagePackFormatterFactory : MessagePackFormatterFactory
{
    // What validating and creating a mapped formatter reads; .NET 5 has no DynamicallyAccessedMemberTypes.Interfaces
#if NET6_0_OR_GREATER
    internal const DynamicallyAccessedMemberTypes FormatterMembers
        = DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.Interfaces;
#else
    internal const DynamicallyAccessedMemberTypes FormatterMembers
        = DynamicallyAccessedMemberTypes.PublicParameterlessConstructor;
#endif

    // Closes the formatter of a use the roots didn't register with MakeGenericType
    public static readonly PrecompiledMessagePackFormatterFactory Instance = new(mustCloseGenerics: true);
    // Serves only the registered uses: a chain built on it shows what NativeAOT will lack
    public static readonly PrecompiledMessagePackFormatterFactory AotInstance = new(mustCloseGenerics: false);

    private static readonly ConcurrentDictionary<Type, MessagePackFormatterFactory> Factories = new();
    private static readonly ConcurrentDictionary<Type, MessagePackGenericFormatterAttribute?> Mappings = new();
    private static bool _isRunModuleConstructorUnsupported;

    public bool MustCloseGenerics { get; }

    private PrecompiledMessagePackFormatterFactory(bool mustCloseGenerics)
        => MustCloseGenerics = mustCloseGenerics;

    // The first registration of a type wins
    public static void Register<T>(MessagePackFormatterFactory factory)
        => Factories.TryAdd(typeof(T), factory);

#if NET9_0_OR_GREATER
    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
    {
        if (TryGetMapping(type) is not { } mapping)
            return null;

        return TryGetFactory(type) is { } factory
            ? factory.CreateFormatter<TWriteBuffer, TReadBuffer>(type)
            : CloseFormatter(type, typeof(TWriteBuffer), typeof(TReadBuffer), mapping);
    }
#endif

    public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
    {
        if (TryGetMapping(valueType) is not { } mapping)
            return null;

        return TryGetFactory(valueType) is { } factory
            ? factory.CreateFormatter(writeBufferType, readBufferType, valueType)
            : CloseFormatter(valueType, writeBufferType, readBufferType, mapping);
    }

    // Private methods

    private static MessagePackGenericFormatterAttribute? TryGetMapping(Type type)
        => type.IsConstructedGenericType
            ? Mappings.GetOrAdd(type.GetGenericTypeDefinition(), static definition => {
                // Only the assembly declaring the type may map it, so no other assembly is searched.
                // Like the generator: invalid mappings are dropped first, and conflicting ones void each other.
                var mappings = definition.Assembly
                    .GetCustomAttributes<MessagePackGenericFormatterAttribute>()
                    .Where(a => a.Type == definition
                        && a.FormatterType is not null
                        && IsValidMapping(definition, a.FormatterType))
                    .GroupBy(a => a.FormatterType)
                    .ToList();
                return mappings.Count == 1 ? mappings[0].First() : null;
            })
            : null;

    // The structural part of the generator's validation (see SerializationRootsBuilder)
    private static bool IsValidMapping(
        Type definition,
        [DynamicallyAccessedMembers(FormatterMembers)] Type formatterType)
    {
        if (!formatterType.IsGenericTypeDefinition || formatterType.IsAbstract || !formatterType.IsVisible)
            return false;
        if (formatterType.DeclaringType is { IsGenericType: true })
            return false;
        if (definition.DeclaringType is { IsGenericType: true })
            return false;
        if (formatterType.GetConstructor(Type.EmptyTypes) is null)
            return false;

        var parameters = formatterType.GetGenericArguments();
        if (parameters.Length != definition.GetGenericArguments().Length + 2)
            return false;

        return formatterType.GetInterfaces().Any(i
            => i.IsGenericType
            && i.GetGenericTypeDefinition() == typeof(IMessagePackFormatter<,,>)
            && i.GetGenericArguments() is [var writeBufferType, var readBufferType, var valueType]
            && writeBufferType == parameters[0]
            && readBufferType == parameters[1]
            && valueType.IsGenericType
            && valueType.GetGenericTypeDefinition() == definition
            && valueType.GetGenericArguments().SequenceEqual(parameters.Skip(2)));
    }

    private static MessagePackFormatterFactory? TryGetFactory(Type type)
    {
        if (Factories.TryGetValue(type, out var factory))
            return factory;

        // Like MessagePack's SourceGeneratedFormatterFactory: the roots may be in a module that hasn't run yet
        RunModuleInitializers(type);
        return Factories.TryGetValue(type, out factory) ? factory : null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2055",
        Justification = "The attribute preserves the formatter's constructor; its type arguments are the value type's")]
    [UnconditionalSuppressMessage("Trimming", "IL2072",
        Justification = "The attribute preserves the formatter's constructor")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "A failure to close the formatter is reported, and AotInstance never tries")]
    private object CloseFormatter(
        Type valueType, Type writeBufferType, Type readBufferType, MessagePackGenericFormatterAttribute mapping)
    {
        if (MustCloseGenerics) {
            var typeArguments = valueType.GetGenericArguments();
            var formatterTypeArguments = new Type[typeArguments.Length + 2];
            formatterTypeArguments[0] = writeBufferType;
            formatterTypeArguments[1] = readBufferType;
            typeArguments.CopyTo(formatterTypeArguments, 2);
            try {
                return Activator.CreateInstance(mapping.FormatterType.MakeGenericType(formatterTypeArguments))!;
            }
            catch (Exception e) when (e is TypeLoadException or ArgumentException or NotSupportedException
                || e.GetType().Name == "ExecutionEngineException") {
                // Reported below
            }
        }
        // A mapped type has no other formatter with its layout, so it never falls through to the next factory
        throw new MessagePackSerializationException(
            $"No formatter for '{valueType.GetName()}': its generic type is mapped to "
            + $"'{mapping.FormatterType.GetName()}', but no serialization roots registered this use of it. "
            + "Use it in the signatures or serializable types of an assembly "
            + "that defines ACTUALLAB_SERIALIZATION_ROOTS.");
    }

    private static void RunModuleInitializers(Type type)
    {
        if (!Volatile.Read(ref _isRunModuleConstructorUnsupported)) {
            try {
                RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
            }
            catch (Exception e) when (e is not TypeInitializationException) {
                Volatile.Write(ref _isRunModuleConstructorUnsupported, true);
            }
        }
        if (type.IsConstructedGenericType)
            foreach (var typeArgument in type.GetGenericArguments())
                RunModuleInitializers(typeArgument);
        if (type.GetElementType() is { } elementType)
            RunModuleInitializers(elementType);
    }
}
