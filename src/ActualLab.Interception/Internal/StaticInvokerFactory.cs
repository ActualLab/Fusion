namespace ActualLab.Interception.Internal;

/// <summary>
/// Creates <see cref="ArgumentList"/> invokers from precompiled generic code instead of
/// runtime code generation; <see cref="ArgumentList.GetInvoker"/> tries it first.
/// Proxy keep-code roots its instantiations via <c>ArgumentListCodeKeeper.KeepStatic*Invoker</c>.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "Missing instantiations fall back to runtime codegen")]
[UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Missing instantiations fall back to runtime codegen")]
[UnconditionalSuppressMessage("Trimming", "IL2062", Justification = "Missing instantiations fall back to runtime codegen")]
[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Missing instantiations fall back to runtime codegen")]
[UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "Missing instantiations fall back to runtime codegen")]
[UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "Missing instantiations fall back to runtime codegen")]
public abstract class StaticInvokerFactory
{
    private static readonly Type[] FuncFactoryTypes = [
        typeof(StaticFuncInvokerFactory<,>),
        typeof(StaticFuncInvokerFactory<,,>),
        typeof(StaticFuncInvokerFactory<,,,>),
        typeof(StaticFuncInvokerFactory<,,,,>),
        typeof(StaticFuncInvokerFactory<,,,,,>),
        typeof(StaticFuncInvokerFactory<,,,,,,>),
        typeof(StaticFuncInvokerFactory<,,,,,,,>),
        typeof(StaticFuncInvokerFactory<,,,,,,,,>),
        typeof(StaticFuncInvokerFactory<,,,,,,,,,>),
        typeof(StaticFuncInvokerFactory<,,,,,,,,,,>),
        typeof(StaticFuncInvokerFactory<,,,,,,,,,,,>),
    ];
    private static readonly Type[] ActionFactoryTypes = [
        typeof(StaticActionInvokerFactory<>),
        typeof(StaticActionInvokerFactory<,>),
        typeof(StaticActionInvokerFactory<,,>),
        typeof(StaticActionInvokerFactory<,,,>),
        typeof(StaticActionInvokerFactory<,,,,>),
        typeof(StaticActionInvokerFactory<,,,,,>),
        typeof(StaticActionInvokerFactory<,,,,,,>),
        typeof(StaticActionInvokerFactory<,,,,,,,>),
        typeof(StaticActionInvokerFactory<,,,,,,,,>),
        typeof(StaticActionInvokerFactory<,,,,,,,,,>),
        typeof(StaticActionInvokerFactory<,,,,,,,,,,>),
    ];
    private static readonly Type[] FuncTypes = [
        typeof(Func<,>),
        typeof(Func<,,>),
        typeof(Func<,,,>),
        typeof(Func<,,,,>),
        typeof(Func<,,,,,>),
        typeof(Func<,,,,,,>),
        typeof(Func<,,,,,,,>),
        typeof(Func<,,,,,,,,>),
        typeof(Func<,,,,,,,,,>),
        typeof(Func<,,,,,,,,,,>),
        typeof(Func<,,,,,,,,,,,>),
    ];
    private static readonly Type[] ActionTypes = [
        typeof(Action<>),
        typeof(Action<,>),
        typeof(Action<,,>),
        typeof(Action<,,,>),
        typeof(Action<,,,,>),
        typeof(Action<,,,,,>),
        typeof(Action<,,,,,,>),
        typeof(Action<,,,,,,,>),
        typeof(Action<,,,,,,,,>),
        typeof(Action<,,,,,,,,,>),
        typeof(Action<,,,,,,,,,,>),
    ];

    public abstract Func<object?, ArgumentList, object?> Create(Delegate untypedMethod);

    // Returns null for methods it can't call through a typed open-instance delegate
    // (static methods, value-type targets, by-ref or by-ref-like parameters)
    // and for instantiations NativeAOT doesn't have
    public static Func<object?, ArgumentList, object?>? TryCreate(MethodInfo method)
    {
        if (method.IsStatic || method.ContainsGenericParameters)
            return null;

        var targetType = method.DeclaringType;
        if (targetType is null || targetType.IsValueType)
            return null;

        var parameters = method.GetParameters();
        var itemCount = parameters.Length;
        if (itemCount > ArgumentList.MaxItemCount)
            return null;

        var returnType = method.ReturnType;
        var hasResult = returnType != typeof(void);
        if (hasResult && !IsValidTypeArgument(returnType))
            return null;

        var typeArgs = new Type[1 + itemCount + (hasResult ? 1 : 0)];
        typeArgs[0] = targetType;
        for (var i = 0; i < itemCount; i++) {
            var parameterType = parameters[i].ParameterType;
            if (!IsValidTypeArgument(parameterType))
                return null;

            typeArgs[1 + i] = parameterType;
        }
        if (hasResult)
            typeArgs[^1] = returnType;

        try {
            var delegateType = (hasResult ? FuncTypes : ActionTypes)[itemCount].MakeGenericType(typeArgs);
            var factoryType = (hasResult ? FuncFactoryTypes : ActionFactoryTypes)[itemCount].MakeGenericType(typeArgs);
            var typedMethod = method.CreateDelegate(delegateType);
            var factory = (StaticInvokerFactory)Activator.CreateInstance(factoryType)!;
            return factory.Create(typedMethod);
        }
        catch (Exception) {
            return null;
        }
    }

    // Private methods

    private static bool IsValidTypeArgument(Type type)
#if NETSTANDARD2_0
        => !(type.IsByRef || type.IsPointer); // MakeGenericType rejects by-ref-like types
#else
        => !(type.IsByRef || type.IsPointer || type.IsByRefLike);
#endif
}
