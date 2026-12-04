namespace ActualLab.Tests.Collections.Legacy;

#pragma warning disable CS0618 // ImmutableOptionSet / OptionSet are obsolete, but still tested here

public class ImmutableOptionSetTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void StringTest()
    {
        // arrange
        var o = new ImmutableOptionSet();
        o = o.PassThroughAllSerializers();
        o.Items.Count.Should().Be(0);
        o.Should().Be(o);

        // act + assert: set "A"
        var o1 = o.Set("A");
        o1 = o1.AssertPassesThroughAllSerializers(x => {
            x.Get<string>().Should().Be("A");
            x.GetOrDefault("").Should().Be("A");
            x.Items.Count.Should().Be(1);
            x.Should().Be(x);
            x.Should().NotBe(o);
        });

        // act + assert: set "B"
        var o2 = o1.Set("B");
        o2 = o2.AssertPassesThroughAllSerializers(x => {
            x.Get<string>().Should().Be("B");
            x.GetOrDefault("").Should().Be("B");
            x.Items.Count.Should().Be(1);
            x.Should().Be(x);
            x.Should().NotBe(o1);
            x.Should().NotBe(o);
        });

        // act + assert: remove
        var o3 = o2.Remove<string>();
        o3.AssertPassesThroughAllSerializers(x => {
            x.Get<string>().Should().BeNull();
            x.GetOrDefault("").Should().Be("");
            x.Items.Count.Should().Be(0);
            x.Should().Be(x);
            x.Should().NotBe(o1);
            x.Should().NotBe(o2);
        });
    }

    [Fact]
    public void StructTest()
    {
        // arrange
        var options = new ImmutableOptionSet();
        options = options.PassThroughAllSerializers();
        options.Items.Count.Should().Be(0);

        // We use Int64 type here b/c JSON serializer
        // deserializes integers to this type.

        // act + assert: set 1L
        options = options.Set(1L);
        options = options.AssertPassesThroughAllSerializers(o => {
            o.GetOrDefault<long>().Should().Be(1L);
            o.GetOrDefault(-1L).Should().Be(1L);
            o.Items.Count.Should().Be(1);
        });

        // act + assert: set 2L
        options = options.Set(2L);
        options = options.AssertPassesThroughAllSerializers(o => {
            o.GetOrDefault<long>().Should().Be(2L);
            o.GetOrDefault(-1L).Should().Be(2L);
            o.Items.Count.Should().Be(1);
        });

        // act + assert: remove
        options = options.Remove<long>();
        options.AssertPassesThroughAllSerializers(o => {
            o.GetOrDefault<long>().Should().Be(0L);
            o.GetOrDefault(-1L).Should().Be(-1L);
            o.Items.Count.Should().Be(0);
        });
    }

    [Fact]
    public void SetManyTest()
    {
        // arrange
        var options = new ImmutableOptionSet().Set(1L).Set("A");

        // act
        var copy = new ImmutableOptionSet().SetMany(options);

        // assert
        copy.Items.Count.Should().Be(2);
        copy.GetOrDefault<long>().Should().Be(1L);
        copy.Get<string>().Should().Be("A");
    }
}
