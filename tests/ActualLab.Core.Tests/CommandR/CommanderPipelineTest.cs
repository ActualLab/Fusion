using ActualLab.CommandR.Configuration;
using ActualLab.CommandR.Operations;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.CommandR;

[Regression]
public class CommanderPipelineTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task RepeatedAddHandlersShouldNotDuplicateHandlers()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddSingleton<PipelineService>();
        var commander = services.AddCommander();

        // act
        commander.AddHandlers<PipelineService>();
        commander.AddHandlers<PipelineService>();
        await using var serviceProvider = services.BuildServiceProvider();
        var pipelineService = serviceProvider.GetRequiredService<PipelineService>();
        var result = await serviceProvider.Commander().Call(new PipelineCommand());

        // assert
        result.Should().Be(1);
        pipelineService.FilterCallCount.Should().Be(1);
    }

    [Fact]
    public void RepeatedAddHandlersShouldKeepHandlersWithAnotherPriority()
    {
        // arrange
        var services = new ServiceCollection();
        var commander = services.AddCommander();
        var handlerCountBefore = commander.Handlers.Count;

        // act
        commander.AddHandlers<PipelineFilter>(1);
        commander.AddHandlers<PipelineFilter>(1);
        commander.AddHandlers<PipelineFilter>(2);

        // assert
        (commander.Handlers.Count - handlerCountBefore).Should().Be(2);
    }

    [Fact]
    public async Task PreFinalStateShouldPointToTheFinalHandler()
    {
        // arrange
        // The late filter has a lower priority than the final handler, so it follows it in the chain
        var services = new ServiceCollection();
        var commander = services.AddCommander();
        services.AddSingleton<PipelineService>();
        commander.AddHandlers<PipelineService>();
        services.AddSingleton<PipelineFilter>();
        commander.AddHandlers<PipelineFilter>(-1);
        await using var serviceProvider = services.BuildServiceProvider();
        var chain = serviceProvider.GetRequiredService<CommandHandlerResolver>()
            .GetCommandHandlerChain(new PipelineCommand());

        // act
        var state = new CommandExecutionState(chain).PreFinalState;
        var emptyState = new CommandExecutionState(CommandHandlerChain.Empty).PreFinalState;

        // assert
        chain.Items[^1].IsFilter.Should().BeTrue();
        state.NextHandler.Should().BeSameAs(chain.FinalHandler);
        emptyState.IsFinal.Should().BeTrue();
    }

    [Fact]
    public async Task RpcOutboundCallSetupShouldBeVisibleToTheFinalHandlerOnly()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddRpc();
        services.AddSingleton<PipelineService>();
        services.AddCommander().AddHandlers<PipelineService>();
        await using var serviceProvider = services.BuildServiceProvider();
        var pipelineService = serviceProvider.GetRequiredService<PipelineService>();
        var setup = new RpcOutboundCallSetup(serviceProvider.RpcHub().LocalPeer);

        // act
        await serviceProvider.Commander().Call(new PipelineCommand() { Setup = setup });

        // assert
        pipelineService.FilterSetup.Should().BeNull();
        pipelineService.HandlerSetup.Should().BeSameAs(setup);
    }

    [Fact]
    public async Task SynchronousHandlerErrorShouldKeepItsStackTrace()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddSingleton<PipelineService>();
        services.AddCommander().AddHandlers<PipelineService>();
        await using var serviceProvider = services.BuildServiceProvider();

        // act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => serviceProvider.Commander().Call(new PipelineCommand() { MustFail = true }));

        // assert
        error.StackTrace.Should().Contain(nameof(PipelineService.Fail));
    }

    // Nested types

    public sealed record PipelineCommand : ICommand<int>
    {
        public bool MustFail { get; init; }
        public RpcOutboundCallSetup? Setup { get; init; }
    }

    public sealed class PipelineService
    {
        private int _filterCallCount;

        public int FilterCallCount => _filterCallCount;
        public RpcOutboundCallSetup? FilterSetup { get; private set; }
        public RpcOutboundCallSetup? HandlerSetup { get; private set; }

        [CommandFilter(Priority = 10)]
        public Task OnFilter(
            PipelineCommand command, CommandContext context, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _filterCallCount);
            if (command.Setup is { } setup)
                context.Items.KeylessSet(setup);
            return context.InvokeRemainingHandlers(cancellationToken);
        }

        [CommandFilter(Priority = 5)]
        public Task OnInnerFilter(
            PipelineCommand command, CommandContext context, CancellationToken cancellationToken)
        {
            FilterSetup = RpcOutboundCallSetup.Value;
            return context.InvokeRemainingHandlers(cancellationToken);
        }

        [CommandHandler]
        public Task<int> OnCommand(PipelineCommand command, CancellationToken cancellationToken = default)
        {
            HandlerSetup = RpcOutboundCallSetup.Value;
            if (command.MustFail)
                Fail();
            return Task.FromResult(1);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Fail()
            => throw new InvalidOperationException("Command failed.");
    }

    public sealed class PipelineFilter : ICommandHandler<PipelineCommand>
    {
        [CommandFilter]
        public Task OnCommand(PipelineCommand command, CommandContext context, CancellationToken cancellationToken)
            => context.InvokeRemainingHandlers(cancellationToken);
    }
}
