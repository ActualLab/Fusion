namespace ActualLab.Reflection;

/// <summary>
/// A getter that reads the member via reflection until its call count reaches the threshold,
/// and via the generated <see cref="Func"/> delegate after that.
/// </summary>
public sealed class LazyGetter<TSource, TValue> : LazyAccessor
{
    private static readonly ConcurrentDictionary<MemberInfo, LazyGetter<TSource, TValue>> TypedCache = new();
    private static readonly ConcurrentDictionary<MemberInfo, LazyGetter<TSource, TValue>> UntypedCache = new();

    private Func<TSource, TValue>? _func;

    // Generates the delegate right away
    public Func<TSource, TValue> Func => _func ?? CreateFunc();
    public Func<TSource, TValue> LazyFunc => _func ?? (IsDirect ? Func : field ??= Invoke);

    internal static LazyGetter<TSource, TValue> Get(MemberInfo member, bool isValueUntyped)
        => isValueUntyped
            ? UntypedCache.GetOrAdd(member, static m => new(m, true))
            : TypedCache.GetOrAdd(member, static m => new(m, false));

    public static implicit operator LazyGetter<TSource, TValue>(Func<TSource, TValue> func)
        => new(func);

    public LazyGetter(Func<TSource, TValue> func) : base(func)
        => _func = func;

    private LazyGetter(MemberInfo member, bool isValueUntyped)
        : base(member, isValueUntyped, isSetter: false, typeof(TSource))
    {
        var valueType = isValueUntyped ? typeof(object) : member.ReturnType();
        if (valueType != typeof(TValue) && (valueType.IsValueType || !typeof(TValue).IsAssignableFrom(valueType)))
            throw new InvalidCastException(
                $"Can't get a value of type '{valueType}' as '{typeof(TValue)}' from '{member}'.");
    }

    public TValue Invoke(TSource source)
        => _func is { } func ? func.Invoke(source) : InvokeSlow(source);

    // Private methods

    [MethodImpl(MethodImplOptions.NoInlining)]
    private TValue InvokeSlow(TSource source)
    {
        if (!MustUseReflection(source))
            return Func.Invoke(source);

        var value = FieldInfo is { } fieldInfo
            ? fieldInfo.GetValue(IsStatic ? null : source)
            : InvokeMethod(source, []);
        return (TValue)value!;
    }

    private Func<TSource, TValue> CreateFunc()
    {
        var func = (Func<TSource, TValue>)MemberInfoExt.GetGetterDelegate(Member, typeof(TSource), IsValueUntyped);
        return Interlocked.CompareExchange(ref _func, func, null) ?? func;
    }
}
