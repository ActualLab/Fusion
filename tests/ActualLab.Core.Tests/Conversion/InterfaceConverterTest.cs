using System.Globalization;
using ActualLab.Conversion;
using ActualLab.Conversion.Internal;

namespace ActualLab.Tests.Conversion;

public class InterfaceConverterTest
{
    [Fact]
    public void ConvertShouldDelegateToInterface()
    {
        // arrange
        var converter = InterfaceConverter.New(new PositiveToStringConverter());

        // act
        var result = converter.Convert(3);
        var untypedResult = converter.ConvertUntyped(4);
        var resultOpt = converter.TryConvert(5);
        var failedOpt = converter.TryConvert(-1);

        // assert
        result.Should().Be("3");
        untypedResult.Should().Be("4");
        resultOpt.Should().Be(Option.Some("5"));
        failedOpt.HasValue.Should().BeFalse();
    }

    [Fact]
    public void TryConvertUntypedShouldRejectWrongSourceType()
    {
        // arrange
        var converter = InterfaceConverter.New(new PositiveToStringConverter());

        // act
        var resultOpt = converter.TryConvertUntyped(6);
        var wrongTypeOpt = converter.TryConvertUntyped("6");

        // assert
        resultOpt.Should().Be(Option.Some<object?>("6"));
        wrongTypeOpt.HasValue.Should().BeFalse();
    }

#if !NETFRAMEWORK
    [Fact]
    public void DefaultConvertShouldThrowWhenTryConvertFails()
    {
        // arrange
        var converter = InterfaceConverter.New(new PositiveToStringConverter());

        // act
        var error = Assert.Throws<InvalidOperationException>(() => converter.Convert(-1));

        // assert
        error.Message.Should().Contain("not convertable");
    }
#endif

    // Nested types

    private sealed class PositiveToStringConverter : IConverter<int, string>
    {
        public Option<string> TryConvert(int source)
            => source > 0 ? Option.Some(source.ToString(CultureInfo.InvariantCulture)) : default;
#if NETFRAMEWORK
        public string Convert(int source)
            => TryConvert(source).IsSome(out var value) ? value : throw new InvalidOperationException("not convertable");
#endif
    }
}
