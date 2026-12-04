namespace ActualLab.Tests.Collections;

public class PropertyBagTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void StringTest()
    {
        // arrange
        var o = new PropertyBag();
        o = o.PassThroughAllSerializers();
        o.Count.Should().Be(0);

        // act + assert: set "A"
        var o1 = o.KeylessSet("A");
        o1 = o1.AssertPassesThroughAllSerializers(x => {
            x.KeylessGet<string>().Should().Be("A");
            x.KeylessGet("").Should().Be("A");
            x.Count.Should().Be(1);
        });

        // act + assert: set "B"
        var o2 = o1.KeylessSet("B");
        o2 = o2.AssertPassesThroughAllSerializers(x => {
            x.KeylessGet<string>().Should().Be("B");
            x.KeylessGet("").Should().Be("B");
            x.Count.Should().Be(1);
        });

        // act + assert: set a Symbol
        var s = new Symbol("S");
        var o3 = o2.KeylessSet(s);
        o3 = o3.AssertPassesThroughAllSerializers(x => {
            x.KeylessGet<string>().Should().Be("B");
            x.KeylessGet("").Should().Be("B");
            x.KeylessGet<Symbol>().Should().Be(s);
            x.Count.Should().Be(2);
        });

        // act + assert: remove
        var o4 = o3.KeylessRemove<Symbol>().KeylessRemove<string>();
        o4.AssertPassesThroughAllSerializers(x => {
            x.KeylessGet<string>().Should().BeNull();
            x.KeylessGet("").Should().Be("");
            x.Count.Should().Be(0);
        });
    }

    [Fact]
    public void StructTest()
    {
        // arrange
        var o = new PropertyBag();
        o = o.PassThroughAllSerializers();
        o.Count.Should().Be(0);

        // We use Int64 type here b/c JSON serializer
        // deserializes integers to this type.

        // act + assert: set 1L
        o = o.KeylessSet(0L);
        o = o.KeylessSet(1L);
        o = o.AssertPassesThroughAllSerializers(x => {
            x.KeylessGet<long>().Should().Be(1L);
            x.KeylessGet(-1L).Should().Be(1L);
            x.Count.Should().Be(1);
        });

        // act + assert: set 2L
        o = o.KeylessSet(2L);
        o = o.AssertPassesThroughAllSerializers(x => {
            x.KeylessGet<long>().Should().Be(2L);
            x.KeylessGet(-1L).Should().Be(2L);
            x.Count.Should().Be(1);
        });

        // act + assert: remove
        o = o.KeylessRemove<long>();
        o.AssertPassesThroughAllSerializers(x => {
            x.KeylessGet<long>().Should().Be(0L);
            x.KeylessGet(-1L).Should().Be(-1L);
            x.Count.Should().Be(0);
        });

        // act + assert: remove a missing item
        o = o.KeylessRemove<long>();
        o.Count.Should().Be(0);

        // act + assert: long and long? are separate keys
        o.KeylessGet<long>().Should().Be(0L);
        o.KeylessGet<long?>().Should().Be(null);
        o = o.KeylessSet(1L);
        o = o.KeylessSet((long?)2L);
        o.Count.Should().Be(2);
        o.KeylessGet<long>().Should().Be(1L);
        o.KeylessGet<long?>().Should().Be(2L);
        o = o.KeylessSet((long?)null);
        o.Count.Should().Be(1);
        o.KeylessGet<long>().Should().Be(1L);
        o.KeylessGet<long?>().Should().Be(null);

        // act + assert: remove
        o = o.KeylessRemove<long>();
        o.Count.Should().Be(0);
    }

    [Fact]
    public void SetManyTest()
    {
        // arrange
        var o = new PropertyBag().KeylessSet(1L).KeylessSet("A");

        // act
        var copy = new PropertyBag().SetMany(o);

        // assert
        copy.Count.Should().Be(2);
        copy.KeylessGet<long>().Should().Be(1L);
        copy.KeylessGet<string>().Should().Be("A");
    }
}
