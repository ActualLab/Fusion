using ActualLab.Tests;

namespace ActualLab.Fusion.Tests;

public class FusionBuilderTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public void NonSingletonComputeServiceWithMethodHandlerIsRejected(ServiceLifetime lifetime)
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddComputeService<MethodHandlerService>(lifetime);

        // assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*must be registered as a singleton*");
    }

    [Theory]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public void NonSingletonComputeServiceWithInterfaceHandlerIsRejected(ServiceLifetime lifetime)
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddComputeService<InterfaceHandlerService>(lifetime);

        // assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*must be registered as a singleton*");
    }

    [Fact]
    public void ScopedComputeServiceWithoutHandlersIsAccepted()
    {
        // arrange
        var services = new ServiceCollection();

        // act
        services.AddFusion().AddComputeService<PlainService>(ServiceLifetime.Scoped);

        // assert
        services.Should().Contain(d => d.ServiceType == typeof(PlainService) && d.Lifetime == ServiceLifetime.Scoped);
    }

    [Fact]
    public void ScopedComputeServiceWithHandlersOptOutIsAccepted()
    {
        // arrange
        var services = new ServiceCollection();

        // act
        services.AddFusion().AddComputeService<MethodHandlerService>(ServiceLifetime.Scoped, hasCommandHandlers: false);

        // assert
        services.Should().Contain(d => d.ServiceType == typeof(MethodHandlerService) && d.Lifetime == ServiceLifetime.Scoped);
    }

    [Fact]
    public void SingletonComputeServiceWithHandlersIsAccepted()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        fusion.AddComputeService<MethodHandlerService>();

        // assert
        fusion.Commander.Handlers
            .Should().Contain(h => h.GetHandlerServiceType() == typeof(MethodHandlerService));
    }

    [Theory]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public void NonSingletonAddServiceWithHandlersIsRejected(ServiceLifetime lifetime)
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddService<MethodHandlerService>(lifetime);

        // assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*must be registered as a singleton*");
    }

    [Fact]
    public void NonSingletonAddServiceWithHandlersOptOutIsAccepted()
    {
        // arrange
        var services = new ServiceCollection();

        // act
        services.AddFusion().AddService<MethodHandlerService>(ServiceLifetime.Scoped, hasCommandHandlers: false);

        // assert
        services.Should().Contain(d => d.ServiceType == typeof(MethodHandlerService) && d.Lifetime == ServiceLifetime.Scoped);
    }

    // Nested types

    public record FusionBuilderTestCommand : ICommand<Unit>;

    public class MethodHandlerService : IComputeService, IHasDisposeStatus
    {
        public bool IsDisposed => false;

        [CommandHandler]
        public virtual Task OnCommand(FusionBuilderTestCommand command, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    public class InterfaceHandlerService : IComputeService, IHasDisposeStatus,
        ICommandHandler<FusionBuilderTestCommand>
    {
        public bool IsDisposed => false;

        public Task OnCommand(FusionBuilderTestCommand command, CommandContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    public class PlainService : IComputeService, IHasDisposeStatus
    {
        public bool IsDisposed => false;

        [ComputeMethod]
        public virtual Task<int> Get(int value)
            => Task.FromResult(value);
    }
}
