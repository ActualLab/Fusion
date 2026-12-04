using System.Globalization;
using ActualLab.Conversion;

namespace ActualLab.Tests.Conversion;

public class BiConverterTest
{
    [Fact]
    public void NewShouldConvertBothWays()
    {
        // arrange
        var converter = BiConverter.New<int, string>(
            x => x.ToString(CultureInfo.InvariantCulture),
            s => int.Parse(s, CultureInfo.InvariantCulture));

        // act
        var forward = converter.Forward(42);
        var backward = converter.Backward("7");

        // assert
        forward.Should().Be("42");
        backward.Should().Be(7);
    }

    [Fact]
    public void InvertShouldSwapDirections()
    {
        // arrange
        var converter = BiConverter.New<int, string>(
            x => x.ToString(CultureInfo.InvariantCulture),
            s => int.Parse(s, CultureInfo.InvariantCulture));

        // act
        var inverted = converter.Invert();

        // assert
        inverted.Forward("5").Should().Be(5);
        inverted.Backward(5).Should().Be("5");
        inverted.Invert().Should().Be(converter);
    }

    [Fact]
    public void IdentityShouldBeCachedAndReturnInput()
    {
        // act
        var identity = BiConverter.Identity<string>();

        // assert
        identity.Should().Be(BiConverter.Identity<string>());
        identity.Forward("x").Should().Be("x");
        identity.Backward("y").Should().Be("y");
    }
}
