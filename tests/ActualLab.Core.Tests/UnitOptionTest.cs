namespace ActualLab.Tests;

public class UnitOptionTest
{
    [Fact]
    public void AssumeValidValuesShouldBeEqual()
    {
        // arrange
        var other = new AssumeValid();

        // act
        var isEqual = AssumeValid.Option == other;
        var isNotEqual = AssumeValid.Option != other;

        // assert
        isEqual.Should().BeTrue();
        isNotEqual.Should().BeFalse();
        AssumeValid.Option.Equals((object)other).Should().BeTrue();
        AssumeValid.Option.Equals((object)ParseOrNone.Option).Should().BeFalse();
        AssumeValid.Option.GetHashCode().Should().Be(other.GetHashCode());
    }

    [Fact]
    public void ParseOrNoneValuesShouldBeEqual()
    {
        // arrange
        var other = new ParseOrNone();

        // act
        var isEqual = ParseOrNone.Option == other;
        var isNotEqual = ParseOrNone.Option != other;

        // assert
        isEqual.Should().BeTrue();
        isNotEqual.Should().BeFalse();
        ParseOrNone.Option.Equals((object)other).Should().BeTrue();
        ParseOrNone.Option.Equals((object)Generate.Option).Should().BeFalse();
        ParseOrNone.Option.GetHashCode().Should().Be(other.GetHashCode());
    }

    [Fact]
    public void GenerateValuesShouldBeEqual()
    {
        // arrange
        var other = new Generate();

        // act
        var isEqual = Generate.Option == other;
        var isNotEqual = Generate.Option != other;

        // assert
        isEqual.Should().BeTrue();
        isNotEqual.Should().BeFalse();
        Generate.Option.Equals((object)other).Should().BeTrue();
        Generate.Option.Equals((object)AssumeValid.Option).Should().BeFalse();
        Generate.Option.GetHashCode().Should().Be(other.GetHashCode());
    }
}
