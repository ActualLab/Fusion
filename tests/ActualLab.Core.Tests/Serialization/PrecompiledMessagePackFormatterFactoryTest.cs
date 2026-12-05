using ActualLab.Serialization.Internal;
using ActualLab.Tests.Serialization;
using MessagePack;

[assembly: MessagePackGenericFormatter(
    typeof(PrecompiledMessagePackFormatterFactoryTest.TaggedValue<>),
    typeof(PrecompiledMessagePackFormatterFactoryTest.TaggedValueFormatter<,,>))]
// An identical duplicate is accepted, as the generator accepts it
[assembly: MessagePackGenericFormatter(
    typeof(PrecompiledMessagePackFormatterFactoryTest.TaggedValue<>),
    typeof(PrecompiledMessagePackFormatterFactoryTest.TaggedValueFormatter<,,>))]
// Invalid: the formatter doesn't implement IMessagePackFormatter, so the mapping is ignored
[assembly: MessagePackGenericFormatter(
    typeof(PrecompiledMessagePackFormatterFactoryTest.Plain<>),
    typeof(PrecompiledMessagePackFormatterFactoryTest.NotAFormatter<,,>))]
[assembly: MessagePackGenericFormatter(typeof(PrecompiledMessagePackFormatterFactoryTest.Plain<>), null!)]

namespace ActualLab.Tests.Serialization;

// Every test uses its own closed type: the registrations and the resolvers' caches are process-wide
public partial class PrecompiledMessagePackFormatterFactoryTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void MappedTypeShouldGetItsFormatterWithoutRoots()
    {
        // arrange
        var serializer = MessagePackByteSerializer.Default;

        // act
        var (data, value) = RoundTrip(serializer, new TaggedValue<int>(5, "source"));

        // assert
        data.Should().Equal([0x05], "the mapped formatter writes the bare value, not a [value, tag] array");
        value.Should().Be(new TaggedValue<int>(5, "custom"));
    }

    [Fact]
    public void RegisteredUseShouldBeServedByItsFactory()
    {
        // arrange
        PrecompiledMessagePackFormatterFactory.Register<TaggedValue<long>>(TaggedValueFormatterFactory.Instance);
        var serializer = MessagePackByteSerializer.Default;

        // act
        var (data, value) = RoundTrip(serializer, new TaggedValue<long>(7, "source"));

        // assert
        data.Should().Equal([0x07]);
        value.Should().Be(new TaggedValue<long>(7, "registered"));
    }

    [Fact]
    public void AotInstanceShouldThrowForUnregisteredUse()
    {
        // arrange
        var serializer = new MessagePackByteSerializer(MessagePackByteSerializer.DefaultOptions with {
            Resolver = MessagePackByteSerializer.NewResolver(new ChainFactory(
                PrecompiledMessagePackFormatterFactory.AotInstance, DefaultMessagePackFormatterFactory.Instance)),
        });

        // act
        var write = () => serializer.Write(new TaggedValue<short>(1, "source")).Dispose();

        // assert
        write.Should().Throw<MessagePackSerializationException>().WithMessage("*no serialization roots*");
    }

    [Fact]
    public void InvalidMappingShouldBeIgnored()
    {
        // arrange
        var serializer = MessagePackByteSerializer.Default;

        // act
        var (data, value) = RoundTrip(serializer, new Plain<int>(5));

        // assert
        data.Should().Equal([0x91, 0x05], "MessagePack's generated formatter writes a one-item array");
        value.Should().Be(new Plain<int>(5));
    }

    [Fact]
    public void KeyedSerializerShouldKeepMappedFormatter()
    {
        // arrange
        var serializer = MessagePackByteSerializer.DefaultKeyed;

        // act
        var (data, value) = RoundTrip(serializer, new TaggedValue<byte>(3, "source"));

        // assert
        data.Should().Equal([0x03], "StringKey would write a map");
        value.Should().Be(new TaggedValue<byte>(3, "custom"));
    }

    // Private methods

    private static (byte[] Data, T Value) RoundTrip<T>(IByteSerializer serializer, T value)
        where T : class
    {
        using var buffer = serializer.Write(value);
        var data = buffer.WrittenMemory.ToArray();
        var readData = new ReadOnlyMemory<byte>(data);
        return (data, serializer.Read<T>(ref readData));
    }

    // Nested types

    // MessagePack's source generator registers its own formatter for this type, with another layout
    [MessagePackObject]
    public sealed record TaggedValue<T>([property: Key(0)] T Value, [property: Key(1)] string Tag);

    [MessagePackObject]
    public sealed record TaggedValueHolder([property: Key(0)] TaggedValue<int> Item);

    [MessagePackObject]
    public sealed record Plain<T>([property: Key(0)] T Value);

    [MessagePackObject]
    public sealed record PlainHolder([property: Key(0)] Plain<int> Item);

    public sealed class NotAFormatter<TWriteBuffer, TReadBuffer, T> { }

    public sealed partial class TaggedValueFormatter<TWriteBuffer, TReadBuffer, T>
        : IMessagePackFormatter<TWriteBuffer, TReadBuffer, TaggedValue<T>>
    {
        private IMessagePackFormatter<TWriteBuffer, TReadBuffer, T> _formatter = null!;

        public string Tag { get; set; } = "custom";

        public void Initialize(MessagePackFormatterResolver resolver)
            => _formatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, T>();

        public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, TaggedValue<T> value)
            => _formatter.Serialize(ref buffer, ref state, value.Value);

        public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref TaggedValue<T> value)
        {
            var item = default(T)!;
            _formatter.Deserialize(ref buffer, ref state, ref item);
            value = new TaggedValue<T>(item, Tag);
        }
    }

    public sealed class TaggedValueFormatterFactory : MessagePackFormatterFactory
    {
        public static readonly TaggedValueFormatterFactory Instance = new();

#if NET9_0_OR_GREATER
        public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
            => type == typeof(TaggedValue<long>)
                ? new TaggedValueFormatter<TWriteBuffer, TReadBuffer, long>() { Tag = "registered" }
                : null;
#endif

        public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
        {
            if (valueType != typeof(TaggedValue<long>))
                return null;

            var formatterType = typeof(TaggedValueFormatter<,,>)
                .MakeGenericType(writeBufferType, readBufferType, typeof(long));
            var formatter = Activator.CreateInstance(formatterType)!;
            formatterType.GetProperty("Tag")!.SetValue(formatter, "registered");
            return formatter;
        }
    }

    private sealed class ChainFactory(params MessagePackFormatterFactory[] factories) : MessagePackFormatterFactory
    {
#if NET9_0_OR_GREATER
        public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
            => factories
                .Select(f => f.CreateFormatter<TWriteBuffer, TReadBuffer>(type))
                .FirstOrDefault(f => f is not null);
#endif

        public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
            => factories
                .Select(f => f.CreateFormatter(writeBufferType, readBufferType, valueType))
                .FirstOrDefault(f => f is not null);
    }
}
