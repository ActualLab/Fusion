using ActualLab.Fusion.Blazor;
using ActualLab.Testing.Logging;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace ActualLab.Fusion.Tests.Blazor;

[Regression]
public class StatefulComponentLifecycleTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task SuspendStateHasChangedShouldSuppressRenders()
    {
        // arrange
        await using var services = CreateServices();
        using var renderer = new TestRenderer(services);
        var component = await renderer.Render<RenderCounter>();
        var renderCount = component.RenderCount;

        // act
        var (suspendedRenderCount, resumedRenderCount) = await renderer.Dispatcher.InvokeAsync(() => {
            using (ComponentExt.SuspendStateHasChanged(component)) {
                // The nested call must not resume anything on its disposal
                using (ComponentExt.SuspendStateHasChanged(component))
                    component.Refresh();
                component.Refresh();
            }
            var suspendedCount = component.RenderCount;
            component.Refresh();
            return (suspendedCount, component.RenderCount);
        });

        // assert
        suspendedRenderCount.Should().Be(renderCount);
        resumedRenderCount.Should().Be(renderCount + 1);
    }

    [Theory]
    [InlineData((ComputedStateComponentOptions)0, 0)]
    [InlineData(ComputedStateComponentOptions.UseParametersSetRenderPoint, 1)]
    [InlineData(ComputedStateComponentOptions.UseParametersSetAsyncRenderPoint, 1)]
    [InlineData(ComputedStateComponentOptions.UseAllRenderPoints, 2)]
    public async Task EveryRenderPointShouldHaveItsOwnOption(ComputedStateComponentOptions options, int expectedCount)
    {
        // arrange
        await using var services = CreateServices();
        using var renderer = new TestRenderer(services);
        var component = await renderer.Render<ComputedComponent>();
        await TestExt.When(() => component.LastRenderedValue.Should().Be(1), Timeout);
        component.SetOptions(options);

        // act
        var renderCount = await renderer.Dispatcher.InvokeAsync(async () => {
            var oldRenderCount = component.RenderCount;
            await component.SetParametersAsync(ParameterView.FromDictionary(
                new Dictionary<string, object?>(StringComparer.Ordinal) { [nameof(ComputedComponent.Key)] = 1 }));
            return component.RenderCount - oldRenderCount;
        });

        // assert
        renderCount.Should().Be(expectedCount);
        renderer.Errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposeShouldReleaseStateAndDisposeOnlyOwnedOne(bool ownsState)
    {
        // arrange
        await using var services = CreateServices();
        var state = services.StateFactory().NewComputed<int>(FixedDelayer.NextTick, _ => Task.FromResult(1));
        var component = new SharedStateComponent();
        component.Initialize(state, ownsState);

        // act
        await component.DisposeAsync();
        await component.DisposeAsync(); // Must be safe to call twice

        // assert
        state.IsDisposed.Should().Be(ownsState);
        if (ownsState)
            return;

        component.EventCount = 0;
        await state.Recompute();
        component.EventCount.Should().Be(0);
        state.Dispose();
    }

    [Fact]
    public async Task DisposeShouldWorkWithoutState()
    {
        // arrange
        var component = new SharedStateComponent();

        // act
        var dispose = async () => await component.DisposeAsync();

        // assert
        await dispose.Should().NotThrowAsync();
    }

    [Fact]
    public async Task MutableStateUpdateDuringInitializationShouldNotFail()
    {
        // arrange
        var log = new CapturingLoggerProvider();
        await using var services = CreateServices(log);
        using var renderer = new TestRenderer(services);

        // act
        var component = await renderer.Render<MixedComponent>();

        // assert
        await TestExt.When(() => component.LastRenderedValue.Should().Be(5), Timeout);
        await renderer.Dispatcher.InvokeAsync(() => component.Update(7));
        await TestExt.When(() => component.LastRenderedValue.Should().Be(7), Timeout);
        renderer.Errors.Should().BeEmpty();
        log.Content.Should().NotContain(nameof(NullReferenceException));
    }

    // Private methods

    private static ServiceProvider CreateServices(CapturingLoggerProvider? log = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => {
            if (log is not null)
                logging.AddProvider(log);
        });
        services.AddFusion().AddBlazor();
        return services.BuildServiceProvider();
    }

    // Nested types

    public sealed class RenderCounter : ComponentBase
    {
        public int RenderCount { get; private set; }

        public void Refresh()
            => StateHasChanged();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => RenderCount++;
    }

    public sealed class ComputedComponent : ComputedStateComponent<int>
    {
        [Parameter] public int Key { get; set; }

        public int RenderCount { get; private set; }
        public int LastRenderedValue { get; private set; }

        public void SetOptions(ComputedStateComponentOptions options)
            => Options = options;

        protected override Task<int> ComputeState(CancellationToken cancellationToken)
            => Task.FromResult(1);

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            RenderCount++;
            LastRenderedValue = State.ValueOrDefault;
        }
    }

    public sealed class SharedStateComponent : StatefulComponentBase
    {
        public int EventCount { get; set; }

        public void Initialize(IState state, bool ownsState)
        {
            OwnsState = ownsState;
            StateChanged = (_, _) => EventCount++;
            SetState(state, StateEventKind.All);
            StateChanged = (_, _) => { }; // The original handler must be removed anyway
        }
    }

    public sealed class MixedComponent : MixedStateComponent<int, int>
    {
        public int LastRenderedValue { get; private set; }

        public void Update(int value)
            => MutableState.Value = value;

        protected override void OnInitialized()
            => Update(5);

        protected override async Task<int> ComputeState(CancellationToken cancellationToken)
            => await MutableState.Use(cancellationToken).ConfigureAwait(false);

        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => LastRenderedValue = State.ValueOrDefault;
    }
}
