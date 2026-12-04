namespace ActualLab.Tests.Text;

public class ReflectionFormatProviderTest
{
    [Fact]
    public void FormatShouldResolvePropertiesByName()
    {
        // arrange
        var person = new Person("Bob", 42);

        // act
        var text = string.Format(ReflectionFormatProvider.Instance, "{0:Name} is {0:Age:D3}", person);

        // assert
        text.Should().Be("Bob is 042");
    }

    [Fact]
    public void FormatShouldFallBackToRegularFormattingForUnknownMembers()
    {
        // act
        var formattable = string.Format(ReflectionFormatProvider.Instance, "{0:D3}", 7);
        var plain = string.Format(ReflectionFormatProvider.Instance, "{0:Missing}", new object[] { new Plain() });
        var nullValue = ReflectionFormatProvider.Instance.Format("Name", null, null);

        // assert
        formattable.Should().Be("007");
        plain.Should().Be("plain");
        nullValue.Should().BeEmpty();
    }

    [Fact]
    public void GetFormatShouldReturnSelfOnlyForCustomFormatter()
    {
        // arrange
        var provider = ReflectionFormatProvider.Instance;

        // act
        var customFormatter = provider.GetFormat(typeof(ICustomFormatter));
        var numberFormat = provider.GetFormat(typeof(System.Globalization.NumberFormatInfo));

        // assert
        customFormatter.Should().BeSameAs(provider);
        numberFormat.Should().BeNull();
    }

    // Nested types

    public sealed record Person(string Name, int Age);

    private sealed class Plain
    {
        public override string ToString() => "plain";
    }
}
