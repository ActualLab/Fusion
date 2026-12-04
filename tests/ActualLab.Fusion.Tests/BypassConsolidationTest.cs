using ActualLab.CommandR.Operations;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class BypassConsolidationTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public void BypassAddsFlag()
    {
        // act + assert: flags
        CallOptions.Invalidate.HasFlag(CallOptions.BypassConsolidation).Should().BeFalse();
        CallOptions.BypassConsolidation.HasFlag(CallOptions.GetExisting).Should().BeFalse();

        // act + assert: Bypass() alone
        using (Consolidation.Bypass()) {
            ComputeContext.Current.CallOptions.Should().Be(CallOptions.BypassConsolidation);
            Invalidation.IsActive.Should().BeFalse();
        }

        // act + assert: Bypass() inside an invalidation scope
        var source = new InvalidationSource("test");
        using (Invalidation.Begin(source))
        using (Consolidation.Bypass()) {
            var context = ComputeContext.Current;
            context.CallOptions.Should().Be(CallOptions.Invalidate | CallOptions.BypassConsolidation);
            context.InvalidationSource.Value.Should().Be(source.Value);
            Invalidation.IsActive.Should().BeTrue();
        }
        using (Invalidation.Begin(bypassConsolidation: true, source)) {
            var context = ComputeContext.Current;
            context.CallOptions.Should().Be(CallOptions.Invalidate | CallOptions.BypassConsolidation);
            context.InvalidationSource.Value.Should().Be(source.Value);
        }

        // act + assert: an invalidation scope without the bypass
        using (Invalidation.Begin(bypassConsolidation: false))
            ComputeContext.Current.CallOptions.Should().Be(CallOptions.Invalidate);

        // act + assert: a capturing context
        // Captured invalidations are replayed without the flag, so it isn't added there
        using (new ComputeContext(new List<ServiceCall>()).Activate()) {
            var context = ComputeContext.Current;
            using (Consolidation.Bypass())
                ComputeContext.Current.Should().BeSameAs(context);
        }
    }

    [Fact]
    public async Task CaptureReturnsSource()
    {
        // arrange
        var services = CreateServices();
        var counterSum = services.GetRequiredService<CounterSumService>();
        counterSum[0].Set(1);

        // act + assert: capture the source
        var source = await CaptureSource(counterSum, 0);
        source.Should().NotBeAssignableTo<IConsolidatingComputed>();
        source.Value.Should().Be(1);
        var callCount = counterSum.GetC0CallCount;

        // act + assert: capture the target
        var target = (ConsolidatingComputed<int>)await Computed.Capture(() => counterSum.GetC0(0));
        target.Source.Should().BeSameAs(source);
        counterSum.GetC0CallCount.Should().Be(callCount);

        // act + assert: capture the source again
        (await CaptureSource(counterSum, 0)).Should().BeSameAs(source);
    }

    [Fact]
    public async Task CaptureCanBypassConsolidation()
    {
        // arrange
        var services = CreateServices();
        var counterSum = services.GetRequiredService<CounterSumService>();
        counterSum[0].Set(1);

        // act + assert: capture with bypassConsolidation
        var target = (ConsolidatingComputed<int>)await Computed.Capture(() => counterSum.GetC0(0));
        var source = await Computed.Capture(bypassConsolidation: true, () => counterSum.GetC0(0));
        source.Should().BeSameAs(target.Source);

        // act + assert: Bypass() inside a Capture scope
        // Bypass() can't be used inside a Capture scope: the computed would be captured into its own context
        await FluentActions.Awaiting(() => Computed.Capture(GetInBypassScope).AsTask())
            .Should().ThrowAsync<InvalidOperationException>();
        return;

        async Task<int> GetInBypassScope() {
            using var _ = Consolidation.Bypass();
            return await counterSum.GetC0(0);
        }
    }

    [Fact]
    public async Task GetExistingReturnsSource()
    {
        // arrange
        var services = CreateServices();
        var counterSum = services.GetRequiredService<CounterSumService>();
        counterSum[0].Set(1);

        // act + assert: before the target exists
        (await CaptureExisting(counterSum, 0, useConsolidationSource: true)).Should().BeNull();

        // act + assert: after the target exists
        var target = (ConsolidatingComputed<int>)await Computed.Capture(() => counterSum.GetC0(0));
        (await CaptureExisting(counterSum, 0, useConsolidationSource: true)).Should().BeSameAs(target.Source);
        (await CaptureExisting(counterSum, 0, useConsolidationSource: false)).Should().BeSameAs(target);
    }

    [Fact]
    public async Task SourceDependantSeesEveryInvalidation()
    {
        // arrange
        var services = CreateServices();
        var counterSum = services.GetRequiredService<CounterSumService>();
        counterSum[0].Set(1);

        // act + assert: capture
        var dependant = await Computed.Capture(() => counterSum.GetC0Source(0));
        dependant.Value.Should().Be(1);
        var target = (ConsolidatingComputed<int>)await Computed.Capture(() => counterSum.GetC0(0));

        // act + assert: invalidation
        // The value stays the same: the target swallows this invalidation, the dependant doesn't
        counterSum[0].Invalidate();
        await (target.WhenConsolidated ?? Task.CompletedTask);
        target.IsConsistent().Should().BeTrue();
        dependant.IsConsistent().Should().BeFalse();
        (await dependant.Update()).Value.Should().Be(1);
    }

    [Fact]
    public async Task IsolatedBypassAddsNoDependency()
    {
        // arrange
        var services = CreateServices();
        var counterSum = services.GetRequiredService<CounterSumService>();
        counterSum[0].Set(1);

        // act + assert: capture
        var dependant = await Computed.Capture(() => counterSum.GetC0SourceIsolated(0));
        dependant.Value.Should().Be(1);
        var source = await CaptureSource(counterSum, 0);

        // act + assert: a change
        counterSum[0].Set(2);
        source.IsConsistent().Should().BeFalse();
        dependant.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task InvalidationReachesSourceWithoutTarget()
    {
        // arrange
        var services = CreateServices();
        var counterSum = services.GetRequiredService<CounterSumService>();
        counterSum[0].Set(1);

        // act
        var source = await CaptureSource(counterSum, 0);
        using (Invalidation.Begin())
            _ = counterSum.GetC0(0);

        // assert
        source.IsConsistent().Should().BeFalse();
    }

    [Fact]
    public async Task NestedCallsDontUseSource()
    {
        // arrange
        var services = CreateServices();
        var counterSum = services.GetRequiredService<CounterSumService>();
        counterSum[0].Set(1);

        // act + assert: a non-consolidating method
        using (Consolidation.Bypass())
            (await counterSum.Get0(0)).Should().Be(1); // Ignored by a non-consolidating compute method

        // act + assert: nested calls
        // Captured, because computeds are weakly referenced: a GC would otherwise collect GetViaC0's computed
        // and GetC0's one it depends on. bypassConsolidation: true sets the flag Consolidation.Bypass() sets.
        var viaC0 = await Computed.Capture(bypassConsolidation: true, () => counterSum.GetViaC0(0));
        viaC0.Value.Should().Be(1);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        (await CaptureExisting(counterSum, 0, useConsolidationSource: false))
            .Should().BeOfType<ConsolidatingComputed<int>>();
        GC.KeepAlive(viaC0);
    }

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddFusion().AddService<CounterSumService>();
    }

    // Private methods

    private static async Task<Computed<int>> CaptureSource(CounterSumService counterSum, int counterIndex)
        => await Computed.Capture(bypassConsolidation: true, () => counterSum.GetC0(counterIndex));

    private static async Task<Computed<int>?> CaptureExisting(
        CounterSumService counterSum, int counterIndex, bool useConsolidationSource)
    {
        var callOptions = CallOptions.Capture | CallOptions.GetExisting;
        if (useConsolidationSource)
            callOptions |= CallOptions.BypassConsolidation;
        var context = new ComputeContext(callOptions);
        using (context.Activate())
            await counterSum.GetC0(counterIndex);
        return context.TryGetCaptured<int>();
    }
}
