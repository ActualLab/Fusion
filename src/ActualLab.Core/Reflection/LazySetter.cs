namespace ActualLab.Reflection;

/// <summary>
/// A setter that writes the member via reflection until its call count reaches the threshold,
/// and via the generated <see cref="Action"/> delegate after that.
/// </summary>
public sealed class LazySetter<TSource, TValue> : LazyAccessor
{
    private static readonly ConcurrentDictionary<MemberInfo, LazySetter<TSource, TValue>> TypedCache = new();
    private static readonly ConcurrentDictionary<MemberInfo, LazySetter<TSource, TValue>> UntypedCache = new();

    private readonly Type? _valueTypeToCheck;
    private Action<TSource, TValue>? _action;

    // Generates the delegate right away
    public Action<TSource, TValue> Action => _action ?? CreateAction();
    public Action<TSource, TValue> LazyAction => _action ?? (IsDirect ? Action : field ??= Invoke);

    internal static LazySetter<TSource, TValue> Get(MemberInfo member, bool isValueUntyped)
        => isValueUntyped
            ? UntypedCache.GetOrAdd(member, static m => new(m, true))
            : TypedCache.GetOrAdd(member, static m => new(m, false));

    public static implicit operator LazySetter<TSource, TValue>(Action<TSource, TValue> action)
        => new(action);

    public LazySetter(Action<TSource, TValue> action) : base(action)
        => _action = action;

    private LazySetter(MemberInfo member, bool isValueUntyped)
        : base(member, isValueUntyped, isSetter: true, typeof(TSource))
    {
        var memberType = member.ReturnType();
        var valueType = isValueUntyped ? typeof(object) : memberType;
        if (valueType != typeof(TValue) && (typeof(TValue).IsValueType || !valueType.IsAssignableFrom(typeof(TValue))))
            throw new InvalidCastException(
                $"Can't set a value of type '{typeof(TValue)}' as '{valueType}' to '{member}'.");

        if (typeof(TValue) != memberType)
            _valueTypeToCheck = memberType;
    }

    public void Invoke(TSource source, TValue value)
    {
        if (_action is { } action)
            action.Invoke(source, value);
        else
            InvokeSlow(source, value);
    }

    // Private methods

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InvokeSlow(TSource source, TValue value)
    {
        if (!CanSetViaReflection(value) || !MustUseReflection(source)) {
            Action.Invoke(source, value);
            return;
        }

        if (FieldInfo is { } fieldInfo)
            fieldInfo.SetValue(IsStatic ? null : source, value);
        else
            InvokeMethod(source, [value]);
    }

    // Reflection converts values by its own rules (e.g. it widens numbers, turns null into a default struct,
    // and MethodInfo.Invoke treats Type.Missing as a missing argument), so such values go to the delegate.
    private bool CanSetViaReflection(TValue value)
    {
        if (value is null)
            return _valueTypeToCheck is not { } memberType
                || !memberType.IsValueType
                || Nullable.GetUnderlyingType(memberType) is not null;

        if (typeof(TValue).IsValueType)
            return true; // TValue == memberType, see the constructor

        return !ReferenceEquals(value, Type.Missing)
            && (_valueTypeToCheck is not { } memberType1 || memberType1.IsInstanceOfType(value));
    }

    private Action<TSource, TValue> CreateAction()
    {
        var action = (Action<TSource, TValue>)MemberInfoExt
            .GetSetterDelegate(Member, typeof(TSource), IsValueUntyped);
        return Interlocked.CompareExchange(ref _action, action, null) ?? action;
    }
}
