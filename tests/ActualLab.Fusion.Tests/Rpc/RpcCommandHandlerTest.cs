using ActualLab.Rpc;
using ActualLab.Rpc.Testing;

namespace ActualLab.Fusion.Tests.Rpc;

public class RpcCommandHandlerTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact, Regression]
    public async Task NestedCommandOfClassClientShouldNotRunRemotely()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddRpc().AddClient(typeof(ClassClient));
            s.AddSingleton<OuterHandler>();
            s.AddCommander().AddHandlers<ClassClient>().AddHandlers<OuterHandler>();
        });
        await services.GetRequiredService<RpcTestClient>()
            .GetConnection(x => !x.IsBackend).ClientPeer.WhenConnected();

        // act + assert
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => services.Commander().Call(new ClassClient_Outer()).WaitAsync(TimeSpan.FromSeconds(10)));
        error.Message.Should().StartWith("Nested command").And.Contain(nameof(ClassClient_Run));
    }

    // Nested types

    // ReSharper disable once InconsistentNaming
    public record ClassClient_Outer : ICommand<Unit>;

    // ReSharper disable once InconsistentNaming
    public record ClassClient_Run : ICommand<Unit>;

    public class ClassClient : IRpcService, ICommandService
    {
        [CommandHandler]
        public virtual Task OnRun(ClassClient_Run command, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    public sealed class OuterHandler(ICommander commander) : ICommandHandler<ClassClient_Outer>
    {
        public Task OnCommand(ClassClient_Outer command, CommandContext context, CancellationToken cancellationToken)
            => commander.Call(new ClassClient_Run(), cancellationToken);
    }
}
