using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Serialization.Internal;
using MessagePack;
using ActualLab.Compression;

namespace ActualLab.Tests.Serialization;

public class KeyedMessagePackTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void AppTypesShouldBeStringKeyedMaps()
    {
        // arrange
        var dto = NewDto();

        // act
        var keyedJson = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);
        var defaultJson = ToJson(MessagePackByteSerializer.Default, dto);

        // assert
        Out.WriteLine(keyedJson);
        keyedJson.Should().StartWith("{").And.Contain("\"Name\":\"A\"").And.Contain("\"Count\":3");
        keyedJson.Should().Contain("\"Items\":[{\"Value\":\"x\"}]", "nested app types are keyed too");
        defaultJson.Should().StartWith("[\"A\",3,");
    }

    [Fact]
    public void KeyedSerializerShouldRoundTrip()
    {
        // arrange
        var dto = NewDto();

        // act
        using var buffer = MessagePackByteSerializer.DefaultKeyed.Write(dto, typeof(KeyedDto));
        var data = buffer.WrittenMemory;
        var copy = MessagePackByteSerializer.DefaultKeyed.Read<KeyedDto>(ref data);

        // assert
        copy.Name.Should().Be(dto.Name);
        copy.Count.Should().Be(dto.Count);
        copy.Option.Should().Be(dto.Option);
        copy.Time.Should().Be(dto.Time);
        copy.Items.Select(x => x.Value).Should().Equal("x");
    }

    [Fact]
    public void KeysShouldBeMemberNames()
    {
        // arrange
        var named = new NamedKeyedDto { Value = "a", Ignored = "b" };
        var keyAsPropertyName = new KeyAsPropertyNameDto { Name = "c", Count = 1 };

        // act
        var namedJson = ToJson(MessagePackByteSerializer.DefaultKeyed, named);
        var keyAsPropertyNameJson = ToJson(MessagePackByteSerializer.DefaultKeyed, keyAsPropertyName);
        var serializer = MessagePackByteSerializer.DefaultKeyed;
        using var buffer = serializer.Write(keyAsPropertyName, typeof(KeyAsPropertyNameDto));
        var data = buffer.WrittenMemory;
        var copy = serializer.Read<KeyAsPropertyNameDto>(ref data);

        // assert
        namedJson.Should().Be("{\"Value\":\"a\"}", "keyed MessagePack ignores [DataMember] names, as v3 did");
        keyAsPropertyNameJson.Should().Be("{\"Name\":\"c\",\"Count\":1}");
        copy.Name.Should().Be("c");
        copy.Count.Should().Be(1);
    }

    [Fact]
    public void FrameworkTypesShouldKeepTheirLayout()
    {
        // arrange
        var handshake = new RpcHandshake(Guid.NewGuid(), null, Guid.NewGuid(), 1, 0);

        // act
        var keyedJson = ToJson(MessagePackByteSerializer.DefaultKeyed, handshake);
        var defaultJson = ToJson(MessagePackByteSerializer.Default, handshake);

        // assert
        StringKeyMessagePackFormatterFactory.IsFrameworkAssembly(typeof(RpcHandshake).Assembly).Should().BeTrue();
        StringKeyMessagePackFormatterFactory.IsFrameworkAssembly(typeof(KeyedDto).Assembly).Should().BeFalse();
        keyedJson.Should().Be(defaultJson);
    }

    [Fact]
    public void AddKeyedMessagePackShouldAddKeyedFormats()
    {
        // arrange
        var formats = new RpcWireFormatConfiguration();

        // act
        formats.AddKeyedMessagePack();
        formats.AddCompressedVariants(
            "lz4", LZ4ByteCodec.Default, filter: x => x.Key.EndsWith("k", StringComparison.Ordinal));

        // assert
        formats["msgpack6k"].Should().BeSameAs(RpcDefaultWireFormats.MessagePackV6K);
        formats["msgpack6ck"].Should().BeSameAs(RpcDefaultWireFormats.MessagePackV6CK);
        formats["msgpack7k"].Should().BeSameAs(RpcDefaultWireFormats.MessagePackV7K);
        formats["msgpack7ck"].Should().BeSameAs(RpcDefaultWireFormats.MessagePackV7CK);
        formats.ContainsKey("msgpack6ck-lz4").Should().BeTrue();
        formats.ContainsKey("msgpack6c-lz4").Should().BeFalse();
        Assert.Throws<InvalidOperationException>(() => formats.AddKeyedMessagePack());
    }

    [Fact]
    public void PrivateConstructorShouldBeUsedWithAllowPrivate()
    {
        // arrange
        var dto = KeyedPrivateConstructorDto.New(KeyedKind.B, "x");

        // act
        var json = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);
        var copy = RoundTrip(dto);

        // assert
        json.Should().Be("{\"Kind\":1,\"Name\":\"x\"}");
        copy.Kind.Should().Be(KeyedKind.B);
        copy.Name.Should().Be("x");
    }

    [Fact]
    public void NonPublicSerializationConstructorShouldBeUsed()
    {
        // arrange
        var dto = new KeyedSerializationConstructorDto("a") { Count = 2 };

        // act
        var copy = RoundTrip(dto);

        // assert
        copy.Id.Should().Be("a");
        copy.Count.Should().Be(2);
    }

    [Fact]
    public void OnlyRestorableMembersShouldBeWritten()
    {
        // arrange
        var dto = new KeyedComputedMemberDto { Text = "ab" };

        // act
        var json = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);

        // assert
        json.Should().Be("{\"Text\":\"ab\"}", "a get-only member a reader can't restore isn't written, as in v3");
    }

    [Fact]
    public void MissingConstructorArgumentShouldBeDefault()
    {
        // arrange
        var serializer = MessagePackByteSerializer.DefaultKeyed;
        using var buffer = serializer.Write(new KeyedNameOnlyDto { Name = "x" }, typeof(KeyedNameOnlyDto));
        var data = buffer.WrittenMemory;

        // act
        var copy = serializer.Read<KeyedOptionalArgumentDto>(ref data);

        // assert
        copy.Name.Should().Be("x");
        copy.Count.Should().Be(1, "v3 passes default(T) for an absent key, not the parameter's declared default");
    }

    [Fact]
    public void MembersShouldBeOrderedByDataMemberOrder()
    {
        // arrange
        var dto = new KeyedOrderedDto { B = "b", A = "a", C = "c" };

        // act
        var json = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);

        // assert
        json.Should().Be("{\"A\":\"a\",\"B\":\"b\",\"C\":\"c\"}");
    }

    [Fact]
    public void StructCallbacksShouldMutateTheStruct()
    {
        // arrange
        var dto = new KeyedCallbackStruct { Value = "v" };

        // act
        var json = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);
        var copy = RoundTrip(dto);

        // assert
        json.Should().Contain("\"Value\":\"v+before\"");
        copy.Value.Should().Be("v+before+after");
    }

    [Fact]
    public void MemberFormatterShouldBeUsedAndInitialized()
    {
        // arrange
        var dto = new KeyedMemberFormatterDto { Value = "a", Plain = "b" };

        // act
        var json = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);
        var copy = RoundTrip(dto);

        // assert
        json.Should().Be("{\"Value\":\"A\",\"Plain\":\"b\"}");
        copy.Value.Should().Be("a");
        copy.Plain.Should().Be("b");
    }

    [Fact]
    public void ExplicitStructCallbacksShouldNotMutateTheStruct()
    {
        // arrange
        var dto = new KeyedExplicitCallbackStruct { Value = "v" };

        // act
        var json = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);
        var copy = RoundTrip(dto);

        // assert
        json.Should().Be("{\"Value\":\"v\"}", "v3 calls an explicitly implemented callback on a boxed copy");
        copy.Value.Should().Be("v");
    }

    [Fact]
    public void ReadonlyFieldsShouldBeWrittenAndReadWithAllowPrivate()
    {
        // arrange
        var dto = KeyedReadonlyFieldDto.New("x", 4);

        // act
        var json = ToJson(MessagePackByteSerializer.DefaultKeyed, dto);
        var copy = RoundTrip(dto);

        // assert
        json.Should().Be("{\"_name\":\"x\",\"_count\":4}");
        copy.Name.Should().Be("x");
        copy.Count.Should().Be(4);
    }

    [Fact]
    public void ReadonlyStructFieldsShouldBeReadWithAllowPrivate()
    {
        // arrange
        var dto = new KeyedReadonlyFieldStruct("x");

        // act
        var copy = RoundTrip(dto);

        // assert
        copy.Name.Should().Be("x");
    }

    [Fact]
    public void MissingConstructorArgumentShouldBeMemberTypeDefault()
    {
        // arrange
        var serializer = MessagePackByteSerializer.DefaultKeyed;
        using var buffer = serializer.Write(new KeyedNameOnlyDto { Name = "x" }, typeof(KeyedNameOnlyDto));

        // act
        var copy = (KeyedObjectArgumentDto)serializer.Read(
            buffer.WrittenMemory, typeof(KeyedObjectArgumentDto), out _)!;

        // assert
        copy.CountArgument.Should().Be(0, "v3 passes default(int) of the bound member, not default(object)");
    }

    [Fact]
    public void MissingNullableConstructorArgumentShouldBeNull()
    {
        // arrange
        var serializer = MessagePackByteSerializer.DefaultKeyed;
        using var buffer = serializer.Write(new KeyedNameOnlyDto { Name = "x" }, typeof(KeyedNameOnlyDto));

        // act
        var copy = (KeyedNullableArgumentDto)serializer.Read(
            buffer.WrittenMemory, typeof(KeyedNullableArgumentDto), out _)!;

        // assert
        copy.Count.Should().BeNull();
    }

    [Fact]
    public void ParametersBoundToTheSameMemberShouldAllGetItsValue()
    {
        // arrange
        var serializer = MessagePackByteSerializer.DefaultKeyed;
        using var buffer = serializer.Write(new KeyedNameOnlyDto { Name = "x" }, typeof(KeyedNameOnlyDto));

        // act
        var copy = (KeyedSharedMemberArgumentsDto)serializer.Read(
            buffer.WrittenMemory, typeof(KeyedSharedMemberArgumentsDto), out _)!;

        // assert
        copy.Name.Should().Be("x");
        copy.OtherName.Should().Be("x");
    }

    [Fact]
    public void NilShouldNotBeReadAsStruct()
    {
        // arrange
        var serializer = MessagePackByteSerializer.DefaultKeyed;
        var data = new ReadOnlyMemory<byte>([0xC0]);

        // act
        var act = () => serializer.Read(data, typeof(KeyedCallbackStruct), out _);

        // assert
        act.Should().Throw<MessagePackSerializationException>();
    }

    // Private methods

    private static T RoundTrip<T>(T value)
    {
        var serializer = MessagePackByteSerializer.DefaultKeyed;
        using var buffer = serializer.Write(value, typeof(T));
        return (T)serializer.Read(buffer.WrittenMemory, typeof(T), out _)!;
    }

    private static KeyedDto NewDto()
        => new() {
            Name = "A",
            Count = 3,
            Option = Option.Some(5),
            Time = new Moment(DateTime.UtcNow),
            Items = [new KeyedItem { Value = "x" }],
        };

    [Fact]
    public void EnumWithDataContractShouldBeWrittenAsNumber()
    {
        // arrange
        var serializer = MessagePackByteSerializer.DefaultKeyed;

        // act
        using var buffer = serializer.Write(KeyedEnum.B, typeof(KeyedEnum));
        var data = buffer.WrittenMemory;
        var copy = (KeyedEnum)serializer.Read(data, typeof(KeyedEnum), out _)!;

        // assert
        data.ToArray().Should().Equal(5);
        copy.Should().Be(KeyedEnum.B);
    }

    private static string ToJson<T>(MessagePackByteSerializer serializer, T value)
    {
        using var buffer = serializer.Write(value, typeof(T));
        return MessagePackSerializer.ConvertToJson(buffer.WrittenSpan);
    }
}

[DataContract]
public enum KeyedEnum
{
    [EnumMember] A = 0,
    [EnumMember] B = 5,
}

[DataContract, MessagePackObject]
public sealed class KeyedDto
{
    [DataMember(Order = 0), Key(0)] public string Name { get; set; } = "";
    [DataMember(Order = 1), Key(1)] public int Count { get; set; }
    [DataMember(Order = 2), Key(2)] public Option<int> Option { get; set; }
    [DataMember(Order = 3), Key(3)] public Moment Time { get; set; }
    [DataMember(Order = 4), Key(4)] public List<KeyedItem> Items { get; set; } = [];
}

[DataContract, MessagePackObject]
public sealed class KeyedItem
{
    [DataMember(Order = 0), Key(0)] public string Value { get; set; } = "";
}

[DataContract]
public sealed class NamedKeyedDto
{
    [DataMember(Name = "v")] public string Value { get; set; } = "";
    [IgnoreDataMember] public string Ignored { get; set; } = "";
}

[MessagePackObject(true)]
public sealed class KeyAsPropertyNameDto
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

public enum KeyedKind { A, B }

[MessagePackObject(true, AllowPrivate = true)]
public sealed partial class KeyedPrivateConstructorDto
{
    public KeyedKind Kind { get; }
    public string Name { get; }

    private KeyedPrivateConstructorDto(KeyedKind kind, string name)
    {
        Kind = kind;
        Name = name;
    }

    public static KeyedPrivateConstructorDto New(KeyedKind kind, string name)
        => new(kind, name);
}

[DataContract]
public sealed class KeyedSerializationConstructorDto
{
    [DataMember] public string Id { get; set; } = "";
    [DataMember] public int Count { get; set; }

    public KeyedSerializationConstructorDto(string id)
        => Id = id;

    [SerializationConstructor]
    internal KeyedSerializationConstructorDto()
    { }
}

[DataContract]
public sealed class KeyedComputedMemberDto
{
    [DataMember] public string Text { get; set; } = "";
    public int Length => Text.Length;
}

[DataContract]
public sealed class KeyedOptionalArgumentDto(string name, int count = 7)
{
    [DataMember] public string Name { get; } = name;
    [DataMember] public int Count { get; } = count + 1;
}

[DataContract]
public sealed class KeyedNameOnlyDto
{
    [DataMember] public string Name { get; set; } = "";
}

[DataContract]
public sealed class KeyedOrderedDto
{
    [DataMember(Order = 1)] public string B { get; set; } = "";
    public string C { get; set; } = "";
    [DataMember(Order = 0)] public string A { get; set; } = "";
}

[DataContract]
public struct KeyedCallbackStruct : IMessagePackSerializationCallbackReceiver
{
    [DataMember] public string Value { get; set; }

    public void OnBeforeSerialize()
        => Value += "+before";

    public void OnAfterDeserialize()
        => Value += "+after";
}

[DataContract]
public sealed class KeyedMemberFormatterDto
{
    [DataMember, MessagePackFormatter(typeof(KeyedUpperCaseStringFormatter<,>))]
    public string Value { get; set; } = "";
    [DataMember] public string Plain { get; set; } = "";
}

// Resolves its inner formatter in Initialize, so it fails if the keyed formatter doesn't initialize it
public sealed partial class KeyedUpperCaseStringFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, string>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, string value)
        => _stringFormatter.Serialize(ref buffer, ref state, value.ToUpperInvariant());

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref string value)
    {
        var s = default(string);
        _stringFormatter.Deserialize(ref buffer, ref state, ref s);
        value = (s ?? "").ToLowerInvariant();
    }
}

[DataContract]
public struct KeyedExplicitCallbackStruct : IMessagePackSerializationCallbackReceiver
{
    [DataMember] public string Value { get; set; }

    void IMessagePackSerializationCallbackReceiver.OnBeforeSerialize()
        => Value += "+before";

    void IMessagePackSerializationCallbackReceiver.OnAfterDeserialize()
        => Value += "+after";
}

// Tests the keyed format only: MessagePack's own generated formatter can't set readonly fields
[MessagePackObject(true, AllowPrivate = true, SuppressSourceGeneration = true)]
public sealed partial class KeyedReadonlyFieldDto
{
    [IgnoreMember] public string Name => _name;
    [IgnoreMember] public int Count => _count;

    private readonly string _name = "";
    private readonly int _count;

    public static KeyedReadonlyFieldDto New(string name, int count)
        => new(name, count);

    private KeyedReadonlyFieldDto()
    { }

    private KeyedReadonlyFieldDto(string name, int count)
    {
        _name = name;
        _count = count;
    }
}

[MessagePackObject(true, AllowPrivate = true, SuppressSourceGeneration = true)]
public partial struct KeyedReadonlyFieldStruct
{
    private readonly string _name;

    [IgnoreMember] public string Name => _name;

    // A parameter that matches no member, so the readonly field has to be set after construction
    public KeyedReadonlyFieldStruct(string value)
        => _name = value;
}

[DataContract]
public sealed class KeyedObjectArgumentDto
{
    [DataMember] public string Name { get; }
    [DataMember] public int Count { get; }
    public object? CountArgument { get; }

    public KeyedObjectArgumentDto(string name, object? count)
    {
        Name = name;
        CountArgument = count;
        Count = count is int c ? c : -1;
    }
}

[DataContract]
public sealed class KeyedNullableArgumentDto(string name, int? count)
{
    [DataMember] public string Name { get; } = name;
    [DataMember] public int? Count { get; } = count;
}

[DataContract]
public sealed class KeyedSharedMemberArgumentsDto
{
    [DataMember] public string Name { get; }
    public string OtherName { get; }

    // Both parameters bind to Name: binding is case-insensitive
    public KeyedSharedMemberArgumentsDto(string name, string NAME)
    {
        Name = name;
        OtherName = NAME;
    }
}
