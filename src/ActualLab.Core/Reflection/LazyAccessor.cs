using System.Diagnostics;
#if NETSTANDARD2_0
using System.Runtime.ExceptionServices;
#endif

namespace ActualLab.Reflection;

/// <summary>
/// The base type of <see cref="LazyGetter{TSource,TValue}"/> and <see cref="LazySetter{TSource,TValue}"/>:
/// accessors that use reflection for their first calls and generate a delegate only once
/// <see cref="MemberInfoExt.AccessorDelegateThreshold"/> or its field counterpart is reached.
/// </summary>
public abstract class LazyAccessor
{
    // FieldInfo.GetValue / SetValue use a cached field offset starting from .NET 9
    private static readonly bool IsFieldReflectionFast = Environment.Version.Major >= 9;

    private readonly bool _canInvoke;
    private int _callCount; // Approximate: losing some of concurrent increments is fine
#if NET8_0_OR_GREATER
    private MethodInvoker? _invoker;
#endif

    private protected readonly FieldInfo? FieldInfo;
    private protected readonly MethodInfo? Method;
    private protected readonly Type? DeclaringType;
    private protected readonly bool IsStatic;
    private protected readonly bool IsDirect;

    // The delegate's method for an accessor wrapping a delegate
    public MemberInfo Member { get; }
    public bool IsValueUntyped { get; }

    private protected LazyAccessor(Delegate @delegate)
    {
        Member = @delegate.Method;
        IsDirect = true;
    }

    private protected LazyAccessor(MemberInfo member, bool isValueUntyped, bool isSetter, Type sourceType)
    {
        Member = member;
        IsValueUntyped = isValueUntyped;
        DeclaringType = member.DeclaringType!;
        var valueType = isValueUntyped ? typeof(object) : member.ReturnType();
        var canInvoke = true;
        if (member is PropertyInfo pi) {
            Method = (isSetter ? pi.SetMethod : pi.GetMethod)
                ?? throw new ArgumentOutOfRangeException(nameof(member));
            IsStatic = Method.IsStatic;
            IsDirect = MemberInfoExt.CanUsePropertyAccessorDelegate(Method, pi, sourceType, valueType);
        }
        else if (member is FieldInfo fi) {
            FieldInfo = fi;
            IsStatic = fi.IsStatic;
            // Reflection reads constants and writes readonly fields, which the delegate may not do
            canInvoke = !fi.IsLiteral && !(isSetter && fi.IsInitOnly);
        }
        else
            throw new ArgumentOutOfRangeException(nameof(member));

        // Reflection dereferences ref-returning members and boxes pointers, but the codegen rejects them
        var memberType = member.ReturnType();
        if (memberType.IsByRef || memberType.IsPointer)
            canInvoke = false;

        if (!IsStatic) {
            // Reflection works with a boxed struct itself, but the delegate works with its copy
            if (sourceType.IsValueType || DeclaringType.IsValueType)
                canInvoke = false;
            // Unrelated types are converted (or rejected) by the codegen's own rules, so its first call decides
            if (!DeclaringType.IsAssignableFrom(sourceType) && !sourceType.IsAssignableFrom(DeclaringType))
                canInvoke = false;
        }
        _canInvoke = canInvoke && !IsDirect;
    }

    // Returns false when the caller should use the delegate
    private protected bool MustUseReflection(object? source)
    {
        if (!_canInvoke)
            return false;
        // Reflection throws different exceptions here
        if (!IsStatic && !DeclaringType!.IsInstanceOfType(source))
            return false;
        // With a debugger attached, a new MethodInvoker emits on its first call (.NET 9+)
        if (FieldInfo is null && Debugger.IsAttached)
            return false;
#if NET8_0_OR_GREATER
        // Reflection is at least as fast as an interpreted delegate there, so it's never worth building one
        if (RuntimeCodegen.Mode == RuntimeCodegenMode.InterpretedExpressions)
            return true;
#endif

        var threshold = FieldInfo is not null && IsFieldReflectionFast
            ? MemberInfoExt.FieldAccessorDelegateThreshold
            : MemberInfoExt.AccessorDelegateThreshold;
        if (_callCount >= threshold)
            return false;

        _callCount++;
        return true;
    }

    // Pre-.NET 8 targets use MethodInfo.Invoke, which emits on its second call on .NET 7+ runtimes
    private protected object? InvokeMethod(object? source, object?[] arguments)
    {
        var target = IsStatic ? null : source;
#if NET8_0_OR_GREATER
        // Nothing can be emitted without dynamic code support, so the invoker can be reused there
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return (_invoker ??= MethodInvoker.Create(Method!)).Invoke(target, arguments.AsSpan());
        if (RuntimeCodegen.MustCreateInvokerPerCall)
            return MethodInvoker.Create(Method!).Invoke(target, arguments.AsSpan());
#endif
#if NETSTANDARD2_0
        try {
            return Method!.Invoke(target, arguments);
        }
        catch (TargetInvocationException e) when (e.InnerException is { } error) {
            ExceptionDispatchInfo.Capture(error).Throw();
            throw; // Never reached
        }
#else
        return Method!.Invoke(target, BindingFlags.DoNotWrapExceptions, null, arguments, null);
#endif
    }
}
