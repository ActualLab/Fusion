using ActualLab.Fusion.Blazor;
using Microsoft.AspNetCore.Components;

namespace ActualLab.Fusion.Tests.Blazor;

public class CircuitHubTest
{
    [Fact]
    public async Task DispatcherShouldThrowBeforeInitialize()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddFusion().AddBlazor();
        await using var serviceProvider = services.BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();
        var circuitHub = scope.ServiceProvider.GetRequiredService<CircuitHub>();

        // act
        var readDispatcher = () => circuitHub.Dispatcher;
        var readSafeDispatcher = () => circuitHub.SafeDispatcher;
        var readRenderMode = () => circuitHub.RenderMode;

        // assert
        readDispatcher.Should().Throw<InvalidOperationException>();
        readSafeDispatcher.Should().Throw<InvalidOperationException>();
        readRenderMode.Should().Throw<InvalidOperationException>();
        circuitHub.WhenInitialized.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task InitializeShouldSetDispatcherAndRenderModeOnce()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddFusion().AddBlazor();
        await using var serviceProvider = services.BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();
        var circuitHub = scope.ServiceProvider.GetRequiredService<CircuitHub>();
        var dispatcher = Dispatcher.CreateDefault();
        var renderMode = RenderModeDef.ByKey["s"];

        // act
        circuitHub.Initialize(dispatcher, renderMode);
        circuitHub.Initialize(dispatcher, renderMode);
        var reinitialize = () => circuitHub.Initialize(dispatcher, RenderModeDef.ByKey["w"]);

        // assert
        circuitHub.WhenInitialized.IsCompleted.Should().BeTrue();
        circuitHub.Dispatcher.Should().BeSameAs(dispatcher);
        circuitHub.RenderMode.Should().BeSameAs(renderMode);
        reinitialize.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task InitializeShouldFailAfterDisposal()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddFusion().AddBlazor();
        await using var serviceProvider = services.BuildServiceProvider();
        var circuitHub = new CircuitHub(serviceProvider);
        await circuitHub.DisposeAsync();

        // act
        var initialize = () => circuitHub.Initialize(Dispatcher.CreateDefault(), RenderModeDef.Default);

        // assert
        initialize.Should().Throw<ObjectDisposedException>();
        circuitHub.WhenInitialized.IsCompleted.Should().BeFalse();
    }
}
