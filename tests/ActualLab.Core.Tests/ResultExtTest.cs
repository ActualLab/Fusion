namespace ActualLab.Tests;

public class ResultExtTest
{
    private static readonly InvalidOperationException Error = new("Failed.");

    [Fact]
    public async Task ToTaskShouldCompleteWithValue()
    {
        // arrange
        var result = Result.New(1);
        var untypedResult = Result.NewUntyped(1);

        // act
        var tasks = new[] {
            result.ToTask(),
            ((IResult<int>)result).ToTask(),
            untypedResult.ToTask<int>(),
            ((IResult)untypedResult).ToTask<int>(),
        };

        // assert
        foreach (var task in tasks) {
            task.IsCompletedSuccessfully.Should().BeTrue();
            (await task).Should().Be(1);
        }
    }

    [Fact]
    public async Task ToTaskShouldFaultWithError()
    {
        // arrange
        var result = Result.NewError<int>(Error);
        var untypedResult = Result.NewUntypedError(Error);

        // act
        var tasks = new[] {
            result.ToTask(),
            ((IResult<int>)result).ToTask(),
            untypedResult.ToTask<int>(),
            ((IResult)untypedResult).ToTask<int>(),
        };

        // assert
        foreach (var task in tasks) {
            task.IsFaulted.Should().BeTrue();
            (await Assert.ThrowsAsync<InvalidOperationException>(() => task)).Should().BeSameAs(Error);
        }
    }

    [Fact]
    public async Task ToValueTaskShouldCompleteWithValue()
    {
        // arrange
        var result = Result.New(1);
        var untypedResult = Result.NewUntyped(1);

        // act
        var valueTasks = new[] {
            result.ToValueTask(),
            ((IResult<int>)result).ToValueTask(),
            untypedResult.ToValueTask<int>(),
            ((IResult)untypedResult).ToValueTask<int>(),
        };

        // assert
        foreach (var valueTask in valueTasks) {
            valueTask.IsCompletedSuccessfully.Should().BeTrue();
            (await valueTask).Should().Be(1);
        }
    }

    [Fact]
    public async Task ToValueTaskShouldFaultWithError()
    {
        // arrange
        var result = Result.NewError<int>(Error);
        var untypedResult = Result.NewUntypedError(Error);

        // act
        var valueTasks = new[] {
            result.ToValueTask(),
            ((IResult<int>)result).ToValueTask(),
            untypedResult.ToValueTask<int>(),
            ((IResult)untypedResult).ToValueTask<int>(),
        };

        // assert
        foreach (var valueTask in valueTasks) {
            valueTask.IsFaulted.Should().BeTrue();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => valueTask.AsTask());
            error.Should().BeSameAs(Error);
        }
    }

    [Fact]
    public void IsValueUntypedShouldSplitValueAndError()
    {
        // arrange
        var valueResult = Result.NewUntyped(1);
        var errorResult = Result.NewUntypedError(Error);

        // act
        var isValue1 = valueResult.IsValueUntyped(out var value1);
        var isValue2 = ((IResult)valueResult).IsValueUntyped(out var value2, out var error2);
        var isValue3 = errorResult.IsValueUntyped(out _, out var error3);
        var isValue4 = ((IResult)errorResult).IsValueUntyped(out var value4);

        // assert
        isValue1.Should().BeTrue();
        value1.Should().Be(1);
        isValue2.Should().BeTrue();
        value2.Should().Be(1);
        error2.Should().BeNull();
        isValue3.Should().BeFalse();
        error3.Should().BeSameAs(Error);
        isValue4.Should().BeFalse();
        value4.Should().BeNull();
    }

    [Fact]
    public void IsValueShouldSplitValueAndError()
    {
        // arrange
        var valueResult = Result.New(1);
        var errorResult = Result.NewError<int>(Error);

        // act
        var isValue1 = ((IResult<int>)valueResult).IsValue(out var value1);
        var isValue2 = errorResult.IsValue(out _, out var error2);
        var isValue3 = ((IResult<int>)errorResult).IsValue(out _, out var error3);

        // assert
        isValue1.Should().BeTrue();
        value1.Should().Be(1);
        isValue2.Should().BeFalse();
        error2.Should().BeSameAs(Error);
        isValue3.Should().BeFalse();
        error3.Should().BeSameAs(Error);
    }

    [Fact]
    public void ThrowIfErrorShouldThrowOnlyForErrors()
    {
        // arrange
        var valueResult = Result.New(1);
        var errorResult = Result.NewError<int>(Error);
        var untypedErrorResult = Result.NewUntypedError(Error);

        // act
        valueResult.ThrowIfError();
        Result.NewUntyped(1).ThrowIfError();
        var throw1 = () => errorResult.ThrowIfError();
        var throw2 = () => untypedErrorResult.ThrowIfError();
        var throw3 = () => ((IResult)untypedErrorResult).ThrowIfError();

        // assert
        Assert.Throws<InvalidOperationException>(throw1).Should().BeSameAs(Error);
        Assert.Throws<InvalidOperationException>(throw2).Should().BeSameAs(Error);
        Assert.Throws<InvalidOperationException>(throw3).Should().BeSameAs(Error);
    }

    [Fact]
    public void TypedAndUntypedConversionsShouldPreserveError()
    {
        // arrange
        var errorResult = Result.NewError<int>(Error);
        var untypedErrorResult = Result.NewUntypedError(Error);

        // act
        var typed1 = untypedErrorResult.ToTypedResult<int>();
        var typed2 = ((IResult)untypedErrorResult).ToTypedResult<int>();
        var typed3 = ((IResult<int>)errorResult).ToTypedResult();
        var untyped1 = ((IResult)errorResult).ToUntypedResult();
        var untyped2 = untypedErrorResult.ToUntypedResult();

        // assert
        typed1.Error.Should().BeSameAs(Error);
        typed2.Error.Should().BeSameAs(Error);
        typed3.Error.Should().BeSameAs(Error);
        untyped1.Error.Should().BeSameAs(Error);
        untyped2.Error.Should().BeSameAs(Error);
    }
}
