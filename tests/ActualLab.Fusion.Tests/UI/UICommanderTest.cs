using ActualLab.Fusion.UI;

namespace ActualLab.Fusion.Tests.UI;

public class UICommanderTest(ITestOutputHelper @out) : UITestBase(@out)
{
    [Fact]
    public async Task CallShouldReturnCommandResult()
    {
        // arrange
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var uiCommander = scope.ServiceProvider.UICommander();

        // act
        var typedResult = await uiCommander.Call(new UIDivideCommand(10, 2));
        var untypedResult = await uiCommander.Call((ICommand)new UIDivideCommand(9, 3));

        // assert
        typedResult.Should().Be(5);
        untypedResult.Should().Be(3);
    }

    [Fact]
    public async Task RunShouldCaptureCommandError()
    {
        // arrange
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var uiCommander = scope.ServiceProvider.UICommander();
        var command = new UIDivideCommand(1, 0);

        // act
        var typedResult = await uiCommander.Run(command);
        var untypedResult = await uiCommander.Run((ICommand)command);
        var callError = await Assert.ThrowsAsync<DivideByZeroException>(() => uiCommander.Call(command));
        var untypedCallError = await Assert.ThrowsAsync<DivideByZeroException>(
            () => uiCommander.Call((ICommand)command));

        // assert
        typedResult.HasError.Should().BeTrue();
        typedResult.Error.Should().BeOfType<DivideByZeroException>();
        typedResult.Command.Should().BeSameAs(command);
        untypedResult.HasError.Should().BeTrue();
        untypedResult.Error.Should().BeOfType<DivideByZeroException>();
        callError.Message.Should().Contain("by zero");
        untypedCallError.Message.Should().Contain("by zero");
    }

    [Fact]
    public async Task StartShouldRegisterActionInUIActionTracker()
    {
        // arrange
        await using var services = CreateServices();
        using var scope = services.CreateScope();
        var uiCommander = scope.ServiceProvider.UICommander();
        var uiActionTracker = scope.ServiceProvider.UIActionTracker();

        // act
        var typedAction = uiCommander.Start(new UIDivideCommand(8, 4));
        var typedLastAction = uiActionTracker.LastAction.Value;
        var typedResult = await typedAction.ResultTask;
        var untypedAction = uiCommander.Start((ICommand)new UIDivideCommand(6, 3));
        var untypedLastAction = uiActionTracker.LastAction.Value;
        await untypedAction.WhenCompleted();

        // assert
        uiCommander.UIActionTracker.Should().BeSameAs(uiActionTracker);
        uiCommander.Clock.Should().BeSameAs(uiActionTracker.Clock);
        typedLastAction.Should().BeSameAs(typedAction);
        typedResult.Value.Should().Be(2);
        untypedAction.Should().BeOfType<UIAction<int>>();
        untypedLastAction.Should().BeSameAs(untypedAction);
        untypedAction.UntypedResult!.Value.Should().Be(2);
        uiActionTracker.LastResult.Value.Should().BeSameAs(untypedAction.UntypedResult);
        uiActionTracker.RunningActionCount.Should().Be(0);
    }
}
