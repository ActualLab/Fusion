using ActualLab.Fusion.Internal;
using ActualLab.Resilience;
using ActualLab.Serialization;
using ActualLab.Testing.Collections;
using ActualLab.Testing.Logging;

namespace ActualLab.Fusion.Tests;

public class DisposalTestService : IComputeService, IHasDisposeStatus
{
    public bool IsDisposed { get; set; }

    [ComputeMethod(MinCacheDuration = 3600)]
    public virtual Task<int> Get()
        => Task.FromResult(1);
}

public class DisposalTestService2 : DisposalTestService
{
    public override Task<int> Get()
        => Task.FromResult(2);
}

public class DisposalRetryTestService : IComputeService, IHasDisposeStatus
{
    public bool IsDisposed { get; set; }
    public int CallCount;

    [ComputeMethod]
    public virtual Task<int> Get()
    {
        Interlocked.Increment(ref CallCount);
        // Disposed right before an internal cancellation, so the retry happens after the disposal
        IsDisposed = true;
        throw new OperationCanceledException();
    }
}

// Unlike FuncComputedState, it doesn't guard its own Compute against disposal
public sealed class DisposalTestState : ComputedState<int>
{
    private readonly Func<CancellationToken, Task<int>> _computer;

    public DisposalTestState(Options options, IServiceProvider services, Func<CancellationToken, Task<int>> computer)
        : base(options, services, false)
    {
        _computer = computer;
        Initialize(options);
    }

    public void EndGracefulDisposePeriod()
        => Terminate();

    protected override Task Compute(CancellationToken cancellationToken)
        => _computer.Invoke(cancellationToken);
}

public class DisposalGateTestService : IComputeService, IHasDisposeStatus
{
    public bool IsDisposed { get; set; }
    public TaskCompletionSource<Unit> Gate { get; } = TaskCompletionSourceExt.New<Unit>();
    public TaskCompletionSource<Unit> WhenComputing { get; } = TaskCompletionSourceExt.New<Unit>();

    [ComputeMethod]
    public virtual async Task<int> Get()
    {
        WhenComputing.TrySetResult(default);
        await Gate.Task.ConfigureAwait(false); // Ignores cancellation
        return 1;
    }
}

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ComputedStateDisposalTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private static readonly TimeSpan GracefulDisposeDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ErrorDelay = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task DisposedStateShouldNotStayInDependantsTest()
    {
        // arrange
        var services = CreateServicesWithComputeService<DisposalTestService>();
        var service = services.GetRequiredService<DisposalTestService>();
        var weakState = await CreateUsedAndDisposedState(services, service);
        var computed = await Computed.Capture(() => service.Get());

        // act
        await TestExt.When(
            () => ComputedImpl.GetDependants(computed).Should().BeEmpty(),
            TimeSpan.FromSeconds(5));
        for (var i = 0; i < 10 && weakState.IsAlive; i++) {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(50);
        }

        // assert
        weakState.IsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task DisposedStateShouldLeaveMutableStateDependantsTest()
    {
        // arrange
        var stateFactory = CreateServices().StateFactory();
        var m = stateFactory.NewMutable(1);
        var s = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = GracefulDisposeDelay },
            async ct => await m.Use(ct).ConfigureAwait(false) + 1);
        (await s.Use()).Should().Be(2);
        ComputedImpl.GetDependants(m.Computed).Should().NotBeEmpty();

        // act
        s.Dispose();

        // assert
        await TestExt.When(
            () => ComputedImpl.GetDependants(m.Computed).Should().BeEmpty(),
            TimeSpan.FromSeconds(5));
        s.Computed.IsInvalidated().Should().BeTrue();
    }

    [Fact]
    public async Task LateUpdateShouldNotReattachTerminatedStateTest()
    {
        // arrange
        var services = CreateServices();
        var m = services.StateFactory().NewMutable(1);
        var whenComputing = TaskCompletionSourceExt.New<Unit>();
        var gate = TaskCompletionSourceExt.New<Unit>();
        var computeCount = 0;
        var s = new DisposalTestState(
            new ComputedState<int>.Options() {
                InitialOutput = 0,
                UpdateDelayer = FixedDelayer.NextTick,
                GracefulDisposeDelay = TimeSpan.FromSeconds(30), // Terminate is called explicitly below
            },
            services,
            async _ => {
                if (Interlocked.Increment(ref computeCount) != 1) {
                    whenComputing.TrySetResult(default);
                    await gate.Task.ConfigureAwait(false); // Ignores cancellation
                }
                return await m.Use().ConfigureAwait(false) + 1;
            });
        (await s.Use()).Should().Be(2);
        s.Computed.Invalidate();
        await whenComputing.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // act
        s.Dispose();
        s.EndGracefulDisposePeriod();
        gate.TrySetResult(default);

        // assert
        await TestExt.When(
            () => {
                s.Snapshot.UpdateCount.Should().BeGreaterThan(1);
                s.Computed.IsInvalidated().Should().BeTrue();
                ComputedImpl.GetDependants(m.Computed).Should().BeEmpty();
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task DisposedStateRequestShouldNotWaitForStuckUpdateTest()
    {
        // arrange
        var services = CreateServices();
        var whenComputing = TaskCompletionSourceExt.New<Unit>();
        var gate = TaskCompletionSourceExt.New<Unit>();
        var computeCount = 0;
        var s = new DisposalTestState(
            new ComputedState<int>.Options() {
                InitialOutput = 0,
                UpdateDelayer = FixedDelayer.NextTick,
                GracefulDisposeDelay = TimeSpan.FromSeconds(30),
            },
            services,
            async _ => {
                if (Interlocked.Increment(ref computeCount) != 1) {
                    whenComputing.TrySetResult(default);
                    await gate.Task.ConfigureAwait(false); // Ignores cancellation & holds the state lock
                }
                return 1;
            });
        (await s.Use()).Should().Be(1);
        s.Computed.Invalidate();
        await whenComputing.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using (SetErrorDelay(ErrorDelay)) {
            // act
            s.Dispose();
            var act = () => s.Use().WaitAsync(TimeSpan.FromSeconds(5));

            // assert
            await act.Should().ThrowAsync<SourceDisposedException>();
        }
        gate.TrySetResult(default);
    }

    [Fact]
    public async Task DisposedServiceRequestShouldNotWaitForStuckComputationTest()
    {
        // arrange
        var services = CreateServicesWithComputeService<DisposalGateTestService>();
        var service = services.GetRequiredService<DisposalGateTestService>();
        _ = service.Get(); // Holds the input lock & ignores cancellation
        await service.WhenComputing.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using (SetErrorDelay(ErrorDelay)) {
            // act
            service.IsDisposed = true;
            var act = () => service.Get().WaitAsync(TimeSpan.FromSeconds(5));

            // assert
            await act.Should().ThrowAsync<SourceDisposedException>();
        }
        service.Gate.TrySetResult(default);
    }

    [Fact]
    public async Task DisposedStateRecomputeShouldFailAfterDelayTest()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var stateFactory = CreateServices(s => s.AddLogging(x => x.AddProvider(logs))).StateFactory();
        var aComputeCount = 0;
        var a = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = GracefulDisposeDelay },
            _ => {
                Interlocked.Increment(ref aComputeCount);
                return Task.FromResult(1);
            });
        using var b = stateFactory.NewComputed(
            new ComputedState<int>.Options() {
                InitialOutput = 0,
                UpdateDelayer = FixedDelayer.NextTick,
                // Short error horizons: only a terminal error survives the 500ms check below
                ComputedOptions = ComputedOptions.Default with {
                    TransientErrorInvalidationDelay = TimeSpan.FromMilliseconds(100),
                    NonTransientErrorInvalidationDelay = TimeSpan.FromMilliseconds(100),
                },
            },
            async ct => await a.Use(ct).ConfigureAwait(false) + 10);
        (await b.Use()).Should().Be(11);
        var aComputeCountBeforeDispose = aComputeCount;

        using (SetErrorDelay(ErrorDelay)) {
            // act
            a.Dispose();

            // assert
            await TestExt.When(
                () => b.Computed.Error.Should().BeOfType<SourceDisposedException>(),
                TimeSpan.FromSeconds(5));
        }
        await Task.Delay(500);
        b.Computed.IsConsistent().Should().BeTrue(); // Terminal errors aren't auto-invalidated
        aComputeCount.Should().Be(aComputeCountBeforeDispose);
        logs.Content.Should().NotContain("was cancelled internally");
        logs.Content.Split("was requested by").Length.Should().Be(2);
    }

    [Fact]
    public async Task DisposedConsumerShouldNotPublishSourceDisposedErrorTest()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var stateFactory = CreateServices(s => s.AddLogging(x => x.AddProvider(logs))).StateFactory();
        var a = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = TimeSpan.Zero },
            _ => Task.FromResult(1));
        var whenComputing = TaskCompletionSourceExt.New<Unit>();
        var gate = TaskCompletionSourceExt.New<Unit>();
        var bComputeCount = 0;
        var b = stateFactory.NewComputed(
            new ComputedState<int>.Options() {
                InitialOutput = 0,
                UpdateDelayer = FixedDelayer.NextTick,
                GracefulDisposeDelay = TimeSpan.FromSeconds(5),
            },
            async ct => {
                if (Interlocked.Increment(ref bComputeCount) != 1) {
                    whenComputing.TrySetResult(default);
                    await gate.Task.ConfigureAwait(false);
                }
                return await a.Use(ct).ConfigureAwait(false) + 10;
            });
        (await b.Use()).Should().Be(11);
        b.Computed.Invalidate(); // Starts b's update, which is going to request a after both are disposed
        await whenComputing.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using (SetErrorDelay(ErrorDelay)) {
            // act
            a.Dispose();
            b.Dispose();
            gate.TrySetResult(default);
            await b.UpdateCycleTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        // assert
        b.Computed.Error.Should().BeNull();
        b.Value.Should().Be(11);
        logs.Content.Should().NotContain("was requested by");
        logs.Content.Should().NotContain("failed");
    }

    [Fact]
    public async Task CancelledRequestShouldExitQuietlyTest()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var stateFactory = CreateServices(s => s.AddLogging(x => x.AddProvider(logs))).StateFactory();
        var a = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = TimeSpan.Zero },
            _ => Task.FromResult(1));
        (await a.Use()).Should().Be(1);
        a.Dispose();

        using (SetErrorDelay(TimeSpan.FromSeconds(5))) {
            // act
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            var act = () => a.Use(cts.Token).WaitAsync(TimeSpan.FromSeconds(3));

            // assert
            await act.Should().ThrowAsync<OperationCanceledException>();
        }
        logs.Content.Should().NotContain("was requested by");
    }

    [Fact]
    public async Task ConcurrentRequestsShouldWaitInParallelTest()
    {
        // arrange
        var stateFactory = CreateServices().StateFactory();
        var a = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = TimeSpan.Zero },
            _ => Task.FromResult(1));
        (await a.Use()).Should().Be(1);
        a.Dispose();

        using (SetErrorDelay(TimeSpan.FromSeconds(1))) {
            // act
            var startedAt = CpuTimestamp.Now;
            var tasks = Enumerable.Range(0, 5).Select(_ => a.Use()).ToArray();
            await Task.WhenAll(tasks).SilentAwait(false);
            var elapsed = startedAt.Elapsed;

            // assert
            Out.WriteLine($"Elapsed: {elapsed.ToShortString()}");
            elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3)); // Sequential waits would take 5s
            foreach (var task in tasks)
                task.Exception!.InnerException.Should().BeOfType<SourceDisposedException>();
        }
    }

    [Fact]
    public async Task FiniteAutoInvalidationDelayShouldRepeatFailureTest()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var stateFactory = CreateServices(s => s.AddLogging(x => x.AddProvider(logs))).StateFactory();
        var a = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = TimeSpan.Zero },
            _ => Task.FromResult(1));
        using var b = stateFactory.NewComputed(
            new ComputedState<int>.Options() {
                InitialOutput = 0,
                UpdateDelayer = FixedDelayer.NextTick,
                ComputedOptions = ComputedOptions.Default with {
                    AutoInvalidationDelay = TimeSpan.FromMilliseconds(200),
                },
            },
            async ct => await a.Use(ct).ConfigureAwait(false) + 10);
        (await b.Use()).Should().Be(11);

        using (SetErrorDelay(ErrorDelay)) {
            // act
            a.Dispose();
            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        // assert
        // Terminal errors still honor a finite AutoInvalidationDelay, so every cycle waits & fails again
        var warningCount = logs.Content.Split("was requested by").Length - 1;
        Out.WriteLine($"Warnings: {warningCount}");
        warningCount.Should().BeGreaterThanOrEqualTo(2);
        b.Computed.Error.Should().BeOfType<SourceDisposedException>();
    }

    [Fact]
    public async Task StateRetryAfterDisposalShouldNotRunComputeTest()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var services = CreateServices(s => s.AddLogging(x => x.AddProvider(logs)));
        var computeCount = 0;
        var state = new DisposalTestState(
            new ComputedState<int>.Options() {
                InitialOutput = 0,
                UpdateDelayer = FixedDelayer.NextTick,
                GracefulDisposeDelay = TimeSpan.FromSeconds(5),
                ComputedOptions = ComputedOptions.Default with {
                    CancellationReprocessing = ComputedCancellationReprocessingOptions.Default with {
                        RetryDelays = RetryDelaySeq.Fixed(TimeSpan.FromSeconds(2), 0),
                        MaxDuration = TimeSpan.FromSeconds(10),
                    },
                },
            },
            services,
            _ => Interlocked.Increment(ref computeCount) == 1
                ? Task.FromResult(1)
                : throw new OperationCanceledException()); // Internal cancellation
        (await state.Use()).Should().Be(1);
        state.Computed.Invalidate();
        await TestExt.When(
            () => logs.Content.Should().Contain("was cancelled internally"),
            TimeSpan.FromSeconds(5));

        // act
        state.Dispose(); // Lands during the 2s reprocessing delay
        await Task.Delay(1000);

        // assert
        computeCount.Should().Be(2);
    }

    [Fact]
    public async Task ServiceRetryAfterDisposalShouldNotInvokeMethodTest()
    {
        // arrange
        var services = CreateServicesWithComputeService<DisposalRetryTestService>();
        var service = services.GetRequiredService<DisposalRetryTestService>();

        using (SetErrorDelay(ErrorDelay)) {
            // act
            var act = () => service.Get().WaitAsync(TimeSpan.FromSeconds(5));

            // assert
            await act.Should().ThrowAsync<SourceDisposedException>();
        }
        service.CallCount.Should().Be(1);
    }

    [Fact]
    public async Task DisposedServiceRecomputeShouldFailAfterDelayTest()
    {
        // arrange
        var services = CreateServicesWithComputeService<DisposalTestService>();
        var service = services.GetRequiredService<DisposalTestService>();
        using var state = services.StateFactory().NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, UpdateDelayer = FixedDelayer.NextTick },
            async ct => await service.Get().ConfigureAwait(false) + 10);
        (await state.Use()).Should().Be(11);

        using (SetErrorDelay(ErrorDelay)) {
            // act
            service.IsDisposed = true;
            using (Invalidation.Begin())
                _ = service.Get();

            // assert
            await TestExt.When(
                () => state.Computed.Error.Should().BeOfType<SourceDisposedException>(),
                TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task ReactiveSourceSelectionShouldRecoverTest()
    {
        // arrange
        var services = CreateServices(s => s.AddFusion()
            .AddService<DisposalTestService>()
            .AddService<DisposalTestService2>());
        var service1 = services.GetRequiredService<DisposalTestService>();
        var service2 = services.GetRequiredService<DisposalTestService2>();
        var stateFactory = services.StateFactory();
        var useFirst = stateFactory.NewMutable(true);
        using var state = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, UpdateDelayer = FixedDelayer.NextTick },
            async ct => await useFirst.Use(ct).ConfigureAwait(false)
                ? await service1.Get().ConfigureAwait(false)
                : await service2.Get().ConfigureAwait(false));
        (await state.Use()).Should().Be(1);

        using (SetErrorDelay(ErrorDelay)) {
            service1.IsDisposed = true;
            using (Invalidation.Begin())
                _ = service1.Get();
            await TestExt.When(
                () => state.Computed.Error.Should().BeOfType<SourceDisposedException>(),
                TimeSpan.FromSeconds(5));

            // act
            useFirst.Value = false;

            // assert
            await TestExt.When(
                () => state.Computed.Output.Should().Be(Result.New(2)),
                TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task WhenSynchronizedShouldFailForStateDisposedBeforeUpdateTest()
    {
        // arrange
        var state = CreateServices().StateFactory().NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = GracefulDisposeDelay },
            async ct => {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                return 1;
            });

        using (SetErrorDelay(ErrorDelay)) {
            var whenSynchronized = state.WhenSynchronized(ComputedSynchronizer.Current);

            // act
            state.Dispose();

            // assert
            var act = () => whenSynchronized.WaitAsync(TimeSpan.FromSeconds(5));
            await act.Should().ThrowAsync<SourceDisposedException>();
        }
    }

    [Fact]
    public async Task WhenSynchronizedShouldCompleteIfGracefulUpdateCompletesTest()
    {
        // arrange
        var gate = TaskCompletionSourceExt.New<Unit>();
        var state = CreateServices().StateFactory().NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = TimeSpan.FromSeconds(5) },
            async _ => {
                await gate.Task.ConfigureAwait(false); // Ignores cancellation
                return 1;
            });

        using (SetErrorDelay(TimeSpan.FromSeconds(5))) {
            var whenSynchronized = state.WhenSynchronized(ComputedSynchronizer.Current);

            // act
            state.Dispose();
            gate.TrySetResult(default);

            // assert
            await whenSynchronized.WaitAsync(TimeSpan.FromSeconds(3));
            state.Value.Should().Be(1);
        }
    }

    [Fact]
    public async Task DirectRecomputeOfDisposedStateShouldFailAfterDelayTest()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var stateFactory = CreateServices(s => s.AddLogging(x => x.AddProvider(logs))).StateFactory();
        var state = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = TimeSpan.Zero },
            _ => Task.FromResult(1));
        (await state.Use()).Should().Be(1);
        state.Dispose();

        using (SetErrorDelay(ErrorDelay)) {
            // act
            var act = () => state.Recompute().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

            // assert
            await act.Should().ThrowAsync<SourceDisposedException>();
        }
        logs.Content.Should().Contain("was requested by <no computed>");
        // A recompute cancelled by the state's own DisposeToken exits immediately
        var cancelledAct = () => state.Recompute(state.DisposeToken).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
        await cancelledAct.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task RetryForeverChainShouldStopOnSourceDisposedErrorTest()
    {
        // arrange
        var stateFactory = CreateServices().StateFactory();
        var a = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = TimeSpan.Zero },
            _ => Task.FromResult(1));
        (await a.Use()).Should().Be(1);
        a.Dispose();
        var startCount = 0;
        var chain = new AsyncChain("Watch", async ct => {
                Interlocked.Increment(ref startCount);
                await a.Use(ct).ConfigureAwait(false);
            })
            .RetryForever(RetryDelaySeq.Fixed(TimeSpan.FromMilliseconds(50)));

        using (SetErrorDelay(ErrorDelay)) {
            // act
            var act = () => chain.Run(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

            // assert
            await act.Should().ThrowAsync<SourceDisposedException>();
        }
        startCount.Should().Be(1);
    }

    [Fact]
    public async Task InvalidationWatcherShouldFailWhenOwnerDisposesStateTest()
    {
        // arrange
        var stateFactory = CreateServices().StateFactory();
        var a = stateFactory.NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = GracefulDisposeDelay },
            _ => Task.FromResult(1));
        (await a.Use()).Should().Be(1);

        using (SetErrorDelay(ErrorDelay)) {
            // A WhenUnsafe-style loop with a token which outlives the state
            var watchTask = Task.Run(async () => {
                while (true) {
                    var computed = a.Computed;
                    await computed.WhenInvalidated().ConfigureAwait(false);
                    await computed.UpdateUntyped().ConfigureAwait(false);
                }
            });

            // act
            a.Dispose();

            // assert
            var act = () => watchTask.WaitAsync(TimeSpan.FromSeconds(5));
            await act.Should().ThrowAsync<SourceDisposedException>();
        }
    }

    [Fact]
    public void SourceDisposedExceptionShouldSurviveExceptionInfoTest()
    {
        // arrange
        var error = new SourceDisposedException("Test is disposed.");

        // act
        var restored = error.ToExceptionInfo().ToException();

        // assert
        restored.Should().BeOfType<SourceDisposedException>();
        restored!.Message.Should().Be(error.Message);
        TransiencyResolvers.CoreOnly.Invoke(restored).Should().Be(Transiency.Terminal);
    }

    // Private methods

    private static Disposable<TimeSpan> SetErrorDelay(TimeSpan errorDelay)
    {
        var oldErrorDelay = ComputedSourceDisposePolicy.ErrorDelay;
        ComputedSourceDisposePolicy.ErrorDelay = errorDelay;
        return Disposable.New(oldErrorDelay, static x => ComputedSourceDisposePolicy.ErrorDelay = x);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> CreateUsedAndDisposedState(
        IServiceProvider services, DisposalTestService service)
    {
        var state = services.StateFactory().NewComputed(
            new ComputedState<int>.Options() { InitialOutput = 0, GracefulDisposeDelay = GracefulDisposeDelay },
            async _ => await service.Get().ConfigureAwait(false));
        (await state.Use()).Should().Be(1);
        state.Dispose();
        await state.UpdateCycleTask.SilentAwait(false);
        return new WeakReference(state);
    }
}
