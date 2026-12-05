using System.Linq.Expressions;
using System.Text;
using MessagePack;

namespace ActualLab.Serialization.Internal;

// Member names are this formatter's own wire form, so they bypass the resolver's string formatter
#pragma warning disable MsgPack104

/// <summary>
/// Serializes a [MessagePackObject] / [DataContract] type as a map keyed by its member names, ignoring [Key(N)],
/// following MessagePack v3's forceStringKey rules. It discovers members and constructors via reflection
/// and compiles accessors, so it requires dynamic code.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2080", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2090", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Keyed MessagePack formats require dynamic code")]
public sealed partial class StringKeyObjectMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
{
    private static readonly bool IsValueType = typeof(T).IsValueType;
    // v3 calls a struct's public callback on the struct itself, and an explicitly implemented one on a boxed copy
    private static readonly bool MustCopyBackBeforeSerialize = IsValueType && HasPublicMethod("OnBeforeSerialize");
    private static readonly bool MustCopyBackAfterDeserialize = IsValueType && HasPublicMethod("OnAfterDeserialize");

    private Member[] _members = [];
    private Member[] _readableMembers = [];
    private Dictionary<string, int> _memberIndexes = null!;
    private Func<T>? _newDefault;
    private Func<object?[], T>? _construct;
    private object?[] _constructorDefaults = [];
    private Member[] _parameterMembers = [];
    private int[] _parameterMemberIndexes = [];

    public void Initialize(MessagePackFormatterResolver resolver)
    {
        var type = typeof(T);
        var allowPrivate = type.GetCustomAttributes<MessagePackObjectAttribute>(true).Any(x => x.AllowPrivate);
        var candidates = GetMembers(type, allowPrivate).ToArray();
        BindConstructor(type, allowPrivate, candidates);
        // v3 keeps only the members a reader can restore: the constructor-bound and the writable ones
        _members = candidates
            .Where(m => m.IsConstructorBound || m.CanSet)
            .OrderBy(m => m.Order)
            .ToArray();
        _readableMembers = _members.Where(m => m.CanGet).ToArray();
        _parameterMemberIndexes = _parameterMembers.Select(m => Array.IndexOf(_members, m)).ToArray();
        _memberIndexes = new Dictionary<string, int>(_members.Length, StringComparer.Ordinal);
        for (var i = 0; i < _members.Length; i++) {
            _memberIndexes[_members[i].Key] = i;
            _members[i].Initialize(resolver);
        }
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, T value)
    {
        if (value is null) {
            buffer.WriteNil();
            return;
        }

        if (value is IMessagePackSerializationCallbackReceiver callbackReceiver) {
            callbackReceiver.OnBeforeSerialize();
            if (MustCopyBackBeforeSerialize)
                value = (T)callbackReceiver;
        }
        buffer.WriteMapHeader(_readableMembers.Length);
        state.Enter();
        foreach (var member in _readableMembers) {
            buffer.WriteString(member.Utf8Key);
            member.Write(ref buffer, ref state, value);
        }
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref T value)
    {
        if (buffer.TryReadNil()) {
            if (IsValueType)
                throw new MessagePackSerializationException(
                    $"'{typeof(T).GetName()}' is a struct, so it can't be read from nil.");

            value = default!;
            return;
        }

        var count = buffer.ReadMapHeader(ref state);
        state.Enter();
        value = _construct is null
            ? ReadMembers(ref buffer, ref state, count)
            : ReadMembersAndConstruct(ref buffer, ref state, count);
        state.Exit();
        if (value is IMessagePackSerializationCallbackReceiver callbackReceiver) {
            callbackReceiver.OnAfterDeserialize();
            if (MustCopyBackAfterDeserialize)
                value = (T)callbackReceiver;
        }
    }

    // Private methods

    private T ReadMembers(ref TReadBuffer buffer, ref DeserializeState state, int count)
    {
        if (_newDefault is null)
            throw new MessagePackSerializationException(
                $"'{typeof(T).GetName()}' has no constructor keyed MessagePack can use.");

        var result = _newDefault.Invoke();
        for (var i = 0; i < count; i++) {
            var memberIndex = ReadMemberIndex(ref buffer);
            if (memberIndex < 0 || !_members[memberIndex].CanSet) {
                buffer.Skip();
                continue;
            }

            _members[memberIndex].Read(ref buffer, ref state, ref result);
        }
        return result;
    }

    private T ReadMembersAndConstruct(ref TReadBuffer buffer, ref DeserializeState state, int count)
    {
        var values = new object?[_members.Length];
        var isRead = new bool[_members.Length];
        for (var i = 0; i < count; i++) {
            var memberIndex = ReadMemberIndex(ref buffer);
            if (memberIndex < 0) {
                buffer.Skip();
                continue;
            }

            values[memberIndex] = _members[memberIndex].ReadBoxed(ref buffer, ref state);
            isRead[memberIndex] = true;
        }

        // Several parameters may be bound to the same member, so each one gets its value separately
        var arguments = (object?[])_constructorDefaults.Clone();
        for (var i = 0; i < _parameterMemberIndexes.Length; i++) {
            var memberIndex = _parameterMemberIndexes[i];
            if (isRead[memberIndex])
                arguments[i] = values[memberIndex];
        }
        var result = _construct!.Invoke(arguments);
        for (var i = 0; i < _members.Length; i++) {
            var member = _members[i];
            if (isRead[i] && !member.IsConstructorBound && member.CanSet)
                member.SetBoxed(ref result, values[i]);
        }
        return result;
    }

    private int ReadMemberIndex(ref TReadBuffer buffer)
    {
        var key = buffer.ReadString();
        return key is not null && _memberIndexes.TryGetValue(key, out var index) ? index : -1;
    }

    // Every property and field that isn't ignored and is accessible (public, or any with AllowPrivate),
    // keyed by its name, [Key] and [DataMember] names aside; base type members go first,
    // and a hidden member's key is qualified
    private static IEnumerable<Member> GetMembers(Type type, bool allowPrivate)
    {
        var memberType = typeof(Member<object>).GetGenericTypeDefinition();
        // Grouping goes first, as in v3: an ignored member still fixes its group's position in the map
        var membersByName = type.GetRuntimeProperties().Cast<MemberInfo>()
            .Concat(type.GetRuntimeFields())
            .OrderBy(m => GetInheritanceDepth(m.DeclaringType!))
            .GroupBy(m => m.Name, StringComparer.Ordinal);
        foreach (var group in membersByName) {
            var isFirst = true;
            foreach (var memberInfo in group.Where(m => IsSerializable(m, allowPrivate))) {
                var key = isFirst ? memberInfo.Name : $"{memberInfo.DeclaringType!.FullName}.{memberInfo.Name}";
                isFirst = false;
                var valueType = memberInfo is PropertyInfo p ? p.PropertyType : ((FieldInfo)memberInfo).FieldType;
                var closedMemberType = memberType.MakeGenericType(
                    typeof(TWriteBuffer), typeof(TReadBuffer), typeof(T), valueType);
                yield return (Member)Activator.CreateInstance(closedMemberType, memberInfo, key, allowPrivate)!;
            }
        }
    }

    private static bool IsSerializable(MemberInfo memberInfo, bool allowPrivate)
    {
        if (memberInfo.IsDefined(typeof(IgnoreMemberAttribute), true)
            || memberInfo.IsDefined(typeof(IgnoreDataMemberAttribute), true)
            || memberInfo.IsDefined(typeof(NonSerializedAttribute), true))
            return false;

        switch (memberInfo) {
        case PropertyInfo p:
            if (p.GetIndexParameters().Length != 0 || !IsSerializableType(p.PropertyType))
                return false;

            var accessor = p.GetMethod ?? p.SetMethod;
            if (accessor is null || accessor.IsStatic)
                return false;

            if (p.Name == "EqualityContract" && accessor.IsDefined(typeof(CompilerGeneratedAttribute), false))
                return false;

            return IsAccessible(p.GetMethod, allowPrivate) || IsAccessible(p.SetMethod, allowPrivate);
        case FieldInfo f:
            return IsSerializableType(f.FieldType)
                && !f.IsStatic
                && !f.IsDefined(typeof(CompilerGeneratedAttribute), true)
                && (allowPrivate || f.IsPublic);
        default:
            return false;
        }
    }

    // v3 skips ref struct and pointer members silently; closing Member<TValue> over them would throw
    private static bool IsSerializableType(Type type)
    {
        if (type.IsPointer || type.IsByRef)
            return false;

#if NETSTANDARD2_0
        return !type.GetCustomAttributes(false)
            .Any(a => a.GetType().FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute");
#else
        return !type.IsByRefLike;
#endif
    }

    private static bool HasPublicMethod(string name)
        => typeof(T).GetMethod(name, BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)
            is not null;

    private static bool IsAccessible(MethodInfo? accessor, bool allowPrivate)
        => accessor is not null && (allowPrivate || accessor.IsPublic);

    private static int GetInheritanceDepth(Type type)
    {
        var depth = 0;
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            depth++;
        return depth;
    }

    private void BindConstructor(Type type, bool allowPrivate, Member[] members)
    {
        var constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var serializationConstructors = constructors
            .Where(c => c.IsDefined(typeof(SerializationConstructorAttribute), false))
            .ToArray();
        if (serializationConstructors.Length > 1)
            throw new MessagePackSerializationException(
                $"'{type.GetName()}' has more than one [SerializationConstructor].");

        var hasSerializationConstructor = serializationConstructors.Length == 1;
        var candidates = hasSerializationConstructor
            ? serializationConstructors
            : constructors
                .Where(c => allowPrivate || c.IsPublic)
                .OrderByDescending(c => c.GetParameters().Length)
                .ToArray();
        foreach (var constructor in candidates) {
            var parameters = constructor.GetParameters();
            var memberIndexes = parameters.Select(FindMemberIndex).ToArray();
            if (memberIndexes.Any(x => x < 0)) {
                if (hasSerializationConstructor)
                    throw new MessagePackSerializationException(
                        $"'{type.GetName()}': a [SerializationConstructor] parameter "
                        + "has no readable member it can be bound to.");

                continue;
            }

            if (parameters.Length == 0) {
                _newDefault = Expression.Lambda<Func<T>>(Expression.New(constructor)).Compile();
                return;
            }

            _parameterMembers = memberIndexes.Select(i => members[i]).ToArray();
            foreach (var member in _parameterMembers)
                member.IsConstructorBound = true;
            // v3 passes the bound member type's default for an absent key, not the parameter's declared default
            _constructorDefaults = memberIndexes.Select(i => GetDefaultValue(members[i].ValueType)).ToArray();
            var arguments = Expression.Parameter(typeof(object[]), "arguments");
            var newExpression = Expression.New(constructor, parameters.Select((p, i) => Expression.Convert(
                Expression.ArrayIndex(arguments, Expression.Constant(i)), p.ParameterType)));
            _construct = Expression.Lambda<Func<object?[], T>>(newExpression, arguments).Compile();
            return;
        }

        if (type.IsValueType)
            _newDefault = Expression.Lambda<Func<T>>(Expression.New(type)).Compile();
        return;

        // As in v3: the first member whose key matches the parameter name, or else the first whose name does;
        // if that member doesn't fit the parameter, the constructor is rejected rather than another member tried
        int FindMemberIndex(ParameterInfo parameter) {
            var index = Array.FindIndex(members,
                m => string.Equals(m.Key, parameter.Name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                index = Array.FindIndex(members,
                    m => string.Equals(m.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return -1;

            var member = members[index];
            return member.CanGet && parameter.ParameterType.IsAssignableFrom(member.ValueType) ? index : -1;
        }
    }

    // CreateInstance would turn Nullable<T> into a boxed default(T), so it's excluded explicitly
    private static object? GetDefaultValue(Type type)
        => type.IsValueType && Nullable.GetUnderlyingType(type) is null ? type.CreateInstance() : null;

    // Nested types

    private delegate void Setter<in TValue>(ref T target, TValue value);

    private abstract class Member(MemberInfo memberInfo, string key, Type valueType)
    {
        public MemberInfo MemberInfo { get; } = memberInfo;
        public string Name { get; } = memberInfo.Name;
        public string Key { get; } = key;
        public byte[] Utf8Key { get; } = Encoding.UTF8.GetBytes(key);
        public Type ValueType { get; } = valueType;
        // [DataMember] without Order has Order == -1, so it sorts before the members without [DataMember]
        public int Order { get; } = memberInfo.GetCustomAttribute<DataMemberAttribute>(true)?.Order ?? int.MaxValue;
        public bool IsConstructorBound { get; set; }
        public abstract bool CanGet { get; }
        public abstract bool CanSet { get; }

        public abstract void Initialize(MessagePackFormatterResolver resolver);
        public abstract void Write(ref TWriteBuffer buffer, ref SerializeState state, T target);
        public abstract void Read(ref TReadBuffer buffer, ref DeserializeState state, ref T target);
        public abstract object? ReadBoxed(ref TReadBuffer buffer, ref DeserializeState state);
        public abstract void SetBoxed(ref T target, object? value);
    }

    private sealed class Member<TValue> : Member
    {
        private readonly Func<T, TValue>? _getter;
        private readonly Setter<TValue>? _setter;
        private IMessagePackFormatter<TWriteBuffer, TReadBuffer, TValue> _formatter = null!;

        public override bool CanGet => _getter is not null;
        public override bool CanSet => _setter is not null;

        public Member(MemberInfo memberInfo, string key, bool allowPrivate)
            : base(memberInfo, key, typeof(TValue))
        {
            var isGettable = memberInfo switch {
                PropertyInfo p => IsAccessible(p.GetMethod, allowPrivate),
                FieldInfo f => allowPrivate || f.IsPublic,
                _ => false,
            };
            if (isGettable) {
                var target = Expression.Parameter(typeof(T), "target");
                var getterBody = Expression.MakeMemberAccess(target, memberInfo);
                _getter = Expression.Lambda<Func<T, TValue>>(getterBody, target).Compile();
            }
            var isSettable = memberInfo switch {
                PropertyInfo p => IsAccessible(p.SetMethod, allowPrivate),
                FieldInfo f => allowPrivate || (f.IsPublic && !f.IsInitOnly),
                _ => false,
            };
            if (!isSettable)
                return;

            if (memberInfo is FieldInfo { IsInitOnly: true } readonlyField) {
                // Expression trees can't assign a readonly field, but reflection can
                _setter = IsValueType
                    ? (ref T target, TValue value) => readonlyField.SetValueDirect(__makeref(target), value!)
                    : (ref T target, TValue value) => readonlyField.SetValue(target, value);
                return;
            }

            var refTarget = Expression.Parameter(typeof(T).MakeByRefType(), "target");
            var value = Expression.Parameter(typeof(TValue), "value");
            var assign = Expression.Assign(Expression.MakeMemberAccess(refTarget, memberInfo), value);
            _setter = Expression.Lambda<Setter<TValue>>(assign, refTarget, value).Compile();
        }

        public override void Initialize(MessagePackFormatterResolver resolver)
            => _formatter = CreateMemberFormatter(resolver)
                ?? resolver.GetFormatter<TWriteBuffer, TReadBuffer, TValue>();

        public override void Write(ref TWriteBuffer buffer, ref SerializeState state, T target)
            => _formatter.Serialize(ref buffer, ref state, _getter!.Invoke(target));

        public override void Read(ref TReadBuffer buffer, ref DeserializeState state, ref T target)
        {
            var value = default(TValue)!;
            _formatter.Deserialize(ref buffer, ref state, ref value);
            _setter!.Invoke(ref target, value);
        }

        public override object? ReadBoxed(ref TReadBuffer buffer, ref DeserializeState state)
        {
            var value = default(TValue)!;
            _formatter.Deserialize(ref buffer, ref state, ref value);
            return value;
        }

        public override void SetBoxed(ref T target, object? value)
            => _setter!.Invoke(ref target, (TValue)value!);

        // A member's own [MessagePackFormatter] names a formatter factory or an open formatter type
        // over the two buffer types, as in MessagePack's own formatters
        private IMessagePackFormatter<TWriteBuffer, TReadBuffer, TValue>? CreateMemberFormatter(
            MessagePackFormatterResolver resolver)
        {
            var attribute = MemberInfo.GetCustomAttribute<MessagePackFormatterAttribute>(true);
            if (attribute is null)
                return null;

            var factoryType = attribute.FactoryType;
            var arguments = attribute.Arguments ?? [];
            if (typeof(MessagePackFormatterFactory).IsAssignableFrom(factoryType)) {
                var factory = (MessagePackFormatterFactory)Activator.CreateInstance(factoryType, arguments)!;
                return resolver.CreateFormatterWith<TWriteBuffer, TReadBuffer, TValue>(factory);
            }
            if (factoryType.IsGenericTypeDefinition && factoryType.GetGenericArguments().Length == 2) {
                var formatterType = factoryType.MakeGenericType(typeof(TWriteBuffer), typeof(TReadBuffer));
                var formatter = (IMessagePackFormatter<TWriteBuffer, TReadBuffer, TValue>)
                    Activator.CreateInstance(formatterType, arguments)!;
                formatter.Initialize(resolver);
                return formatter;
            }

            throw new MessagePackSerializationException(
                $"'{typeof(T).GetName()}.{Name}': [MessagePackFormatter] must name a formatter factory "
                + "or an open formatter type with two buffer type parameters.");
        }
    }
}
