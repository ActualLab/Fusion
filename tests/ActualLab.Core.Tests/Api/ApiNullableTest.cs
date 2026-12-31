#if !NETFRAMEWORK // These types live in ActualLab.Serialization.MemoryPack
namespace ActualLab.Tests.Api;

public class ApiNullableTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void ApiNullable8FromOptionShouldReturnApiNullable8()
    {
        // act
        ApiNullable8<long> some = ApiNullable8.From(Option.Some(1L));
        ApiNullable8<long> none = ApiNullable8.From(Option.None<long>());

        // assert
        some.Value.Should().Be(1L);
        none.HasValue.Should().BeFalse();
    }

    [Fact]
    public void BasicTest()
    {
        Test(0);
        Test(10);
        Test(0L);
        Test(10L);

        void Test<T>(T value)
            where T : struct
        {
            // act + assert: ApiNullable<T>.Null
            var v1 = ApiNullable<T>.Null.AssertPassesThroughAllSerializers(Out);
            v1.HasValue.Should().BeFalse();
            v1.Value.Should().BeNull();
            v1.Should().Be((T?)null);
            v1.Should().Be(((T?)null).ToApiNullable());
            v1.Should().Be(ApiNullable.Null<T>());
            v1.Should().Be(ApiNullable.From((T?)null));
            v1.IsValue(out _).Should().BeFalse();
            v1.ToOption().Should().Be(Option.None<T>());

            // act + assert: ApiNullable8<T>.Null
            var v2 = ApiNullable8<T>.Null.AssertPassesThroughAllSerializers(Out);
            v2.HasValue.Should().BeFalse();
            v2.Value.Should().BeNull();
            v2.Should().Be((T?)null);
            v2.Should().Be(((T?)null).ToApiNullable8());
            v2.Should().Be(ApiNullable8.Null<T>());
            v2.Should().Be(ApiNullable8.From((T?)null));
            v1.IsValue(out _).Should().BeFalse();
            v2.ToOption().Should().Be(Option.None<T>());

            // act + assert: ApiNullable<T> with value
            v1 = ApiNullable.Value(value).AssertPassesThroughAllSerializers(Out);
            v1.Should().Be(new(true, value));
            v1.Should().Be(value);
            v1.Should().Be((T?)value);
            v1.Should().Be(((T?)value).ToApiNullable());
            v1.Should().Be(ApiNullable.Value(value));
            v1.Should().Be(ApiNullable.From((T?)value));
            v1.IsValue(out var x1).Should().BeTrue();
            x1.Should().Be(value);
            v1.ToOption().Should().Be(Option.Some(value));

            // act + assert: ApiNullable8<T> with value
            v2 = ApiNullable8.Value(value).AssertPassesThroughAllSerializers(Out);
            v2.Should().Be(new(true, value));
            v2.Should().Be(value);
            v2.Should().Be((T?)value);
            v2.Should().Be(((T?)value).ToApiNullable8());
            v2.Should().Be(ApiNullable8.Value(value));
            v2.Should().Be(ApiNullable8.From((T?)value));
            v2.IsValue(out var x2).Should().BeTrue();
            x2.Should().Be(value);
            v2.ToOption().Should().Be(Option.Some(value));
        }
    }
}

#endif
