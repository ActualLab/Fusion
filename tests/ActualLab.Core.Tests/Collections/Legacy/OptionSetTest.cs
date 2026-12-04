namespace ActualLab.Tests.Collections.Legacy;

#pragma warning disable CS0618 // ImmutableOptionSet / OptionSet are obsolete, but still tested here

public class OptionSetTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void StringTest()
    {
        // arrange
        var options = new OptionSet();
        options = options.PassThroughAllSerializers();
        options.Items.Count.Should().Be(0);

        // act + assert: set "A"
        options.Set("A");
        options = options.AssertPassesThroughAllSerializers(o => {
            o.Get<string>().Should().Be("A");
            o.GetOrDefault("").Should().Be("A");
            o.Items.Count.Should().Be(1);
        });

        // act + assert: set "B"
        options.Set("B");
        options = options.AssertPassesThroughAllSerializers(o => {
            o.Get<string>().Should().Be("B");
            o.GetOrDefault("").Should().Be("B");
            o.Items.Count.Should().Be(1);
        });

        // act + assert: remove
        options.Remove<string>();
        options = options.AssertPassesThroughAllSerializers(o => {
            o.Get<string>().Should().BeNull();
            o.GetOrDefault("").Should().Be("");
            o.Items.Count.Should().Be(0);
        });

        // act + assert: clear
        options.Set("C");
        options.Clear();
        options.Items.Count.Should().Be(0);
    }

    [Fact]
    public void StructTest()
    {
        // arrange
        var options = new OptionSet();
        options = options.PassThroughAllSerializers();
        options.Items.Count.Should().Be(0);

        // We use Int64 type here b/c JSON serializer
        // deserializes integers to this type.

        // act + assert: set 1L
        options.Set(1L);
        options = options.AssertPassesThroughAllSerializers(o => {
            o.GetOrDefault<long>().Should().Be(1L);
            o.GetOrDefault(-1L).Should().Be(1L);
            o.Items.Count.Should().Be(1);
        });

        // act + assert: set 2L
        options.Set(2L);
        options = options.AssertPassesThroughAllSerializers(o => {
            o.GetOrDefault<long>().Should().Be(2L);
            o.GetOrDefault(-1L).Should().Be(2L);
            o.Items.Count.Should().Be(1);
        });

        // act + assert: remove
        options.Remove<long>();
        options = options.AssertPassesThroughAllSerializers(o => {
            o.GetOrDefault<long>().Should().Be(0L);
            o.GetOrDefault(-1L).Should().Be(-1L);
            o.Items.Count.Should().Be(0);
        });

        // act + assert: clear
        options.Set(3L);
        options.Clear();
        options.Items.Count.Should().Be(0);
    }

    [Fact]
    public void SetManyTest()
    {
        // arrange
        var options = new OptionSet();
        options.Set(1L);
        options.Set("A");
        var copy = new OptionSet();

        // act
        copy.SetMany(options);

        // assert
        copy.Items.Count.Should().Be(2);
        copy.GetOrDefault<long>().Should().Be(1L);
        copy.Get<string>().Should().Be("A");
    }
}
