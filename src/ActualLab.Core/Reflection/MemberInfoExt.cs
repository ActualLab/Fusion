using System.Linq.Expressions;
using System.Reflection.Emit;
using ActualLab.Internal;
using ActualLab.OS;

namespace ActualLab.Reflection;

/// <summary>
/// Extension methods for <see cref="MemberInfo"/> providing cached getter/setter
/// delegate creation for properties and fields.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume all used fields, getters, and setters are preserved")]
public static class MemberInfoExt
{
    // The number of LazyGetter / LazySetter calls made via reflection before the delegate is built:
    // a property accessor delegate costs as much to build as ~160 of such calls, i.e. as a constructor one.
    // Mobile: JIT is much slower on Android, and there is no JIT on iOS, so a delegate doesn't help there.
    public static int AccessorDelegateThreshold = OSInfo.IsAndroid || OSInfo.IsIOS ? 512 : 128;
    // The same for fields: FieldInfo.GetValue / SetValue are only 2-4x slower than a delegate on .NET 9+.
    // Older runtimes use AccessorDelegateThreshold for fields as well.
    public static int FieldAccessorDelegateThreshold = OSInfo.IsAndroid || OSInfo.IsIOS ? 8192 : 2048;

    private static readonly ConcurrentDictionary<(object, object), Delegate> GetterCache
        = new(HardwareInfo.ProcessorCountPo2, 131);
    private static readonly ConcurrentDictionary<(object, object), Delegate> SetterCache
        = new(HardwareInfo.ProcessorCountPo2, 131);
    private static readonly ConcurrentDictionary<(object, object), Delegate> UntypedGetterCache
        = new(HardwareInfo.ProcessorCountPo2, 131);
    private static readonly ConcurrentDictionary<(object, object), Delegate> UntypedSetterCache
        = new(HardwareInfo.ProcessorCountPo2, 131);

    public static Type ReturnType(this MemberInfo memberInfo)
        => memberInfo switch {
            PropertyInfo propertyInfo => propertyInfo.PropertyType,
            FieldInfo fieldInfo => fieldInfo.FieldType,
            MethodInfo methodInfo => methodInfo.ReturnType,
            ConstructorInfo constructorInfo => constructorInfo.DeclaringType!,
            _ => throw Errors.UnexpectedMemberType(memberInfo.ToString()!)
        };

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static LazyGetter<TType, TValue> GetGetter<TType, TValue>(
        this MemberInfo propertyOrField, bool isValueUntyped = false)
        => LazyGetter<TType, TValue>.Get(propertyOrField, isValueUntyped);

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static LazyGetter<object?, TValue> GetGetter<TValue>(
        this MemberInfo propertyOrField, bool isValueUntyped = false)
        => LazyGetter<object?, TValue>.Get(propertyOrField, isValueUntyped);

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static LazyGetter<object?, object?> GetGetter(this MemberInfo propertyOrField)
        => LazyGetter<object?, object?>.Get(propertyOrField, true);

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static LazySetter<TType, TValue> GetSetter<TType, TValue>(
        this MemberInfo propertyOrField, bool isValueUntyped = false)
        => LazySetter<TType, TValue>.Get(propertyOrField, isValueUntyped);

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static LazySetter<object?, TValue> GetSetter<TValue>(
        this MemberInfo propertyOrField, bool isValueUntyped = false)
        => LazySetter<object?, TValue>.Get(propertyOrField, isValueUntyped);

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static LazySetter<object?, object?> GetSetter(this MemberInfo propertyOrField)
        => LazySetter<object?, object?>.Get(propertyOrField, true);

    internal static Delegate GetGetterDelegate(MemberInfo propertyOrField, Type sourceType, bool isValueUntyped)
    {
        var key = (propertyOrField, sourceType);
        return isValueUntyped
            ? UntypedGetterCache.GetOrAdd(key, static key1 => {
                var propertyOrField = (MemberInfo)key1.Item1;
                var sourceType = (Type)key1.Item2;
                var valueType = typeof(object);
                return CreateGetter(sourceType, propertyOrField, valueType);
            })
            : GetterCache.GetOrAdd(key, static key1 => {
                var propertyOrField = (MemberInfo)key1.Item1;
                var sourceType = (Type)key1.Item2;
                var valueType = propertyOrField.ReturnType();
                return CreateGetter(sourceType, propertyOrField, valueType);
            });
    }

    internal static Delegate GetSetterDelegate(MemberInfo propertyOrField, Type sourceType, bool isValueUntyped)
    {
        var key = (propertyOrField, sourceType);
        return isValueUntyped
            ? UntypedSetterCache.GetOrAdd(key, static key1 => {
                var propertyOrField = (MemberInfo)key1.Item1;
                var sourceType = (Type)key1.Item2;
                var valueType = typeof(object);
                return CreateSetter(sourceType, propertyOrField, valueType);
            })
            : SetterCache.GetOrAdd(key, static key1 => {
                var propertyOrField = (MemberInfo)key1.Item1;
                var sourceType = (Type)key1.Item2;
                var valueType = propertyOrField.ReturnType();
                return CreateSetter(sourceType, propertyOrField, valueType);
            });
    }

    internal static bool CanUsePropertyAccessorDelegate(
        MethodInfo accessor, PropertyInfo property, Type sourceType, Type valueType)
        => CanUseAccessorDelegate(
            accessor, property.DeclaringType!, sourceType, valueType, property.PropertyType,
            MustAvoidOpenVirtualDelegates);

    // Private methods

#if NET11_0_OR_GREATER
    /// <summary>
    /// When <c>true</c>, getter/setter delegates are never bound directly to a virtual or interface
    /// accessor, and emitted codegen is used instead.
    /// </summary>
    /// <remarks>
    /// Works around <see href="https://github.com/dotnet/runtime/issues/130840"/>: the CoreCLR
    /// interpreter mis-locates the receiver when dispatching an open-instance delegate over a
    /// virtual/interface method from an R2R-compiled caller, and faults. Apple targets have no JIT,
    /// so the interpreter is the only fallback there. Emitted codegen yields a delegate over a
    /// <see cref="DynamicMethod"/>, which takes a different interpreter path and is unaffected.
    /// Defaults to <c>true</c> only on the affected configurations. The
    /// <see cref="RuntimeFeature.IsDynamicCodeSupported"/> term is a proxy for "the interpreter is
    /// enabled": on Apple targets the macios SDK sets <c>DynamicCodeSupport=false</c> exactly when
    /// neither <c>UseInterpreter</c> nor <c>MtouchInterpreter</c> is set, and with no interpreter
    /// there is no faulting path to avoid - so taking the direct delegate there is both safe and
    /// faster than the emitted fallback.
    /// Settable so the behavior can be exercised on unaffected platforms; changing it does not
    /// invalidate already-cached delegates.
    /// </remarks>
    public static bool MustAvoidOpenVirtualDelegates { get; set; }
        = Environment.Version.Major == 11 // Self-disables on .NET 12+, where the fix is expected
            && RuntimeFeature.IsDynamicCodeSupported
            && (OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst());
#else
    // dotnet/runtime#130840 is .NET 11-only, so this compiles away entirely on every other target.
    private const bool MustAvoidOpenVirtualDelegates = false;
#endif

    // mustAvoidOpenVirtual is passed in rather than read here so the branch stays deterministically
    // testable: callers hand it MustAvoidOpenVirtualDelegates, which the JIT still folds at the call
    // site, so the fast path is unchanged.
    private static bool CanUseAccessorDelegate(
        MethodInfo accessor, Type declaringType, Type sourceType, Type valueType, Type propertyType,
        bool mustAvoidOpenVirtual)
    {
        // Tested first on purpose: on every platform but the affected Apple configurations this is a
        // folded false, so the IsVirtual lookup never runs.
        if (mustAvoidOpenVirtual && accessor.IsVirtual)
            return false;

        return !accessor.IsStatic
            && declaringType.IsAssignableFrom(sourceType)
            && valueType == propertyType;
    }


    private static Delegate CreateSetter(Type sourceType, MemberInfo propertyOrField, Type valueType)
    {
        RuntimeCodegen.OnCreateDelegate?.Invoke(propertyOrField, [sourceType, valueType]);
        return RuntimeCodegen.Mode == RuntimeCodegenMode.DynamicMethods
            ? CreateSetterDM(sourceType, propertyOrField, valueType)
            : CreateSetterET(sourceType, propertyOrField, valueType);
    }

    private static Delegate CreateGetter(Type sourceType, MemberInfo propertyOrField, Type valueType)
    {
        RuntimeCodegen.OnCreateDelegate?.Invoke(propertyOrField, [sourceType, valueType]);
        return RuntimeCodegen.Mode == RuntimeCodegenMode.DynamicMethods
            ? CreateGetterDM(sourceType, propertyOrField, valueType)
            : CreateGetterET(sourceType, propertyOrField, valueType);
    }

    // Dynamic methods-based codegen

    private static Delegate CreateGetterDM(
        Type sourceType,
        MemberInfo propertyOrField,
        Type valueType)
    {
        var funcType = typeof(Func<,>).MakeGenericType(sourceType, valueType);
        var declaringType = propertyOrField.DeclaringType!;
        DynamicMethod m;
        ILGenerator il;
        if (propertyOrField is PropertyInfo pi) {
            var isStatic = pi.GetMethod!.IsStatic;
            if (CanUseAccessorDelegate(pi.GetMethod!, declaringType, sourceType, valueType, pi.PropertyType, MustAvoidOpenVirtualDelegates))
                return pi.GetMethod!.CreateDelegate(funcType);

            m = new DynamicMethod("_Getter", valueType, [sourceType], true);
            il = m.GetILGenerator();
            if (isStatic)
                il.Emit(OpCodes.Call, pi.GetMethod!);
            else {
                il.Emit(OpCodes.Ldarg_0);
                il.MaybeEmitCast(sourceType, declaringType);
                il.Emit(OpCodes.Callvirt, pi.GetMethod!);
            }
        }
        else if (propertyOrField is FieldInfo fi) {
            m = new DynamicMethod("_Getter", valueType, [sourceType], true);
            il = m.GetILGenerator();
            if (fi.IsStatic)
                il.Emit(OpCodes.Ldsfld, fi);
            else {
                il.Emit(OpCodes.Ldarg_0);
                il.MaybeEmitCast(sourceType, declaringType);
                il.Emit(OpCodes.Ldfld, fi);
            }
        }
        else
            throw new ArgumentOutOfRangeException(nameof(propertyOrField));

        il.MaybeEmitCast(propertyOrField.ReturnType(), valueType);
        il.Emit(OpCodes.Ret);
        return m.CreateDelegate(funcType);
    }

    private static Delegate CreateSetterDM(
        Type sourceType,
        MemberInfo propertyOrField,
        Type valueType)
    {
        var funcType = typeof(Action<,>).MakeGenericType(sourceType, valueType);
        var declaringType = propertyOrField.DeclaringType!;
        DynamicMethod m;
        ILGenerator il;
        if (propertyOrField is PropertyInfo pi) {
            var isStatic = pi.SetMethod!.IsStatic;
            if (CanUseAccessorDelegate(pi.SetMethod!, declaringType, sourceType, valueType, pi.PropertyType, MustAvoidOpenVirtualDelegates))
                return pi.SetMethod!.CreateDelegate(funcType);

            m = new DynamicMethod("_Setter", null, [sourceType, valueType], true);
            il = m.GetILGenerator();
            if (isStatic) {
                il.Emit(OpCodes.Ldarg_1);
                il.MaybeEmitCast(valueType, propertyOrField.ReturnType());
                il.Emit(OpCodes.Call, pi.SetMethod!);
            }
            else {
                il.Emit(OpCodes.Ldarg_0);
                il.MaybeEmitCast(sourceType, declaringType);
                il.Emit(OpCodes.Ldarg_1);
                il.MaybeEmitCast(valueType, propertyOrField.ReturnType());
                il.Emit(OpCodes.Callvirt, pi.SetMethod!);
            }
        }
        else if (propertyOrField is FieldInfo fi) {
            m = new DynamicMethod("_Setter", null, [sourceType, valueType], true);
            il = m.GetILGenerator();
            if (fi.IsStatic) {
                il.Emit(OpCodes.Ldarg_1);
                il.MaybeEmitCast(valueType, propertyOrField.ReturnType());
                il.Emit(OpCodes.Stsfld, fi);
            }
            else {
                il.Emit(OpCodes.Ldarg_0);
                il.MaybeEmitCast(sourceType, declaringType);
                il.Emit(OpCodes.Ldarg_1);
                il.MaybeEmitCast(valueType, propertyOrField.ReturnType());
                il.Emit(OpCodes.Stfld, fi);
            }
        }
        else
            throw new ArgumentOutOfRangeException(nameof(propertyOrField));

        il.Emit(OpCodes.Ret);
        return m.CreateDelegate(funcType);
    }

    // Expression trees-based codegen

    private static Delegate CreateGetterET(
        Type sourceType,
        MemberInfo propertyOrField,
        Type valueType)
    {
        var funcType = typeof(Func<,>).MakeGenericType(sourceType, valueType);
        var declaringType = propertyOrField.DeclaringType!;
        var pSource = Expression.Parameter(sourceType);
        if (propertyOrField is PropertyInfo pi) {
            if (CanUseAccessorDelegate(pi.GetMethod!, declaringType, sourceType, valueType, pi.PropertyType, MustAvoidOpenVirtualDelegates))
                return pi.GetMethod!.CreateDelegate(funcType);
        }

        return Expression
            .Lambda(funcType,
                ExpressionExt.MaybeConvert(
                    ExpressionExt.PropertyOrField(pSource, propertyOrField),
                    valueType),
                [pSource])
            .Compile(preferInterpretation: RuntimeCodegen.Mode == RuntimeCodegenMode.InterpretedExpressions);
    }

    private static Delegate CreateSetterET(
        Type sourceType,
        MemberInfo propertyOrField,
        Type valueType)
    {
        var funcType = typeof(Action<,>).MakeGenericType(sourceType, valueType);
        var declaringType = propertyOrField.DeclaringType!;
        var pSource = Expression.Parameter(sourceType);
        var pValue = Expression.Parameter(valueType);
        if (propertyOrField is PropertyInfo pi) {
            if (CanUseAccessorDelegate(pi.SetMethod!, declaringType, sourceType, valueType, pi.PropertyType, MustAvoidOpenVirtualDelegates))
                return pi.SetMethod!.CreateDelegate(funcType);
        }

        return Expression
            .Lambda(funcType,
                Expression.Assign(
                    ExpressionExt.PropertyOrField(pSource, propertyOrField),
                    ExpressionExt.MaybeConvert(pValue, propertyOrField.ReturnType())),
                [pSource, pValue])
            .Compile(preferInterpretation: RuntimeCodegen.Mode == RuntimeCodegenMode.InterpretedExpressions);
    }
}
