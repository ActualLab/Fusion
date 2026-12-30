using ActualLab.Fusion.Internal;
using ActualLab.Testing.Logging;

namespace ActualLab.Fusion.Tests.Internal;

// The tests change ComputedGraphPruner.Settings and ComputedSourceDisposePolicy, which are process-wide
[CollectionDefinition(nameof(ComputedGraphPrunerCollection), DisableParallelization = true)]
public class ComputedGraphPrunerCollection;

[Collection(nameof(ComputedGraphPrunerCollection))]
public class ComputedGraphPrunerTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task PruneOnceShouldRemoveOnlyStaleDependantEdges()
    {
        // arrange
        using var _ = UseImmediateSettings();
        var services = CreateServicesWithComputeService<DisposalTestService>();
        var service = services.GetRequiredService<DisposalTestService>();
        var dependency = await Computed.Capture(() => service.Get());
        var live = await Computed.New(async ct => await dependency.Use(ct).ConfigureAwait(false)).Update();
        var staleSource = new ComputedSource<int>(services, (_, _) => Task.FromResult(0));
        var stale = new ComputedSourceComputed<int>(ComputedOptions.Default, staleSource);
        ComputedImpl.AddDependency(stale, dependency);
        ComputedImpl.GetDependants(dependency).Should().HaveCount(2);
        var pruner = new ComputedGraphPruner();

        // act
        await pruner.PruneOnce(CancellationToken.None);

        // assert
        ComputedImpl.GetDependants(dependency).Should().Equal([(live.Input, live.Version)],
            "the stray computed isn't its source's current one, so its edge is stale");
        dependency.IsConsistent().Should().BeTrue();
        live.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task PruneOnceShouldInvalidateOutputsOfDisposedServices()
    {
        // arrange
        using var _ = UseImmediateSettings();
        var services = CreateServicesWithComputeService<DisposalTestService>();
        var service = services.GetRequiredService<DisposalTestService>();
        var computed = await Computed.Capture(() => service.Get());
        var pruner = new ComputedGraphPruner();
        await pruner.PruneOnce(CancellationToken.None);
        computed.IsConsistent().Should().BeTrue("the service isn't disposed yet");
        service.IsDisposed = true;

        // act
        await pruner.PruneOnce(CancellationToken.None);

        // assert
        computed.IsInvalidated().Should().BeTrue();
    }

    [Fact]
    public async Task PrunerShouldUseTheLogFromItsSettings()
    {
        // arrange
        using var _ = UseImmediateSettings();
        var loggerProvider = new CapturingLoggerProvider();
        var oldLog = ComputedGraphPruner.Settings.Log;
        ComputedGraphPruner.Settings.Log = loggerProvider.CreateLogger("test");
        try {
            var pruner = new ComputedGraphPruner();

            // act
            await pruner.PruneOnce(CancellationToken.None);

            // assert
            loggerProvider.Content.Should().NotBeEmpty();
        }
        finally {
            ComputedGraphPruner.Settings.Log = oldLog;
        }
    }

    // Private methods

    private static IDisposable UseImmediateSettings()
    {
        var autoActivate = ComputedGraphPruner.Settings.AutoActivate;
        var interBatchDelay = ComputedGraphPruner.Settings.InterBatchDelay;
        var invalidationDelay = ComputedSourceDisposePolicy.InvalidationDelay;
        ComputedGraphPruner.Settings.AutoActivate = false;
        ComputedGraphPruner.Settings.InterBatchDelay = TimeSpan.Zero.ToRandom(0);
        ComputedSourceDisposePolicy.InvalidationDelay = TimeSpan.Zero;
        return Disposable.New(() => {
            ComputedGraphPruner.Settings.AutoActivate = autoActivate;
            ComputedGraphPruner.Settings.InterBatchDelay = interBatchDelay;
            ComputedSourceDisposePolicy.InvalidationDelay = invalidationDelay;
        });
    }
}
