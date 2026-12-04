using ActualLab.Fusion.UI;
using ActualLab.Time.Testing;

namespace ActualLab.Fusion.Tests.UI;

public class UIActionTest
{
    [Fact]
    public async Task UIActionShouldExposeResultOnlyAfterCompletion()
    {
        // arrange
        using var clock = new TestClock(TimeSpan.FromDays(1));
        var command = new UIDivideCommand(4, 2);
        var resultSource = TaskCompletionSourceExt.New<int>();
        using var cts = new CancellationTokenSource();

        // act
        var action = new UIAction<int>(command, clock, resultSource.Task, cts.Token);
        var runningText = action.ToString();
        var runningResult = action.Result;
        resultSource.SetResult(2);
        await action.WhenCompleted();

        // assert
        action.Command.Should().BeSameAs(command);
        action.CancellationToken.Should().Be(cts.Token);
        (action.StartedAt - Moment.CpuNow).Should().BeGreaterThan(TimeSpan.FromHours(23));
        runningResult.Should().BeNull();
        runningText.Should().Contain("still running");
        action.Result.Should().NotBeNull();
        action.UntypedResult.Should().BeSameAs(action.Result);
        action.Result!.Value.Should().Be(2);
        action.ToString().Should().NotContain("still running").And.Contain($"#{action.ActionId}");
    }

    [Fact]
    public void ActionIdShouldIncreaseWithEachAction()
    {
        var command = new UIDivideCommand(1, 1);
        var clock = CpuClock.Instance;

        // act
        var first = new UIAction<int>(command, clock, Task.FromResult(1), default);
        var second = new UIAction<int>(command, clock, Task.FromResult(1), default);

        // assert
        second.ActionId.Should().BeGreaterThan(first.ActionId);
    }

    [Fact]
    public async Task UIActionShouldCaptureFailureAsErrorResult()
    {
        var command = new UIDivideCommand(1, 0);

        // act
        var action = new UIAction<int>(
            command, CpuClock.Instance, Task.FromException<int>(new DivideByZeroException()), default);
        await action.WhenCompleted();

        // assert
        action.Result!.HasError.Should().BeTrue();
        action.Result.Error.Should().BeOfType<DivideByZeroException>();
    }
}
