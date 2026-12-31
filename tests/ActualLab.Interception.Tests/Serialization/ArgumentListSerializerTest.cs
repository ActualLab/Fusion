using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ActualLab.Interception;
using ActualLab.Interception.Serialization;

namespace ActualLab.Tests.Interception.Serialization;

public class ArgumentListSerializerTest
{
    private static readonly SystemJsonSerializer BaseSerializer = SystemJsonSerializer.Default;

    public static TheoryData<ArgumentListSerializer> Serializers { get; } = new() {
        new ByteArgumentListSerializer(BaseSerializer),
        new TextArgumentListSerializer(BaseSerializer),
        new TextArgumentListSerializerNP(BaseSerializer),
    };

    [Theory]
    [MemberData(nameof(Serializers))]
    public void NestedSerializeShouldNotAffectOuterOne(ArgumentListSerializer serializer)
    {
        // arrange
        var nestedData = new List<byte[]>();
        var arguments = ArgumentList.New("before", new NestedCallItem(() => {
            nestedData.Add(serializer.Serialize(ArgumentList.New("nested"), false));
            var nestedBuffer = ArgumentListSerializer.GetWriteBuffer();
            serializer.Serialize(ArgumentList.New("nested"), false, nestedBuffer);
            nestedData.Add(ArgumentListSerializer.GetWriteBufferMemory(nestedBuffer).ToArray());
        }), "after");

        for (var i = 0; i < 3; i++) {
            nestedData.Clear();

            // act
            var buffer = ArgumentListSerializer.GetWriteBuffer();
            serializer.Serialize(arguments, false, buffer);
            var data = ArgumentListSerializer.GetWriteBufferMemory(buffer);

            // assert
            var copy = serializer.Deserialize(data, arguments.Type, false);
            copy.Get<string>(0).Should().Be("before");
            copy.Get<string>(2).Should().Be("after");
            nestedData.Should().HaveCount(2);
            foreach (var item in nestedData)
                serializer.Deserialize(item, ArgumentList.New("").Type, false).Get<string>(0).Should().Be("nested");
        }
    }

    [Theory]
    [MemberData(nameof(Serializers))]
    public void SerializeShouldWorkAfterError(ArgumentListSerializer serializer)
    {
        // arrange
        var arguments = ArgumentList.New("a", new NestedCallItem(() => throw new InvalidOperationException("Test")));

        // act
        Assert.ThrowsAny<Exception>(() => serializer.Serialize(arguments, false));
        var data = serializer.Serialize(ArgumentList.New("b"), false);

        // assert
        serializer.Deserialize(data, ArgumentList.New("").Type, false).Get<string>(0).Should().Be("b");
    }

    [Fact]
    public void WriteBufferShouldNotBeSharedWhileItIsUsed()
    {
        // act
        var buffer1 = ArgumentListSerializer.GetWriteBuffer();
        var buffer2 = ArgumentListSerializer.GetWriteBuffer();
        buffer1.Add(1);
        buffer2.Add(2);

        // assert
        ArgumentListSerializer.GetWriteBufferMemory(buffer1).ToArray().Should().Equal(1);
        ArgumentListSerializer.GetWriteBufferMemory(buffer2).ToArray().Should().Equal(2);
        ArgumentListSerializer.GetWriteBuffer().Should().BeSameAs(buffer1, "it's the first one put back");
    }

    [Fact]
    public void PolymorphicNullShouldNotShiftNextArguments()
    {
        // arrange
        var serializer = new TextArgumentListSerializer(BaseSerializer);
        var arguments = ArgumentList.New<object?, string, object?, CancellationToken>(null, "a", null, default);

        // act
        var data = serializer.Serialize(arguments, true);
        var copy = serializer.Deserialize(data, arguments.Type, true);

        // assert
        copy.GetUntyped(0).Should().BeNull();
        copy.GetUntyped(1).Should().Be("a");
        copy.GetUntyped(2).Should().BeNull();
    }

    [Fact]
    public void PolymorphicNullMustBeFollowedByDelimiter()
    {
        // arrange
        var serializer = new TextArgumentListSerializer(BaseSerializer);
        var argumentListType = ArgumentList.New<object?, string>(null, "a").Type;
        var data = Encoding.UTF8.GetBytes("/* @=0 */\"a\"");

        // act + assert
        Assert.ThrowsAny<Exception>(() => serializer.Deserialize(data, argumentListType, true));
    }

    // Nested types

    [JsonConverter(typeof(NestedCallItemConverter))]
    public sealed class NestedCallItem(Action onWrite)
    {
        public Action OnWrite { get; } = onWrite;
    }

    public sealed class NestedCallItemConverter : JsonConverter<NestedCallItem>
    {
        public override NestedCallItem Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            => new(() => { });

        public override void Write(Utf8JsonWriter writer, NestedCallItem value, JsonSerializerOptions options)
        {
            value.OnWrite.Invoke();
            writer.WriteStringValue("");
        }
    }
}
