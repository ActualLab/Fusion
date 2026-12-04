namespace ActualLab.Tests.CommandR;

public class PreparedCommandHandlerTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task PrepareShouldRunBeforeHandler()
    {
        // arrange
        await using var services = CreateServices();
        var command = new PreparedCommand(MustFailPrepare: false);

        // act
        var result = await services.Commander().Call(command);

        // assert
        result.Should().Be("prepared");
        command.Steps.Should().Equal("Prepare", "Handle");
    }

    [Fact]
    public async Task FailedPrepareShouldSkipHandler()
    {
        // arrange
        await using var services = CreateServices();
        var command = new PreparedCommand(MustFailPrepare: true);

        // act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => services.Commander().Call(command));

        // assert
        error.Message.Should().Be("Prepare failed.");
        command.Steps.Should().Equal("Prepare");
    }

    // Private methods

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Handler>();
        services.AddCommander().AddHandlers<Handler>();
        return services.BuildServiceProvider();
    }

    // Nested types

    public sealed record PreparedCommand(bool MustFailPrepare) : ICommand<string>, IPreparedCommand
    {
        public List<string> Steps { get; } = [];

        public Task Prepare(CommandContext context, CancellationToken cancellationToken)
        {
            Steps.Add("Prepare");
            if (MustFailPrepare)
                throw new InvalidOperationException("Prepare failed.");

            context.Items.KeylessSet("prepared");
            return Task.CompletedTask;
        }
    }

    public sealed class Handler : ICommandHandler<PreparedCommand>
    {
        public Task OnCommand(PreparedCommand command, CommandContext context, CancellationToken cancellationToken)
        {
            command.Steps.Add("Handle");
            context.SetResult(context.Items.KeylessGet<string>()!);
            return Task.CompletedTask;
        }
    }
}
