using ActualLab.Conversion;

namespace ActualLab.Tests.Text;

public class SymbolTest
{
    [Fact]
    public void EmptySymbolsShouldBeEqualToDefault()
    {
        // act
        var fromNull = new Symbol(null);
        var fromEmpty = new Symbol("");

        // assert
        fromNull.Should().Be(Symbol.Empty);
        fromEmpty.Should().Be(Symbol.Empty);
        fromEmpty.IsEmpty.Should().BeTrue();
        fromEmpty.HashCode.Should().Be(0);
        fromEmpty.Value.Should().BeEmpty();
        fromEmpty.ToString().Should().BeEmpty();
    }

    [Fact]
    public void SymbolShouldCacheStringHashCode()
    {
        // act
        var symbol = new Symbol("abc");
        var precomputed = new Symbol("abc", symbol.HashCode);

        // assert
        symbol.IsEmpty.Should().BeFalse();
        symbol.HashCode.Should().Be("abc".GetHashCode());
        symbol.GetHashCode().Should().Be(symbol.HashCode);
        precomputed.Should().Be(symbol);
    }

    [Fact]
    public void OperatorsShouldCompareOrdinally()
    {
        // arrange
        Symbol a = "a";
        Symbol b = "b";
        Symbol a2 = new string('a', 1);

        // act
        var sum = a + b;

        // assert
        sum.Value.Should().Be("ab");
        (a == a2).Should().BeTrue();
        (a != b).Should().BeTrue();
        (a < b).Should().BeTrue();
        (a <= a2).Should().BeTrue();
        (b > a).Should().BeTrue();
        (b >= a).Should().BeTrue();
        a.CompareTo(b).Should().BeNegative();
        a.Equals((object)a2).Should().BeTrue();
        a.Equals((object)"a").Should().BeFalse();
    }

    [Fact]
    public void ConversionsShouldUseValue()
    {
        // arrange
        Symbol symbol = "x";

        // act
        string text = symbol;
        var converted = ((IConvertibleTo<string>)symbol).Convert();
        var orEmpty = Symbol.Empty.Or(symbol);
        var orSelf = symbol.Or("y");

        // assert
        text.Should().Be("x");
        converted.Should().Be("x");
        orEmpty.Should().Be(symbol);
        orSelf.Should().Be(symbol);
    }
}
