using System.Linq.Expressions;
using System.Text;
using MessagePack;

namespace ActualLab.Serialization.Internal;

// Member names are this formatter's own wire form, so they bypass the resolver's string formatter
#pragma warning disable MsgPack104

/// <summary>
/// Serializes a [MessagePackObject] / [DataContract] type as a map keyed by its member names, ignoring [Key(N)].
/// It discovers members and constructors via reflection and compiles accessors, so it requires dynamic code.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2080", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("Trimming", "IL2090", Justification = "We assume serializable types are fully preserved")]
[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Keyed MessagePack formats require dynamic code")]
public sealed partial class StringKeyObjectMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
{
    private Member[] _members = [];
    private Member[] _readableMembers = [];
    private Dictionary<string, int> _memberIndexes = null!;
    private Func<T>? _newDefault;
    private Func<object?[], T>? _construct;
    private object?[] _constructorDefaults = [];

    public void Initialize(MessagePackFormatterResolver resolver)
    {
        var type = typeof(T);
        _members = GetMembers(type).ToArray();
        _readableMembers = _members.Where(m => m.CanGet).ToArray();
        _memberIndexes = new Dictionary<string, int>(_members.Length, StringComparer.Ordinal);
        for (var i = 0; i < _members.Length; i++) {
            _memberIndexes[_members[i].Key] = i;
            _members[i].Initialize(resolver);
        }
        BindConstructor(type);
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, T value)
    {
        if (value is null) {
            buffer.WriteNil();
            return;
        }

        if (value is IMessagePackSerializationCallbackReceiver callbackReceiver)
            callbackReceiver.OnBeforeSerialize();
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
            value = default!;
            return;
        }

        var count = buffer.ReadMapHeader(ref state);
        state.Enter();
        value = _construct is null
            ? ReadMembers(ref buffer, ref state, count)
            : ReadMembersAndConstruct(ref buffer, ref state, count);
        state.Exit();
        if (value is IMessagePackSerializationCallbackReceiver callbackReceiver)
            callbackReceiver.OnAfterDeserialize();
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

        var arguments = (object?[])_constructorDefaults.Clone();
        for (var i = 0; i < _members.Length; i++)
            if (isRead[i] && _members[i].ConstructorParameterIndex is var parameterIndex and >= 0)
                arguments[parameterIndex] = values[i];
        var result = _construct!.Invoke(arguments);
        for (var i = 0; i < _members.Length; i++) {
            var member = _members[i];
            if (isRead[i] && member.ConstructorParameterIndex < 0 && member.CanSet)
                member.SetBoxed(ref result, values[i]);
        }
        return result;
    }

    private int ReadMemberIndex(ref TReadBuffer buffer)
    {
        var key = buffer.ReadString();
        return key is not null && _memberIndexes.TryGetValue(key, out var index) ? index : -1;
    }

    // MessagePack v3's forceStringKey layout: every public property and field that isn't ignored, keyed by its name,
    // [Key] and [DataMember] names aside; base type members go first, and a hidden member's key is qualified
    private static IEnumerable<Member> GetMembers(Type type)
    {
        var memberType = typeof(Member<object>).GetGenericTypeDefinition();
        var membersByName = type.GetRuntimeProperties().Cast<MemberInfo>()
            .Concat(type.GetRuntimeFields())
            .Where(IsSerializable)
            .OrderBy(m => GetInheritanceDepth(m.DeclaringType!))
            .GroupBy(m => m.Name, StringComparer.Ordinal);
        foreach (var group in membersByName) {
            var isFirst = true;
            foreach (var memberInfo in group) {
                var key = isFirst ? memberInfo.Name : $"{memberInfo.DeclaringType!.FullName}.{memberInfo.Name}";
                isFirst = false;
                var valueType = memberInfo is PropertyInfo p ? p.PropertyType : ((FieldInfo)memberInfo).FieldType;
                var closedMemberType = memberType.MakeGenericType(
                    typeof(TWriteBuffer), typeof(TReadBuffer), typeof(T), valueType);
                yield return (Member)Activator.CreateInstance(closedMemberType, memberInfo, key)!;
            }
        }
    }

    private static bool IsSerializable(MemberInfo memberInfo)
    {
        if (memberInfo.IsDefined(typeof(IgnoreMemberAttribute), true)
            || memberInfo.IsDefined(typeof(IgnoreDataMemberAttribute), true)
            || memberInfo.IsDefined(typeof(NonSerializedAttribute), true))
            return false;

        return memberInfo switch {
            PropertyInfo p => p.GetIndexParameters().Length == 0
                && (p.GetMethod is { IsPublic: true, IsStatic: false }
                    || p.SetMethod is { IsPublic: true, IsStatic: false }),
            FieldInfo f => f is { IsPublic: true, IsStatic: false }
                && !f.IsDefined(typeof(CompilerGeneratedAttribute), true),
            _ => false,
        };
    }

    private static int GetInheritanceDepth(Type type)
    {
        var depth = 0;
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            depth++;
        return depth;
    }

    private void BindConstructor(Type type)
    {
        var constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var serializationConstructor = constructors
            .FirstOrDefault(c => c.IsDefined(typeof(SerializationConstructorAttribute), false));
        var candidates = serializationConstructor is not null
            ? [serializationConstructor]
            : constructors.Where(c => c.IsPublic).OrderByDescending(c => c.GetParameters().Length).ToArray();
        foreach (var constructor in candidates) {
            var parameters = constructor.GetParameters();
            var memberIndexes = parameters.Select(FindMemberIndex).ToArray();
            if (memberIndexes.Any(x => x < 0))
                continue;

            if (parameters.Length == 0)
                break;

            for (var i = 0; i < memberIndexes.Length; i++)
                _members[memberIndexes[i]].ConstructorParameterIndex = i;
            _constructorDefaults = parameters.Select(GetDefaultValue).ToArray();
            var arguments = Expression.Parameter(typeof(object[]), "arguments");
            var newExpression = Expression.New(constructor, parameters.Select((p, i) => Expression.Convert(
                Expression.ArrayIndex(arguments, Expression.Constant(i)), p.ParameterType)));
            _construct = Expression.Lambda<Func<object?[], T>>(newExpression, arguments).Compile();
            return;
        }

        if (type.IsValueType || type.GetConstructor(Type.EmptyTypes) is not null)
            _newDefault = Expression.Lambda<Func<T>>(Expression.New(type)).Compile();
        return;

        int FindMemberIndex(ParameterInfo parameter) {
            for (var i = 0; i < _members.Length; i++) {
                var member = _members[i];
                if (string.Equals(member.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)
                    && parameter.ParameterType.IsAssignableFrom(member.ValueType))
                    return i;
            }
            return -1;
        }
    }

    private static object? GetDefaultValue(ParameterInfo parameter)
    {
        var parameterType = parameter.ParameterType;
        if (parameter.HasDefaultValue && parameter.DefaultValue is { } defaultValue and not DBNull)
            return defaultValue;

        return parameterType.IsValueType ? parameterType.CreateInstance() : null;
    }

    // Nested types

    private delegate void Setter<in TValue>(ref T target, TValue value);

    private abstract class Member(MemberInfo memberInfo, string key, Type valueType)
    {
        public string Name { get; } = memberInfo.Name;
        public string Key { get; } = key;
        public byte[] Utf8Key { get; } = Encoding.UTF8.GetBytes(key);
        public Type ValueType { get; } = valueType;
        public int ConstructorParameterIndex { get; set; } = -1;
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

        public Member(MemberInfo memberInfo, string key)
            : base(memberInfo, key, typeof(TValue))
        {
            var isGettable = memberInfo switch {
                PropertyInfo p => p.GetMethod is { IsPublic: true },
                _ => true,
            };
            if (isGettable) {
                var target = Expression.Parameter(typeof(T), "target");
                var getterBody = Expression.MakeMemberAccess(target, memberInfo);
                _getter = Expression.Lambda<Func<T, TValue>>(getterBody, target).Compile();
            }
            var isSettable = memberInfo switch {
                PropertyInfo p => p.SetMethod is { IsPublic: true },
                FieldInfo f => !f.IsInitOnly,
                _ => false,
            };
            if (!isSettable)
                return;

            var refTarget = Expression.Parameter(typeof(T).MakeByRefType(), "target");
            var value = Expression.Parameter(typeof(TValue), "value");
            var assign = Expression.Assign(Expression.MakeMemberAccess(refTarget, memberInfo), value);
            _setter = Expression.Lambda<Setter<TValue>>(assign, refTarget, value).Compile();
        }

        public override void Initialize(MessagePackFormatterResolver resolver)
            => _formatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, TValue>();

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
    }
}
