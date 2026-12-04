using ActualLab.Interception;
using ActualLab.Interception.Serialization;

namespace ActualLab.Tests.Serialization;

public class ByteSerializerCurrentTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void ScopeShouldRestorePreviousSerializer()
    {
        // assert: no current serializer
        ByteSerializer.Current.Should().BeNull();
        Assert.Throws<InvalidOperationException>(() => ByteSerializer.GetCurrent());

        // act + assert: nested scopes
        using (MessagePackByteSerializer.Default.Activate()) {
            ByteSerializer.GetCurrent().Should().BeSameAs(MessagePackByteSerializer.Default);
            using (SystemJsonSerializer.Default.Activate())
                ByteSerializer.Current.Should().BeSameAs(SystemJsonSerializer.Default);
            ByteSerializer.Current.Should().BeSameAs(MessagePackByteSerializer.Default);
        }

        // assert: scope is restored
        ByteSerializer.Current.Should().BeNull();
    }

    [Fact]
    public void TypedSerializerShouldExposeRootSerializer()
    {
        // arrange
        var serializer = new MessagePackByteSerializer(MessagePackByteSerializer.DefaultOptions);
        var typed = serializer.ToTyped<UniSerialized<int>>();

        // act
        var data = typed.Write(UniSerialized.New(5));
        var copy = typed.Read(data.WrittenMemory, out _);

        // assert
        copy.Value.Should().Be(5);
        ByteSerializer.Current.Should().BeNull();
    }

    [Fact]
    public void DirectlyCreatedTypedSerializerShouldHandleOtherTypes()
    {
        // arrange
        var typed = new MessagePackByteSerializer<int>(MessagePackByteSerializer.DefaultOptions, typeof(int));

        // act
        var data = typed.Write("abc", typeof(string));
        var copy = typed.Read(data.WrittenMemory, typeof(string), out _);

        // assert
        copy.Should().Be("abc");
    }

    [Fact]
    public void ConverterShouldRequireCurrentSerializerOfItsFormat()
    {
        // arrange
        var value = UniSerialized.New(5);

        // act + assert
        Assert.Throws<InvalidOperationException>(() => System.Text.Json.JsonSerializer.Serialize(value));
        using (MessagePackByteSerializer.Default.Activate())
            Assert.Throws<InvalidOperationException>(() => System.Text.Json.JsonSerializer.Serialize(value));
    }

    [Fact]
    public void UnscopedMethodsShouldRequireExplicitActivation()
    {
        // arrange
        var serializer = new MessagePackByteSerializer(MessagePackByteSerializer.DefaultOptions);
        var value = UniSerialized.New(5);
        var buffer = new ArrayPoolBuffer<byte>(ArrayPools.SharedBytePool, mustClear: false);

        // act + assert: unscoped write without activation
        Assert.ThrowsAny<Exception>(() => serializer.WriteUnscoped(buffer, value, typeof(UniSerialized<int>)));

        // act + assert: inside an activation scope
        buffer.Reset();
        using (serializer.Activate()) {
            ByteSerializer.Current.Should().BeSameAs(serializer);
            serializer.WriteUnscoped(buffer, value, typeof(UniSerialized<int>));
            ByteSerializer.Current.Should().BeSameAs(serializer);
            var copy = (UniSerialized<int>)serializer
                .ReadUnscoped(buffer.WrittenMemory, typeof(UniSerialized<int>), out _)!;
            copy.Value.Should().Be(5);
        }

        // assert: scope is restored
        ByteSerializer.Current.Should().BeNull();
    }

    [Fact]
    public void TypedSerializerShouldActivateRootSerializer()
    {
        // arrange
        var serializer = new MessagePackByteSerializer(MessagePackByteSerializer.DefaultOptions);
        var typed = serializer.ToTyped<UniSerialized<string>>();
        var buffer = new ArrayPoolBuffer<byte>(ArrayPools.SharedBytePool, mustClear: false);

        // act + assert: inside an activation scope
        using (typed.Root.Activate()) {
            ByteSerializer.Current.Should().BeSameAs(serializer);
            typed.WriteUnscoped(buffer, UniSerialized.New("abc"));
            typed.ReadUnscoped(buffer.WrittenMemory, out _).Value.Should().Be("abc");
        }

        // assert: scope is restored
        ByteSerializer.Current.Should().BeNull();
    }

    [Fact]
    public void JsonConverterShouldHonorNamingPolicyOnRead()
    {
        // arrange
        var options = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = new PrefixNamingPolicy() };
        var serializer = new SystemJsonSerializer(options);

        // act
        var json = serializer.Write(UniSerialized.New(5), typeof(UniSerialized<int>));
        var copy = (UniSerialized<int>)serializer.Read(json, typeof(UniSerialized<int>))!;

        // assert
        json.Should().Be("""{"prefix_Json":"5"}""");
        copy.Value.Should().Be(5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArgumentListSerializerShouldScopeUniSerializedItems(bool needsPolymorphism)
    {
        // arrange
        var serializer = new ByteArgumentListSerializer(MessagePackByteSerializer.Default);
        var bag = PropertyBag.Empty.Set("Key", "Value");
        // Only polymorphic lists keep the actual type of an object argument
        var arguments = needsPolymorphism
            ? ArgumentList.New<object>(bag)
            : ArgumentList.New<PropertyBag>(bag);

        // act
        var data = serializer.Serialize(arguments, needsPolymorphism);
        var copy = serializer.Deserialize(data, arguments.Type, needsPolymorphism);

        // assert
        copy.GetUntyped(0).Should().BeOfType<PropertyBag>()
            .Which.Get<string>("Key").Should().Be("Value");
    }

    // Nested types

    private sealed class PrefixNamingPolicy : System.Text.Json.JsonNamingPolicy
    {
        public override string ConvertName(string name) => "prefix_" + name;
    }
}
