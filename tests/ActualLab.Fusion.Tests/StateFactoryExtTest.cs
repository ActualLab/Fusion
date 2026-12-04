namespace ActualLab.Fusion.Tests;

public class StateFactoryExtTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private static readonly TimeSpan WaitDuration = TimeSpan.FromSeconds(5);

    [Fact]
    public void NewMutableShouldUseInitialValueOrOutput()
    {
        // arrange
        var stateFactory = CreateServices().StateFactory();
        var error = new InvalidOperationException("Initial error.");

        // act
        var byValue = stateFactory.NewMutable(5, "mutable-by-value");
        var byOutput = stateFactory.NewMutable(Result.NewError<int>(error), "mutable-by-output");
        var byDefault = stateFactory.NewMutable<string>();
        var initialValue = byValue.Value;
        byValue.Value = 6;

        // assert
        initialValue.Should().Be(5);
        byValue.Value.Should().Be(6);
        byValue.Category.Should().Be("mutable-by-value");
        byOutput.Error.Should().BeSameAs(error);
        byOutput.Category.Should().Be("mutable-by-output");
        byDefault.Value.Should().BeNull();
    }

    [Theory]
    [InlineData(false, "none", false)]
    [InlineData(false, "value", false)]
    [InlineData(false, "output", false)]
    [InlineData(false, "none", true)]
    [InlineData(false, "value", true)]
    [InlineData(false, "output", true)]
    [InlineData(true, "none", false)]
    [InlineData(true, "value", false)]
    [InlineData(true, "output", false)]
    [InlineData(true, "none", true)]
    [InlineData(true, "value", true)]
    [InlineData(true, "output", true)]
    public async Task NewComputedShouldProduceWorkingState(bool passesState, string initialKind, bool hasUpdateDelayer)
    {
        // arrange
        var stateFactory = CreateServices().StateFactory();
        var gate = TaskCompletionSourceExt.New<Unit>();
        var category = $"computed-{passesState}-{initialKind}-{hasUpdateDelayer}";
        var initialError = new InvalidOperationException("Initial error.");
        var updateDelayer = FixedDelayer.NextTick;
        Func<CancellationToken, Task<int>> computer = async ct => {
            await gate.Task.WaitAsync(ct).ConfigureAwait(false);
            return 42;
        };
        Func<ComputedState<int>, CancellationToken, Task<int>> stateComputer = (_, ct) => computer(ct);

        // act
        using var state = (passesState, initialKind, hasUpdateDelayer) switch {
            (false, "none", false) => stateFactory.NewComputed(computer, category),
            (false, "value", false) => stateFactory.NewComputed(7, computer, category),
            (false, "output", false) => stateFactory.NewComputed(
                Result.NewError<int>(initialError), computer, category),
            (false, "none", true) => stateFactory.NewComputed(updateDelayer, computer, category),
            (false, "value", true) => stateFactory.NewComputed(7, updateDelayer, computer, category),
            (false, "output", true) => stateFactory.NewComputed(
                Result.NewError<int>(initialError), updateDelayer, computer, category),
            (true, "none", false) => stateFactory.NewComputed(stateComputer, category),
            (true, "value", false) => stateFactory.NewComputed(7, stateComputer, category),
            (true, "output", false) => stateFactory.NewComputed(
                Result.NewError<int>(initialError), stateComputer, category),
            (true, "none", true) => stateFactory.NewComputed(updateDelayer, stateComputer, category),
            (true, "value", true) => stateFactory.NewComputed(7, updateDelayer, stateComputer, category),
            (true, "output", true) => stateFactory.NewComputed(
                Result.NewError<int>(initialError), updateDelayer, stateComputer, category),
            _ => throw new ArgumentOutOfRangeException(nameof(initialKind)),
        };
        var initialOutput = state.Computed.Output;
        gate.SetResult(default);
        using var cts = new CancellationTokenSource(WaitDuration);
        await state.Computed.When(x => x == 42, cts.Token);

        // assert
        state.Category.Should().Be(category);
        state.Value.Should().Be(42);
        switch (initialKind) {
        case "value":
            initialOutput.Value.Should().Be(7);
            break;
        case "output":
            initialOutput.Error.Should().BeSameAs(initialError);
            break;
        default:
            initialOutput.Value.Should().Be(0);
            break;
        }
        if (hasUpdateDelayer)
            state.UpdateDelayer.Should().BeSameAs(updateDelayer);
    }
}
