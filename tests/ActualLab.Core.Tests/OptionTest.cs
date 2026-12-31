namespace ActualLab.Tests;

public class OptionTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void BasicTest()
    {
        var o1 = Option.None<int>();
        o1.ValueOrDefault.Should().Be(0);

        var o2 = Option.None<int?>();
        o2.ValueOrDefault.Should().Be(null);

        var o3 = Option.None<string>();
        o2.ValueOrDefault.Should().Be(null);
    }

    [Fact]
    public void CastShouldKeepNullOfNullableType()
    {
        // act
        var stringOption = Option.Some<object?>(null).Cast<string?>();
        var intOption = Option.Some<object?>(null).Cast<int?>();

        // assert
        stringOption.HasValue.Should().BeTrue();
        stringOption.ValueOrDefault.Should().BeNull();
        intOption.HasValue.Should().BeTrue();
        Assert.Throws<InvalidCastException>(() => Option.Some<object?>(null).Cast<int>());
        Assert.Throws<InvalidCastException>(() => Option.Some<object?>("").Cast<int?>());
    }
}
