using System.Linq.Expressions;
using System.Reflection.Emit;
using ActualLab.Interception.Internal;
using ActualLab.OS;

namespace ActualLab.Interception;

#pragma warning disable CA1721

/// <summary>
/// An immutable list of arguments for an intercepted method call, supporting
/// typed access, serialization, and dynamic invoker generation.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume ArgumentList code is preserved")]
public abstract partial record ArgumentList
{
    protected static readonly ConcurrentDictionary<
        (ArgumentListType, MethodInfo),
        LazySlim<(ArgumentListType, MethodInfo), Func<object?, ArgumentList, object?>>> InvokerCache
        = new(HardwareInfo.ProcessorCountPo2, 131);

    public static readonly bool UseGenerics
        = InterceptionFeatures.ArgumentListAllowGenerics
            && RuntimeCodegen.Mode == RuntimeCodegenMode.DynamicMethods
            && !OSInfo.IsAnyClient;
    // When false, GetInvoker tries StaticInvokerFactory first: static invokers are slower than emitted ones,
    // but they need no JIT, and without DynamicMethods the alternative is the expression interpreter.
    // Changing it affects only the invokers created later.
    public static bool PreferDynamicInvokers { get; set; }
        = RuntimeCodegen.Mode == RuntimeCodegenMode.DynamicMethods && !OSInfo.IsAnyClient;

    public static readonly ArgumentList Empty = new ArgumentList0();

    public abstract ArgumentListType Type { get; }
    public abstract int Length { get; }

    public abstract ArgumentList Duplicate();

    public virtual object?[] ToArray() => [];
    public virtual object?[] ToArray(int skipIndex) => [];

    public virtual Type?[]? GetNonDefaultItemTypes()
        => null;

    public virtual Type? GetType(int index)
        => null;
    public virtual T Get<T>(int index)
        => throw new ArgumentOutOfRangeException(nameof(index));
    public virtual object? GetUntyped(int index)
        => throw new ArgumentOutOfRangeException(nameof(index));

    // Virtual non-generic method for frequent operation
    [MethodImpl(MethodImplOptions.NoInlining)]
    public virtual CancellationToken GetCancellationToken(int index)
        => default;

    public virtual void Set<T>(int index, T value)
         => throw new ArgumentOutOfRangeException(nameof(index));
    public virtual void SetUntyped(int index, object? value)
         => throw new ArgumentOutOfRangeException(nameof(index));

    // Virtual non-generic method for frequent operation
    [MethodImpl(MethodImplOptions.NoInlining)]
    public virtual void SetCancellationToken(int index, CancellationToken item)
    { }

    public virtual void SetFrom(ArgumentList other)
    { }

    public abstract Func<object?, ArgumentList, object?> GetInvoker(MethodInfo method);

    public abstract void Read(ArgumentListReader reader);
    public abstract void Write(ArgumentListWriter writer);

    // Equality

    public abstract bool Equals(ArgumentList? other, int skipIndex);
    public abstract int GetHashCode(int skipIndex);
}

/// <summary>
/// An <see cref="ArgumentList"/> with zero arguments.
/// </summary>
public sealed record ArgumentList0 : ArgumentList
{
    private static ArgumentListType? _cachedType;
    // ReSharper disable once InconsistentNaming
    private static ArgumentListType _type => _cachedType ??= ArgumentListType.Get(false);

    public override int Length => 0;
    public override ArgumentListType Type => _cachedType ??= ArgumentListType.Get(false);

    public override string ToString() => "()";

    public override ArgumentList Duplicate()
        => new ArgumentList0();

    [UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume ArgumentList code is preserved")]
    public override Func<object?, ArgumentList, object?> GetInvoker(MethodInfo method)
        => InvokerCache.GetOrAdd(
            (_type, method),
            RuntimeCodegen.Mode == RuntimeCodegenMode.DynamicMethods
            ? static key => { // Dynamic methods
                var (def, method1) = key;
                if (method1.GetParameters().Length != 0)
                    throw new ArgumentOutOfRangeException(nameof(method));
                if (!PreferDynamicInvokers && StaticInvokerFactory.TryCreate(method1) is { } staticInvoker)
                    return staticInvoker;

                var declaringType = method1.DeclaringType!;
                var m = new DynamicMethod("_Invoke",
                    typeof(object),
                    [typeof(object), typeof(ArgumentList)],
                    true);
                var il = m.GetILGenerator();

                // Cast ArgumentList to its actual type
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Castclass, def.ListType);
                il.Emit(OpCodes.Pop);

                // Unbox target
                if (!method1.IsStatic) {
                    il.Emit(OpCodes.Ldarg_0);
                    il.EmitLoadInstance(declaringType);
                }

                // Call method
                il.EmitCall(method1);

                // Box return type
                if (method1.ReturnType == typeof(void))
                    il.Emit(OpCodes.Ldnull);
                else if (method1.ReturnType.IsValueType)
                    il.Emit(OpCodes.Box, method1.ReturnType);
                il.Emit(OpCodes.Ret);
                return (Func<object?, ArgumentList, object?>)m.CreateDelegate(typeof(Func<object, ArgumentList, object?>));
            }
            : static key => { // Expressions
                var (def, method1) = key;
                if (method1.GetParameters().Length != 0)
                    throw new ArgumentOutOfRangeException(nameof(method));
                if (!PreferDynamicInvokers && StaticInvokerFactory.TryCreate(method1) is { } staticInvoker)
                    return staticInvoker;

                var pSource = Expression.Parameter(typeof(object), "source");
                var pList = Expression.Parameter(typeof(ArgumentList), "list");
                var vList = Expression.Variable(def.ListType, "l");
                var eBody = Expression.Block(
                    new[] { vList },
                    [
                        Expression.Assign(vList, Expression.Convert(pList, def.ListType)),
                        ExpressionExt.ConvertToObject(
                            Expression.Call(method1.IsStatic
                                ? null
                                : ExpressionExt.MaybeConvert(pSource, method1.DeclaringType!),
                                method1))
                    ]);
                return (Func<object?, ArgumentList, object?>)Expression
                    .Lambda(eBody, pSource, pList)
                    .Compile(preferInterpretation: RuntimeCodegen.Mode == RuntimeCodegenMode.InterpretedExpressions);
            }
        );

    // Read & Write

    public override void Read(ArgumentListReader reader)
    { }

    public override void Write(ArgumentListWriter writer)
    { }

    // Equality

    public bool Equals(ArgumentList0? other)
        => !ReferenceEquals(other, null);
    public override bool Equals(ArgumentList? other, int skipIndex)
        => other?.GetType() == typeof(ArgumentList0);

    public override int GetHashCode() => 1;
    public override int GetHashCode(int skipIndex) => 1;
}
