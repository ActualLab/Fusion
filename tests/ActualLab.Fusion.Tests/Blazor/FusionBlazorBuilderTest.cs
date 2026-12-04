using ActualLab.Fusion.Blazor;
using ActualLab.Fusion.UI;

namespace ActualLab.Fusion.Tests.Blazor;

public class FusionBlazorBuilderTest
{
    [Fact]
    public void AddBlazorShouldRegisterServicesOnce()
    {
        // arrange
        var services = new ServiceCollection();
        var fusion = services.AddFusion();
        var configureCallCount = 0;

        // act
        var blazor = fusion.AddBlazor();
        fusion.AddBlazor(_ => configureCallCount++);

        // assert
        blazor.Services.Should().BeSameAs(services);
        blazor.Fusion.Services.Should().BeSameAs(services);
        configureCallCount.Should().Be(1);
        foreach (var serviceType in new[] {
            typeof(UICommander),
            typeof(UIActionFailureTracker),
            typeof(UIActionFailureTracker.Options),
            typeof(JSRuntimeInfo),
            typeof(RenderModeHelper),
            typeof(CircuitHub),
        })
            services.Count(x => x.ServiceType == serviceType).Should().Be(1, serviceType.Name);
    }

    [Fact]
    public async Task AddBlazorServicesShouldResolveWithoutJSRuntime()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddFusion().AddBlazor();
        await using var serviceProvider = services.BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();
        var scopedServices = scope.ServiceProvider;

        // act
        var jsRuntimeInfo = scopedServices.GetRequiredService<JSRuntimeInfo>();
        var circuitHub = scopedServices.GetRequiredService<CircuitHub>();
        var renderModeHelper = scopedServices.GetRequiredService<RenderModeHelper>();

        // assert
        jsRuntimeInfo.Runtime.Should().BeNull();
        circuitHub.UICommander.Should().BeSameAs(scopedServices.GetRequiredService<UICommander>());
        renderModeHelper.CurrentMode.Should().BeNull();
    }
}
