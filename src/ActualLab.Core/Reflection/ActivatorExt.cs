using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection.Emit;
using ActualLab.Internal;
using ActualLab.OS;
#if NETSTANDARD2_0
using System.Runtime.ExceptionServices;
#endif

namespace ActualLab.Reflection;

/// <summary>
/// Extension methods for creating instances via cached constructor delegates,
/// supporting both dynamic methods and expression tree codegen.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "We assume all used constructors are preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "We assume all used constructors are preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2080", Justification = "We assume all used constructors are preserved")]
[UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume all used constructors are preserved")]
public static class ActivatorExt
{
    // The number of CreateInstance calls per constructor made via reflection before its delegate is built:
    // most constructors run a few times at most, and building a delegate costs as much as 100+ of such calls.
    // Mobile: JIT is much slower on Android, and there is no JIT on iOS, so a delegate doesn't help there.
    public static int ConstructorDelegateThreshold = OSInfo.IsAndroid || OSInfo.IsIOS ? 512 : 128;

#if NET8_0_OR_GREATER
    private static readonly bool MustCreateConstructorInvokerPerCall = Environment.Version.Major < 12;
#endif
    private static readonly ConcurrentDictionary<object, ConstructorEntry> Ctor0Cache = new();
    private static readonly ConcurrentDictionary<(object, object), ConstructorEntry> Ctor1Cache = new();
    private static readonly ConcurrentDictionary<(object, object, object), ConstructorEntry> Ctor2Cache = new();
    private static readonly ConcurrentDictionary<(object, object, object, object), ConstructorEntry> Ctor3Cache = new();
    private static readonly ConcurrentDictionary<(object, object, object, object, object), ConstructorEntry> Ctor4Cache
        = new();
    private static readonly ConcurrentDictionary<
        (object, object, object, object, object, object), ConstructorEntry> Ctor5Cache = new();

    public static object? GetConstructorDelegate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] this Type type)
        => GetEntry(type).GetOrCreateDelegate();

    public static object? GetConstructorDelegate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        Type argument1)
        => GetEntry(type, argument1).GetOrCreateDelegate();

    public static object? GetConstructorDelegate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        Type argument1, Type argument2)
        => GetEntry(type, argument1, argument2).GetOrCreateDelegate();

    public static object? GetConstructorDelegate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        Type argument1, Type argument2, Type argument3)
        => GetEntry(type, argument1, argument2, argument3).GetOrCreateDelegate();

    public static object? GetConstructorDelegate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        Type argument1, Type argument2, Type argument3, Type argument4)
        => GetEntry(type, argument1, argument2, argument3, argument4).GetOrCreateDelegate();

    public static object? GetConstructorDelegate(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        Type argument1, Type argument2, Type argument3, Type argument4, Type argument5)
        => GetEntry(type, argument1, argument2, argument3, argument4, argument5).GetOrCreateDelegate();

    // Register* methods pre-populate the caches above, so a registered constructor costs
    // a single dictionary lookup and no reflection at all. TResult must be the constructor's
    // exact declaring type rather than any of its base types: GetConstructorDelegate callers
    // cast the result to Func<..., TBase>, which works only via reference-type covariance.

    public static void RegisterConstructorDelegate<TResult>(Func<TResult> ctorDelegate)
        where TResult : class
        => Ctor0Cache[typeof(TResult)] = new(ctorDelegate);

    public static void RegisterConstructorDelegate<TArg1, TResult>(Func<TArg1, TResult> ctorDelegate)
        where TResult : class
        => Ctor1Cache[(typeof(TResult), typeof(TArg1))] = new(ctorDelegate);

    public static void RegisterConstructorDelegate<TArg1, TArg2, TResult>(Func<TArg1, TArg2, TResult> ctorDelegate)
        where TResult : class
        => Ctor2Cache[(typeof(TResult), typeof(TArg1), typeof(TArg2))] = new(ctorDelegate);

    public static void RegisterConstructorDelegate<TArg1, TArg2, TArg3, TResult>(
        Func<TArg1, TArg2, TArg3, TResult> ctorDelegate)
        where TResult : class
        => Ctor3Cache[(typeof(TResult), typeof(TArg1), typeof(TArg2), typeof(TArg3))] = new(ctorDelegate);

    public static void RegisterConstructorDelegate<TArg1, TArg2, TArg3, TArg4, TResult>(
        Func<TArg1, TArg2, TArg3, TArg4, TResult> ctorDelegate)
        where TResult : class
        => Ctor4Cache[
            (typeof(TResult), typeof(TArg1), typeof(TArg2), typeof(TArg3), typeof(TArg4))] = new(ctorDelegate);

    public static void RegisterConstructorDelegate<TArg1, TArg2, TArg3, TArg4, TArg5, TResult>(
        Func<TArg1, TArg2, TArg3, TArg4, TArg5, TResult> ctorDelegate)
        where TResult : class
        => Ctor5Cache[
            (typeof(TResult), typeof(TArg1), typeof(TArg2), typeof(TArg3), typeof(TArg4), typeof(TArg5))]
            = new(ctorDelegate);

    public static object CreateInstance(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors
            | DynamicallyAccessedMemberTypes.NonPublicConstructors)] this Type type)
    {
        // Classes go through ConstructorEntry rather than Activator.CreateInstance(Type):
        // it honors RegisterConstructorDelegate and doesn't wrap constructor exceptions.
        // A value type gets its zeroed default even when it declares a parameterless constructor
        // (C# 10+), which Activator.CreateInstance would run - see ValueTypeConstructorTest.
        if (!type.IsValueType) {
            var entry = GetEntry(type);
            var ctor = entry.TryGetDelegate();
            if (ctor is null && entry.TryInvoke([]) is { } result)
                return result;

            return ((Func<object>)(ctor ?? entry.GetOrCreateDelegate()!)).Invoke();
        }

#if !NETSTANDARD2_0
        return RuntimeHelpers.GetUninitializedObject(type);
#else
        return FormatterServices.GetUninitializedObject(type);
#endif
    }

    public static object CreateInstance<T1>(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        T1 argument1)
    {
        var entry = GetEntry(type, typeof(T1));
        var ctor = entry.TryGetDelegate();
        if (ctor is null && entry.TryInvoke([argument1]) is { } result)
            return result;

        return ((Func<T1, object>)(ctor ?? entry.GetOrCreateDelegate()!)).Invoke(argument1);
    }

    public static object CreateInstance<T1, T2>(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        T1 argument1, T2 argument2)
    {
        var entry = GetEntry(type, typeof(T1), typeof(T2));
        var ctor = entry.TryGetDelegate();
        if (ctor is null && entry.TryInvoke([argument1, argument2]) is { } result)
            return result;

        return ((Func<T1, T2, object>)(ctor ?? entry.GetOrCreateDelegate()!)).Invoke(argument1, argument2);
    }

    public static object CreateInstance<T1, T2, T3>(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        T1 argument1, T2 argument2, T3 argument3)
    {
        var entry = GetEntry(type, typeof(T1), typeof(T2), typeof(T3));
        var ctor = entry.TryGetDelegate();
        if (ctor is null && entry.TryInvoke([argument1, argument2, argument3]) is { } result)
            return result;

        return ((Func<T1, T2, T3, object>)(ctor ?? entry.GetOrCreateDelegate()!))
            .Invoke(argument1, argument2, argument3);
    }

    public static object CreateInstance<T1, T2, T3, T4>(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        T1 argument1, T2 argument2, T3 argument3, T4 argument4)
    {
        var entry = GetEntry(type, typeof(T1), typeof(T2), typeof(T3), typeof(T4));
        var ctor = entry.TryGetDelegate();
        if (ctor is null && entry.TryInvoke([argument1, argument2, argument3, argument4]) is { } result)
            return result;

        return ((Func<T1, T2, T3, T4, object>)(ctor ?? entry.GetOrCreateDelegate()!))
            .Invoke(argument1, argument2, argument3, argument4);
    }

    public static object CreateInstance<T1, T2, T3, T4, T5>(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] this Type type,
        T1 argument1, T2 argument2, T3 argument3, T4 argument4, T5 argument5)
    {
        var entry = GetEntry(type, typeof(T1), typeof(T2), typeof(T3), typeof(T4), typeof(T5));
        var ctor = entry.TryGetDelegate();
        if (ctor is null && entry.TryInvoke([argument1, argument2, argument3, argument4, argument5]) is { } result)
            return result;

        return ((Func<T1, T2, T3, T4, T5, object>)(ctor ?? entry.GetOrCreateDelegate()!))
            .Invoke(argument1, argument2, argument3, argument4, argument5);
    }

    public static Delegate? CreateConstructorDelegate(ConstructorInfo? ctor, params Type[] argumentTypes)
    {
        if (ctor is null)
            return null;

        RuntimeCodegen.OnCreateDelegate?.Invoke(ctor, argumentTypes);
        return RuntimeCodegen.Mode == RuntimeCodegenMode.DynamicMethods
            ? CreateConstructorDelegateDM(ctor, argumentTypes)
            : CreateConstructorDelegateET(ctor, argumentTypes);
    }

    // Private methods

    private static ConstructorEntry GetEntry(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type type)
        => Ctor0Cache.GetOrAdd(
            type,
            static key => new ConstructorEntry((Type)key, Type.EmptyTypes));

    private static ConstructorEntry GetEntry(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        Type argument1)
        => Ctor1Cache.GetOrAdd(
            (type, argument1),
            static key => new ConstructorEntry((Type)key.Item1, [(Type)key.Item2]));

    private static ConstructorEntry GetEntry(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        Type argument1, Type argument2)
        => Ctor2Cache.GetOrAdd(
            (type, argument1, argument2),
            static key => new ConstructorEntry((Type)key.Item1, [(Type)key.Item2, (Type)key.Item3]));

    private static ConstructorEntry GetEntry(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        Type argument1, Type argument2, Type argument3)
        => Ctor3Cache.GetOrAdd(
            (type, argument1, argument2, argument3),
            static key => new ConstructorEntry((Type)key.Item1, [(Type)key.Item2, (Type)key.Item3, (Type)key.Item4]));

    private static ConstructorEntry GetEntry(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        Type argument1, Type argument2, Type argument3, Type argument4)
        => Ctor4Cache.GetOrAdd(
            (type, argument1, argument2, argument3, argument4),
            static key => new ConstructorEntry((Type)key.Item1, [
                (Type)key.Item2, (Type)key.Item3, (Type)key.Item4, (Type)key.Item5,
            ]));

    private static ConstructorEntry GetEntry(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        Type argument1, Type argument2, Type argument3, Type argument4, Type argument5)
        => Ctor5Cache.GetOrAdd(
            (type, argument1, argument2, argument3, argument4, argument5),
            static key => new ConstructorEntry((Type)key.Item1, [
                (Type)key.Item2, (Type)key.Item3, (Type)key.Item4, (Type)key.Item5, (Type)key.Item6,
            ]));

    private static Delegate CreateConstructorDelegateDM(ConstructorInfo ctor, params Type[] argumentTypes)
    {
        var ctorParams = ctor.GetParameters();
        if (ctorParams.Length != argumentTypes.Length)
            throw new ArgumentOutOfRangeException(nameof(argumentTypes),
                "Count of arguments should match the count of constructor paramters.");

        // A value type is boxed here, so the delegate's return type is object rather than the
        // struct: every CreateInstance overload casts to Func<..., object>, which a
        // Func<..., TStruct> can't satisfy - delegate return types are covariant only for
        // reference types. Reference types keep their exact return type, which is what the
        // typed GetConstructorDelegate callers rely on.
        var tResult = ctor.DeclaringType!;
        var tReturn = tResult.IsValueType ? typeof(object) : tResult;

        var m = new DynamicMethod("_Ctor", tReturn, argumentTypes, true);
        var il = m.GetILGenerator();
        for (var i = 0; i < argumentTypes.Length; i++) {
            il.Emit(OpCodes.Ldarg, i);
            il.MaybeEmitCast(argumentTypes[i], ctorParams[i].ParameterType);
        }
        il.Emit(OpCodes.Newobj, ctor);
        if (tResult.IsValueType)
            il.Emit(OpCodes.Box, tResult);
        il.Emit(OpCodes.Ret);
        var tDelegate = FuncExt.GetFuncType(argumentTypes, tReturn);
        return m.CreateDelegate(tDelegate);
    }

    private static Delegate CreateConstructorDelegateET(ConstructorInfo ctor, params Type[] argumentTypes)
    {
        var ctorParams = ctor.GetParameters();
        if (ctorParams.Length != argumentTypes.Length)
            throw new ArgumentOutOfRangeException(nameof(argumentTypes),
                "Count of arguments should match the count of constructor paramters.");

        var parameters = new ParameterExpression[argumentTypes.Length];
        var callParameters = new Expression[argumentTypes.Length];
        for (var i = 0; i < argumentTypes.Length; i++) {
            parameters[i] = Expression.Parameter(argumentTypes[i]);
            callParameters[i] = ExpressionExt.MaybeConvert(parameters[i], ctorParams[i].ParameterType);
        }
        // Boxed for the same reason as in CreateConstructorDelegateDM
        var tResult = ctor.DeclaringType!;
        Expression body = Expression.New(ctor, callParameters);
        if (tResult.IsValueType)
            body = Expression.Convert(body, typeof(object));

        return Expression
            // ReSharper disable once CoVariantArrayConversion
            .Lambda(body, parameters)
            .Compile(preferInterpretation: RuntimeCodegen.Mode == RuntimeCodegenMode.InterpretedExpressions);
    }

    // Nested types

    /// <summary>
    /// Invokes a constructor via reflection for its first calls, and builds its delegate once
    /// <see cref="ConstructorDelegateThreshold"/> is exceeded, or the delegate is requested explicitly.
    /// </summary>
    private sealed class ConstructorEntry
    {
        private readonly Type? _type;
        private readonly Type[] _argumentTypes = [];
        private readonly ConstructorInfo? _ctor;
        private readonly bool _canInvoke;
        private Delegate? _delegate;
#if NET8_0_OR_GREATER
        private ConstructorInvoker? _invoker;
#endif
        private int _callCount; // Approximate: losing some of concurrent increments is fine

        public ConstructorEntry(Delegate ctorDelegate)
            => _delegate = ctorDelegate;

        public ConstructorEntry(Type type, Type[] argumentTypes)
        {
            _type = type;
            _argumentTypes = argumentTypes;
            _ctor = type.GetConstructor(argumentTypes);
            _canInvoke = _ctor is not null && CanInvoke(_ctor, argumentTypes);
        }

        public Delegate? GetOrCreateDelegate()
        {
            if (_delegate is { } existing)
                return existing;

            var ctorDelegate = CreateConstructorDelegate(_ctor, _argumentTypes);
            return Interlocked.CompareExchange(ref _delegate, ctorDelegate, null) ?? ctorDelegate;
        }

        // Null means the caller should use TryInvoke
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Delegate? TryGetDelegate()
            => _delegate ?? TryGetDelegateSlow();

        // Null means the caller should use the delegate
        public object? TryInvoke(object?[] arguments)
        {
            if (_ctor is null)
                throw Errors.ConstructorNotFound(_type!, _argumentTypes);
            // Reflection replaces Type.Missing with the parameter's default value, but the delegate doesn't
            foreach (var argument in arguments)
                if (ReferenceEquals(argument, Type.Missing))
                    return null;

#if NET8_0_OR_GREATER
            // Nothing can be emitted without dynamic code support, so the invoker can be reused there
            if (!RuntimeFeature.IsDynamicCodeSupported)
                return (_invoker ??= ConstructorInvoker.Create(_ctor)).Invoke(arguments.AsSpan());
            // A new invoker per call is intentional: ConstructorInfo.Invoke and a reused invoker emit
            // and JIT a dynamic method on their second call, i.e. exactly what we're trying to avoid here.
            // .NET 12 is going to reverse this: see IntrinsicInvokeHelper in dotnet/runtime.
            if (MustCreateConstructorInvokerPerCall)
                return ConstructorInvoker.Create(_ctor).Invoke(arguments.AsSpan());
#endif
#if NETSTANDARD2_0
            try {
                return _ctor.Invoke(arguments);
            }
            catch (TargetInvocationException e) when (e.InnerException is { } error) {
                ExceptionDispatchInfo.Capture(error).Throw();
                throw; // Never reached
            }
#else
            return _ctor.Invoke(BindingFlags.DoNotWrapExceptions, null, arguments, null);
#endif
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private Delegate? TryGetDelegateSlow()
        {
            if (!_canInvoke)
                return GetOrCreateDelegate();

            // With a debugger attached, a new ConstructorInvoker emits on its first call
            if (Debugger.IsAttached)
                return GetOrCreateDelegate();
#if NET8_0_OR_GREATER
            // Reflection is at least as fast as an interpreted delegate there, so it's never worth building one
            if (RuntimeCodegen.Mode == RuntimeCodegenMode.InterpretedExpressions)
                return null;
#endif

            if (_callCount >= ConstructorDelegateThreshold)
                return GetOrCreateDelegate();

            _callCount++;
            return null;
        }

        // Reflection converts arguments by its own rules (e.g. it widens numbers), so it's used only for
        // exact matches and upcasts to reference types, where it does the same as the delegate.
        private static bool CanInvoke(ConstructorInfo ctor, Type[] argumentTypes)
        {
            var parameters = ctor.GetParameters();
            for (var i = 0; i < parameters.Length; i++) {
                var parameterType = parameters[i].ParameterType;
                if (parameterType != argumentTypes[i]
                    && (parameterType.IsValueType || !parameterType.IsAssignableFrom(argumentTypes[i])))
                    return false;
            }
            return true;
        }
    }
}
