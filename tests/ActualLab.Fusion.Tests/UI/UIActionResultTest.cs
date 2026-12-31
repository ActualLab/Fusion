using ActualLab.Fusion.UI;

namespace ActualLab.Fusion.Tests.UI;

public class UIActionResultTest
{
    [Fact]
    public void SuccessfulResultShouldExposeValueAndActionData()
    {
        // arrange
        var command = new UIDivideCommand(6, 2);
        using var cts = new CancellationTokenSource();
        var action = new UIAction<int>(command, CpuClock.Instance, Task.FromResult(3), cts.Token);
        var completedAt = action.StartedAt + TimeSpan.FromSeconds(2);

        // act
        var result = new UIActionResult<int>(action, Result.New(3), completedAt);
        IUIActionResult untypedResult = result;
        var (value, error) = result;

        // assert
        result.Value.Should().Be(3);
        result.ValueOrDefault.Should().Be(3);
        result.HasValue.Should().BeTrue();
        result.HasError.Should().BeFalse();
        result.Error.Should().BeNull();
        value.Should().Be(3);
        error.Should().BeNull();
        untypedResult.Value.Should().Be(3);
        untypedResult.ValueOrNull.Should().Be(3);
        untypedResult.UntypedAction.Should().BeSameAs(action);
        result.GetUntypedValueOrErrorBox().Should().Be(3);
        result.ActionId.Should().Be(action.ActionId);
        result.Command.Should().BeSameAs(command);
        result.StartedAt.Should().Be(action.StartedAt);
        result.CompletedAt.Should().Be(completedAt);
        result.Duration.Should().Be(TimeSpan.FromSeconds(2));
        result.CancellationToken.Should().Be(cts.Token);
        result.ToString().Should().Contain($"#{action.ActionId}").And.Contain("Duration");
    }

    [Fact]
    public void FailedResultShouldExposeError()
    {
        // arrange
        var command = new UIDivideCommand(1, 0);
        var error = new DivideByZeroException();
        var action = new UIAction<int>(command, CpuClock.Instance, Task.FromException<int>(error), default);

        // act
        var result = new UIActionResult<int>(action, Result.NewError<int>(error), action.StartedAt);
        IResult untypedResult = result;
        untypedResult.Deconstruct(out var untypedValue, out var untypedError);

        // assert
        result.HasError.Should().BeTrue();
        result.HasValue.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
        result.ValueOrDefault.Should().Be(0);
        result.Duration.Should().Be(TimeSpan.Zero);
        untypedValue.Should().BeNull();
        untypedResult.ValueOrNull.Should().BeNull();
        untypedError.Should().BeSameAs(error);
        Assert.Throws<DivideByZeroException>(() => result.Value);
    }
}
