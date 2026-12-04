namespace ActualLab.Tests.CommandR;

public class CommanderExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task CallOverloadsShouldAgree()
    {
        // arrange
        await using var services = CreateServices();
        var commander = services.Commander();

        // act
        var typedResult = await commander.Call(new SquareCommand(3));
        var typedOutermostResult = await commander.Call(new SquareCommand(4), isOutermost: true);
        var untypedTask = commander.Call((ICommand)new SquareCommand(5));
        await untypedTask;
        var untypedOutermostTask = commander.Call((ICommand)new SquareCommand(6), isOutermost: true);
        await untypedOutermostTask;

        // assert
        typedResult.Should().Be(9);
        typedOutermostResult.Should().Be(16);
        ((Task<int>)untypedTask).Result.Should().Be(25);
        ((Task<int>)untypedOutermostTask).Result.Should().Be(36);
    }

    [Fact]
    public async Task RunShouldReturnCompletedContext()
    {
        // arrange
        await using var services = CreateServices();
        var commander = services.Commander();

        // act
        var context = await commander.Run(new SquareCommand(3));
        var outermostContext = await commander.Run(new SquareCommand(4), isOutermost: true);

        // assert
        context.IsCompleted.Should().BeTrue();
        context.UntypedResult.Value.Should().Be(9);
        context.IsOutermost.Should().BeTrue();
        outermostContext.UntypedResult.Value.Should().Be(16);
        outermostContext.IsOutermost.Should().BeTrue();
    }

    [Fact]
    public async Task RunShouldCaptureErrorInsteadOfThrowing()
    {
        // arrange
        await using var services = CreateServices();
        var commander = services.Commander();

        // act
        var context = await commander.Run(new SquareCommand(-1));

        // assert
        context.UntypedResult.Error.Should().BeOfType<ArgumentOutOfRangeException>();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => commander.Call(new SquareCommand(-1)));
    }

    [Fact]
    public async Task StartShouldReturnContextThatCompletesLater()
    {
        // arrange
        await using var services = CreateServices();
        var commander = services.Commander();

        // act
        var context = commander.Start(new SquareCommand(7));
        var outermostContext = commander.Start(new SquareCommand(8), isOutermost: true);
        await context.UntypedResultTask.WaitAsync(TimeSpan.FromSeconds(5));
        await outermostContext.UntypedResultTask.WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        context.UntypedCommand.Should().Be(new SquareCommand(7));
        context.UntypedResult.Value.Should().Be(49);
        outermostContext.UntypedResult.Value.Should().Be(64);
    }

    [Fact]
    public async Task NestedCallShouldBeOutermostOnlyWhenRequested()
    {
        // arrange
        await using var services = CreateServices();
        var commander = services.Commander();

        // act
        var nested = await commander.Call(new NestedCommand(IsOutermost: false));
        var outermost = await commander.Call(new NestedCommand(IsOutermost: true));

        // assert
        nested.Should().BeFalse();
        outermost.Should().BeTrue();
    }

    // Private methods

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Handlers>();
        services.AddCommander().AddHandlers<Handlers>();
        return services.BuildServiceProvider();
    }

    // Nested types

    public sealed record SquareCommand(int Value) : ICommand<int>;

    public sealed record NestedCommand(bool IsOutermost) : ICommand<bool>;

    public sealed class Handlers : ICommandHandler<SquareCommand>, ICommandHandler<NestedCommand>
    {
        public Task OnCommand(SquareCommand command, CommandContext context, CancellationToken cancellationToken)
        {
            if (command.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(command));

            context.SetResult(command.Value * command.Value);
            return Task.CompletedTask;
        }

        public async Task OnCommand(NestedCommand command, CommandContext context, CancellationToken cancellationToken)
        {
            var innerContext = await context.Commander
                .Run(new SquareCommand(2), command.IsOutermost, cancellationToken)
                .ConfigureAwait(false);
            context.SetResult(innerContext.IsOutermost);
        }
    }
}
