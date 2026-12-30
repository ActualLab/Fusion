using System.Reflection;
using ActualLab.Collections.Slim;
using ActualLab.Fusion.Interception;
using ActualLab.Fusion.Internal;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
[Regression]
public class ComputedLifecycleTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task GraphReadersShouldReturnNothingForInvalidatedComputed()
    {
        // arrange
        var dependency = await Computed.New(_ => Task.FromResult(1)).Update();
        var computed = await Computed.New(async ct => await dependency.Use(ct) + 1).Update();
        var dependant = await Computed.New(async ct => await computed.Use(ct) + 1).Update();
        var countsBefore = GetCounts();

        // act
        // The handlers run once the state is Invalidated, but before the edges are cleared
        var counts = (-1, -1, -1);
        computed.Invalidated += _ => counts = GetCounts();
        computed.Invalidate(immediately: true);

        // assert
        dependant.IsConsistent().Should().BeFalse();
        countsBefore.Should().Be((1, 1, 1));
        counts.Should().Be((0, 0, 0));
        return;

        (int, int, int) GetCounts() {
            var buffer = ArrayBuffer<Computed>.Lease(false);
            try {
                ComputedImpl.CopyDependenciesTo(computed, ref buffer);
                return (
                    ComputedImpl.GetDependencies(computed).Length,
                    ComputedImpl.GetDependants(computed).Length,
                    buffer.Count);
            }
            finally {
                buffer.Release();
            }
        }
    }

    [Fact]
    public void CancelledOutputShouldBeInvalidatedInstantlyDespiteInvalidationDelay()
    {
        // arrange
        var options = new ComputedOptions { InvalidationDelay = TimeSpan.FromMinutes(1) };
        var source = new ComputedSource<int>(Computed.DefaultServices, (_, _) => Task.FromResult(1));
        var computed = new ComputedSourceComputed<int>(options, source);

        // act
        computed.Invalidate();
        ComputedImpl.TrySetError(computed, new OperationCanceledException());

        // assert
        computed.ConsistencyState.Should().Be(ConsistencyState.Invalidated);
    }

    [Fact]
    public void MinCacheDurationShouldBeCapped()
    {
        // act
        var infinite = new ComputedOptions { MinCacheDuration = TimeSpan.MaxValue };
        var finite = new ComputedOptions { MinCacheDuration = TimeSpan.FromMinutes(5) };

        // assert
        infinite.MinCacheDuration.Should().BeGreaterThan(TimeSpan.FromDays(365))
            .And.BeLessThan(TimeSpan.FromDays(365 * 1000));
        finite.MinCacheDuration.Should().Be(TimeSpan.FromMinutes(5));
        ComputedOptions.ClientDefault.MinCacheDuration.Should().Be(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task InfiniteMinCacheDurationShouldKeepComputedAlive()
    {
        // arrange
        var services = CreateServicesWithComputeService<KeepAliveService>();
        var keepAliveService = services.GetRequiredService<KeepAliveService>();
        var computedRef = await Compute(keepAliveService);

        // act
        // The keep-alive timers fire within this time if the infinite duration overflows
        for (var i = 0; i < 5; i++) {
            await Task.Delay(500);
            Collect();
        }

        // assert
        computedRef.TryGetTarget(out _).Should().BeTrue();
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task<WeakReference<Computed>> Compute(KeepAliveService keepAliveService)
            => new(await Computed.Capture(() => keepAliveService.Get()));
    }

    [Fact]
    public async Task WhenInvalidatedShouldNotLeakIntoTokenOnConcurrentInvalidation()
    {
        // arrange
        const int count = 20_000;
        using var cancellationSource = new CancellationTokenSource();

        // act
        var computedRefs = await Task.Run(() => Race(cancellationSource.Token));
        await Task.Delay(100);
        Collect();

        // assert
        var aliveCount = computedRefs.Count(x => x.TryGetTarget(out _));
        aliveCount.Should().BeLessThan(5, "the token must not reference the computed once it's invalidated");
        GC.KeepAlive(cancellationSource);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference<Computed>[] Race(CancellationToken cancellationToken) {
            var refs = new WeakReference<Computed>[count];
            var computeds = new Computed[count];
            for (var i = 0; i < count; i++) {
                computeds[i] = new ComputedSourceComputed<int>(
                    ComputedOptions.Default,
                    new ComputedSource<int>(Computed.DefaultServices, (_, _) => Task.FromResult(1)));
                ComputedImpl.TrySetValue(computeds[i], 1);
                refs[i] = new WeakReference<Computed>(computeds[i]);
            }

            using var barrier = new Barrier(2);
            var invalidator = new Thread(() => {
                foreach (var computed in computeds) {
                    barrier.SignalAndWait();
                    computed.Invalidate(immediately: true);
                }
            });
            invalidator.Start();
            foreach (var computed in computeds) {
                barrier.SignalAndWait();
                _ = computed.WhenInvalidated(cancellationToken);
            }
            invalidator.Join();
            return refs;
        }
    }

    [Fact]
    public async Task WhenInvalidatedShouldSupportCancellation()
    {
        // arrange
        var computed = await Computed.New(_ => Task.FromResult(1)).Update();
        using var cancellationSource = new CancellationTokenSource();

        // act
        var whenInvalidated = computed.WhenInvalidated(cancellationSource.Token);
        cancellationSource.Cancel();

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => whenInvalidated);
        computed.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public void IsInitialShouldNotThrowForStateCreatedWithError()
    {
        // arrange
        var error = new InvalidOperationException("Initial error.");
        var state = CreateServices().StateFactory().NewMutable(Result.NewError<int>(error));

        // act
        var isInitial = state.IsInitial(out var value, out var initialError);
        state.Set(5);
        state.SetError(error);
        var isInitialAfterSet = state.IsInitial(out var lastValue, out var lastError);

        // assert
        isInitial.Should().BeTrue();
        value.Should().Be(0);
        initialError.Should().BeSameAs(error);
        isInitialAfterSet.Should().BeFalse();
        lastValue.Should().Be(5, "the last non-error value must be preserved");
        lastError.Should().BeSameAs(error);
    }

    [Fact]
    public void ComputedStateShouldImplementItsTypedInterface()
    {
        // act
        var isImplemented = typeof(IComputedState<int>).IsAssignableFrom(typeof(ComputedState<int>));

        // assert
        isImplemented.Should().BeTrue();
    }

    [Fact]
    public async Task CancelledComputationShouldNotBeRetriedWithoutCancellationReprocessing()
    {
        // arrange
        await using var services = (ServiceProvider)CreateServices(s => {
            s.AddFusion().AddService<CancellingService>();
            s.AddSingleton<ComputedOptionsProvider>(c => new NoReprocessingOptionsProvider(c));
        });
        var cancellingService = services.GetRequiredService<CancellingService>();

        // act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancellingService.Get());

        // assert
        cancellingService.CallCount.Should().Be(1);
    }

    // Private methods

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // Nested types

    public class CancellingService : IComputeService
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        [ComputeMethod]
        public virtual Task<int> Get(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            throw new OperationCanceledException();
        }
    }

    private sealed class NoReprocessingOptionsProvider(IServiceProvider services) : ComputedOptionsProvider(services)
    {
        public override ComputedOptions? GetComputedOptions(Type type, MethodInfo method)
            => base.GetComputedOptions(type, method) is { } options
                ? options with { CancellationReprocessing = ComputedCancellationReprocessingOptions.None }
                : null;
    }

    public class KeepAliveService : IComputeService
    {
        [ComputeMethod(MinCacheDuration = double.PositiveInfinity)]
        public virtual Task<object> Get(CancellationToken cancellationToken = default)
            => Task.FromResult(new object());
    }
}
