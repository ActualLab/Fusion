namespace ActualLab.Tests;

public class ResultTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void ErrorTest()
    {
        var r = (Result<bool>)Result.NewError(typeof(bool), new InvalidOperationException("Test"));
        r.HasError.Should().BeTrue();
        r.Error.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("Test");
    }

    [Fact]
    public void UntypedValueShouldThrowOnError()
    {
        // arrange
        IResult result = new Result<int>(1);
        IResult errorResult = new Result<int>(0, new InvalidOperationException("Test"));

        // act + assert
        result.Value.Should().Be(1);
        Assert.Throws<InvalidOperationException>(() => errorResult.Value).Message.Should().Be("Test");
    }

    [Fact]
    public void ValueOrNullShouldBeNullOnError()
    {
        // arrange
        var error = new InvalidOperationException("Test");
        IResult[] results = [new Result<int>(1), Result.NewUntyped(1)];
        IResult[] errorResults = [new Result<int>(0, error), Result.NewUntypedError(error)];

        // act + assert
        foreach (var result in results) {
            result.ValueOrNull.Should().Be(1);
            result.IsValueUntyped(out var value).Should().BeTrue();
            value.Should().Be(1);
        }
        foreach (var result in errorResults) {
            result.ValueOrNull.Should().BeNull();
            result.IsValueUntyped(out var value, out var resultError).Should().BeFalse();
            value.Should().BeNull();
            resultError.Should().BeSameAs(error);
        }
    }
}
