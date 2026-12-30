using ActualLab.Fusion.Client;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;

namespace ActualLab.Fusion.Tests;

public class ComputedSynchronizerTest : FusionTestBase
{
    private readonly RpcInboundCallGate _getCallGate = new() {
        Filter = methodDef => methodDef.Service.Type == typeof(IKeyValueService<string>)
            && methodDef.Name.StartsWith("Get:", StringComparison.Ordinal),
    };

    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    public ComputedSynchronizerTest(ITestOutputHelper @out) : base(@out)
        => UseRemoteComputedCache = true;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        if (!isClient) {
            fusion.AddService<IKeyValueService<string>, KeyValueService<string>>();
            services.AddRpc().AddMiddleware(_ => _getCallGate);
        }
        else {
            fusion.AddClient<IKeyValueService<string>>();
            fusion.AddService<KeyValueReader>();
        }
    }

    // ==========================================================================
    // ComputedSynchronizer.None tests
    // ==========================================================================

    [Fact]
    public async Task None_IsSynchronized_AlwaysTrue()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        var c1 = await GetComputed(kv1, "1");

        // act + assert
        // ComputedSynchronizer.None always returns true
        var none = ComputedSynchronizer.None.Instance;
        c1.IsSynchronized(none).Should().BeTrue();
    }

    [Fact]
    public async Task None_WhenSynchronized_CompletesImmediately()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        var c1 = await GetComputed(kv1, "1");

        // act + assert
        // ComputedSynchronizer.None always completes immediately
        var none = ComputedSynchronizer.None.Instance;
        var task = c1.WhenSynchronized(none);
        task.IsCompleted.Should().BeTrue();
    }

    // ==========================================================================
    // ComputedSynchronizer.Precise tests
    // ==========================================================================

    [Fact]
    public async Task Precise_IsSynchronized_WhenCompleted()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");

        // act + assert: the first client
        // First client: nothing cached, RPC call happens
        var c1 = await GetComputed(kv1, "1");
        c1.WhenSynchronized.IsCompleted.Should().BeTrue();

        var precise = ComputedSynchronizer.Precise.Instance;
        c1.IsSynchronized(precise).Should().BeTrue();

        // act + assert: the second client
        // Second client: cached, not yet synchronized
        RemoteComputed<string> c2;
        using (_getCallGate.Close()) {
            c2 = await GetComputed(kv2, "1");
            c2.WhenSynchronized.IsCompleted.Should().BeFalse();
            c2.IsSynchronized(precise).Should().BeFalse();
        }

        // act + assert: synchronization
        // Wait for synchronization
        await c2.WhenSynchronized;
        c2.IsSynchronized(precise).Should().BeTrue();
    }

    [Fact]
    public async Task Precise_WhenSynchronized_WaitsForCompletion()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");

        // act + assert: the first client
        // First client populates cache
        var c1 = await GetComputed(kv1, "1");
        c1.WhenSynchronized.IsCompleted.Should().BeTrue();

        // act + assert: the second client
        // Second client: cached value, needs synchronization
        var precise = ComputedSynchronizer.Precise.Instance;
        RemoteComputed<string> c2;
        Task whenSyncTask;
        using (_getCallGate.Close()) {
            c2 = await GetComputed(kv2, "1");
            whenSyncTask = c2.WhenSynchronized(precise);
            whenSyncTask.IsCompleted.Should().BeFalse();
        }

        // act + assert: synchronization
        await whenSyncTask;
        c2.WhenSynchronized.IsCompleted.Should().BeTrue();
    }

    // ==========================================================================
    // ComputedSynchronizer.Safe tests
    // ==========================================================================

    [Fact]
    public async Task Safe_WhenSynchronized_RespectsMaxDuration()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");

        // First client populates cache
        var c1 = await GetComputed(kv1, "1");

        // Hold the server's response
        using var closedScope = _getCallGate.Close();

        // Create synchronizer with short timeout
        var safe = new ComputedSynchronizer.Safe {
            AssumeSynchronizedWhenDisconnected = false,
            AssumeSynchronizedWhenRemoteComputedCacheHasHitToCallDelayer = false,
            MaxSynchronizeDurationProvider = _ => TimeSpan.FromMilliseconds(100),
        };

        // act
        // Second client: should timeout
        var c2 = await GetComputed(kv2, "1");

        var sw = Stopwatch.StartNew();
        using (safe.Activate()) {
            await c2.WhenSynchronized().WaitAsync(TimeSpan.FromSeconds(10));
        }
        sw.Stop();

        // assert
        // Should complete due to timeout
        c2.WhenSynchronized.IsCompleted.Should().BeFalse();
        sw.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(50)).And.BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Safe_IsSynchronized_WhenAlreadySynced()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");

        // act
        var c1 = await GetComputed(kv1, "1");
        c1.WhenSynchronized.IsCompleted.Should().BeTrue();

        // assert
        var safe = ComputedSynchronizer.Safe.Instance;
        c1.IsSynchronized(safe).Should().BeTrue();
    }

    [Fact]
    public async Task Safe_IsSynchronized_WhenAssumeSynchronized()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");

        // Populate cache
        var c1 = await GetComputed(kv1, "1");

        // Hold the server's response
        using var closedScope = _getCallGate.Close();

        var safe = new ComputedSynchronizer.Safe {
            AssumeSynchronizedWhenDisconnected = false,
            AssumeSynchronizedWhenRemoteComputedCacheHasHitToCallDelayer = false,
            AssumeSynchronized = true,
        };

        // act
        var c2 = await GetComputed(kv2, "1");
        c2.WhenSynchronized.IsCompleted.Should().BeFalse();

        // assert
        // With AssumeSynchronized = true, should return true even if not actually synced
        c2.IsSynchronized(safe).Should().BeTrue();
    }

    // ==========================================================================
    // ComputedSynchronizerScope tests
    // ==========================================================================

    [Fact]
    public void Scope_ActivatesAndDeactivates()
    {
        // arrange
        var originalCurrent = ComputedSynchronizer.Current;
        var precise = ComputedSynchronizer.Precise.Instance;

        // act + assert: inside the scope
        using (precise.Activate()) {
            ComputedSynchronizer.Current.Should().BeSameAs(precise);
        }

        // assert: after the scope
        ComputedSynchronizer.Current.Should().BeSameAs(originalCurrent);
    }

    [Fact]
    public void Scope_NestedActivation()
    {
        // arrange
        var originalCurrent = ComputedSynchronizer.Current;
        var precise = ComputedSynchronizer.Precise.Instance;
        var none = ComputedSynchronizer.None.Instance;

        // act + assert: nested scopes
        using (precise.Activate()) {
            ComputedSynchronizer.Current.Should().BeSameAs(precise);

            using (none.Activate()) {
                ComputedSynchronizer.Current.Should().BeSameAs(none);
            }

            ComputedSynchronizer.Current.Should().BeSameAs(precise);
        }

        // assert: after the scopes
        ComputedSynchronizer.Current.Should().BeSameAs(originalCurrent);
    }

    // ==========================================================================
    // State synchronization tests
    // ==========================================================================

    [Fact]
    public async Task State_MutableState_AlwaysSynchronized()
    {
        // arrange
        var services = CreateServices(true);
        await using var _ = services as IAsyncDisposable;

        var mutableState = services.StateFactory().NewMutable<int>(10);
        var computed = mutableState.Computed;

        // act + assert
        var precise = ComputedSynchronizer.Precise.Instance;
        computed.IsSynchronized(precise).Should().BeTrue();

        var whenSync = precise.WhenSynchronized(computed, CancellationToken.None);
        whenSync.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task State_ComputedState_InitialState_NotSynchronized()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        // Populate cache
        await kv1.Get("1");

        // Create state that hasn't computed yet
        var tcs = new TaskCompletionSource<Unit>();
        var state = clientServices2.StateFactory().NewComputed<string>(
            new ComputedState<string>.Options {
                TryComputeSynchronously = false,
            },
            async ct => {
                await tcs.Task;
                return await kv2.Get("1", ct);
            });

        var snapshot = state.Snapshot;
        snapshot.IsInitial.Should().BeTrue();

        var computed = state.Computed;

        // act + assert: the initial state
        // Initial state should not be synchronized
        var precise = ComputedSynchronizer.Precise.Instance;
        computed.IsSynchronized(precise).Should().BeFalse();

        // act + assert: the computed state
        // Release the state computation
        tcs.SetResult(default);
        await state.WhenNonInitial();

        // Now should be synchronized (after RPC completes)
        await state.Computed.WhenSynchronized(precise);
        state.Computed.IsSynchronized(precise).Should().BeTrue();
    }

    [Fact]
    public async Task State_ComputedState_WithDependencies_ChecksDependencies()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        await kv.Set("2", "b");

        // First client populates cache
        await kv1.Get("1");
        await kv1.Get("2");

        // Create state that depends on two remote computed values
        var state = clientServices2.StateFactory().NewComputed<string>(
            FixedDelayer.Get(0.1),
            async (_, ct) => {
                var v1 = await kv2.Get("1", ct);
                var v2 = await kv2.Get("2", ct);
                return $"{v1} {v2}";
            });

        // act + assert: the value
        await state.WhenNonInitial();
        state.Value.Should().Be("a b");

        // act + assert: synchronization
        // Wait for all to synchronize
        await state.Computed.WhenSynchronized(ComputedSynchronizer.Precise.Instance);
        state.Computed.IsSynchronized(ComputedSynchronizer.Precise.Instance).Should().BeTrue();
    }

    // ==========================================================================
    // Synchronize method tests
    // ==========================================================================

    [Fact]
    public async Task Synchronize_UpdatesComputedIfInvalidated()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        var c1 = await GetComputed(kv1, "1");
        c1.Value.Should().Be("a");

        // act + assert: invalidation
        // Invalidate and change value
        await kv.Set("1", "b");
        await c1.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(1));
        c1.IsConsistent().Should().BeFalse();

        // act + assert: synchronization
        // Synchronize should update the computed
        var precise = ComputedSynchronizer.Precise.Instance;
        var synchronized = await precise.Synchronize(c1, CancellationToken.None);
        synchronized.Value.Should().Be("b");
        synchronized.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task Synchronize_GenericVersion_Works()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        var c1 = await Computed.Capture(() => kv1.Get("1"));
        c1.Value.Should().Be("a");

        // act + assert
        // Generic Synchronize
        var precise = ComputedSynchronizer.Precise.Instance;
        var synchronized = await c1.Synchronize(precise, CancellationToken.None);
        synchronized.Value.Should().Be("a");
        synchronized.Should().BeOfType<RemoteComputed<string>>();
    }

    // ==========================================================================
    // Cancellation tests
    // ==========================================================================

    [Fact]
    public async Task WhenSynchronized_RespectsCancellation_PreCancelled()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        await kv1.Get("1"); // Populate cache

        // Hold the response BEFORE second client makes the call
        using var closedScope = _getCallGate.Close();

        var c2 = await GetComputed(kv2, "1");
        c2.WhenSynchronized.IsCompleted.Should().BeFalse();

        // act + assert
        // Test with pre-cancelled token - should throw immediately
        var precise = ComputedSynchronizer.Precise.Instance;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => c2.WhenSynchronized(precise, cts.Token).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task WhenSynchronized_OfRegularComputed_RespectsCancellation_PreCancelled()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var reader2 = clientServices2.GetRequiredService<KeyValueReader>();

        await kv.Set("1", "a");
        await kv1.Get("1"); // Populate cache

        using var closedScope = _getCallGate.Close();
        var computed = await Computed.Capture(() => reader2.Get("1"));
        var precise = ComputedSynchronizer.Precise.Instance;
        computed.IsSynchronized(precise).Should().BeFalse();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // act + assert
        // The wait for the dependency is cancelled right away, which doesn't make it synchronized
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => computed.WhenSynchronized(precise, cts.Token).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task WhenSynchronized_CompletesNormally_WhenAlreadySynchronized()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        var c1 = await GetComputed(kv1, "1");

        // act + assert
        // When already synchronized, WhenSynchronized should complete immediately
        // even with a very short timeout
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(10));
        var precise = ComputedSynchronizer.Precise.Instance;

        // Should not throw since it's already synchronized
        await c1.WhenSynchronized(precise, cts.Token);
        c1.WhenSynchronized.IsCompleted.Should().BeTrue();
    }

    // ==========================================================================
    // Extension method tests
    // ==========================================================================

    [Fact]
    public async Task ExtensionMethods_UseCurrentSynchronizer()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        var c1 = await GetComputed(kv1, "1");

        // act + assert: the default synchronizer
        // Default is None, so IsSynchronized() should be true
        ComputedSynchronizer.Current.Should().Be(ComputedSynchronizer.None.Instance);
        c1.IsSynchronized().Should().BeTrue();

        // act + assert: the Precise synchronizer scope
        // Using a scope should change behavior
        using (ComputedSynchronizer.Precise.Instance.Activate()) {
            c1.IsSynchronized().Should().BeTrue(); // Already synced
        }
    }

    [Fact]
    public async Task IsSynchronized_MatchesWhenSynchronized_Behavior()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        await kv1.Get("1"); // Populate cache

        var c2 = await GetComputed(kv2, "1");
        var precise = ComputedSynchronizer.Precise.Instance;

        // act
        // IsSynchronized should match WhenSynchronized.IsCompleted
        var isSynced = c2.IsSynchronized(precise);
        var whenSyncCompleted = c2.WhenSynchronized(precise).IsCompleted;

        // assert
        isSynced.Should().Be(whenSyncCompleted);
    }

    // ==========================================================================
    // Dependencies synchronization tests
    // ==========================================================================

    [Fact]
    public async Task Dependencies_AllMustBeSynchronized()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        await kv.Set("2", "b");

        // Only populate cache for "1"
        await kv1.Get("1");

        // Create state depending on both
        var state = clientServices2.StateFactory().NewComputed<string>(
            FixedDelayer.Get(0.1),
            async (_, ct) => {
                var v1 = await kv2.Get("1", ct);
                var v2 = await kv2.Get("2", ct);
                return $"{v1} {v2}";
            });

        // act + assert: the value
        await state.WhenNonInitial();
        state.Value.Should().Be("a b");

        // act + assert: synchronization
        // Even though "1" was cached, "2" wasn't, so both should complete quickly
        // (RPC calls happen for both)
        await state.Computed.WhenSynchronized(ComputedSynchronizer.Precise.Instance);
        state.Computed.IsSynchronized(ComputedSynchronizer.Precise.Instance).Should().BeTrue();
    }

    [Fact]
    public async Task SynchronizeShouldWaitForRemoteDependenciesOfRegularComputed()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var reader2 = clientServices2.GetRequiredService<KeyValueReader>();

        await kv.Set("1", "a");
        await kv1.Get("1"); // Populate cache
        await kv.Set("1", "b");

        using var closedScope = _getCallGate.Close();
        var computed = await Computed.Capture(() => reader2.Get("1")).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        computed.Should().NotBeAssignableTo<IRemoteComputed>();
        computed.Value.Should().Be("a", "the remote dependency must start from the cached value");

        // act
        var precise = ComputedSynchronizer.Precise.Instance;
        var isSynchronized = computed.IsSynchronized(precise);
        var synchronizeTask = computed.Synchronize(precise, CancellationToken.None).AsTask();
        await Delay(0.2);
        var isCompletedWhileGateIsClosed = synchronizeTask.IsCompleted;
        _getCallGate.Open();
        var synchronized = await synchronizeTask.WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        isSynchronized.Should().BeFalse("the remote dependency isn't synchronized yet");
        isCompletedWhileGateIsClosed.Should().BeFalse("Synchronize must wait for the remote dependency");
        synchronized.Value.Should().Be("b");
        synchronized.IsSynchronized(precise).Should().BeTrue();
    }

    [Fact]
    public async Task SynchronizeShouldWaitForTransitiveRemoteDependencies()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var reader2 = clientServices2.GetRequiredService<KeyValueReader>();

        await kv.Set("1", "a");
        await kv1.Get("1"); // Populate cache
        await kv.Set("1", "b");

        using var closedScope = _getCallGate.Close();
        // GetTwice -> (Get, GetViaGet -> Get) -> the remote computed: a diamond over one remote dependency
        var computed = await Computed.Capture(() => reader2.GetTwice("1")).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        computed.Value.Should().Be("a a");

        // act
        var precise = ComputedSynchronizer.Precise.Instance;
        var isSynchronized = computed.IsSynchronized(precise);
        var synchronizeTask = computed.Synchronize(precise, CancellationToken.None).AsTask();
        await Delay(0.2);
        var isCompletedWhileGateIsClosed = synchronizeTask.IsCompleted;
        _getCallGate.Open();
        var synchronized = await synchronizeTask.WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        isSynchronized.Should().BeFalse("the remote dependency two levels down isn't synchronized yet");
        isCompletedWhileGateIsClosed.Should().BeFalse("Synchronize must wait for the transitive remote dependency");
        synchronized.Value.Should().Be("b b");
    }

    [Fact]
    public async Task SynchronizeShouldNotHangWhenRemoteDependencyIsInvalidatedBeforeSynchronization()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();
        var reader2 = clientServices2.GetRequiredService<KeyValueReader>();

        await kv.Set("1", "a");
        await kv1.Get("1"); // Populate cache
        await kv.Set("1", "b");

        using var closedScope = _getCallGate.Close();
        var computed = await Computed.Capture(() => reader2.Get("1")).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        var precise = ComputedSynchronizer.Precise.Instance;
        var synchronizeTask = computed.Synchronize(precise, CancellationToken.None).AsTask();
        await Delay(0.2);
        var remote = await GetComputed(kv2, "1").WaitAsync(TimeSpan.FromSeconds(5));
        remote.WhenSynchronized.IsCompleted.Should().BeFalse();

        // act
        // An unsynchronized remote computed stays unsynchronized after its invalidation until something
        // recomputes it, so Synchronize must stop waiting for it and update the invalidated computed instead
        remote.Invalidate();
        _getCallGate.Open();

        // assert
        var synchronized = await synchronizeTask.WaitAsync(TimeSpan.FromSeconds(5));
        synchronized.Should().NotBeSameAs(computed);
    }

    [Fact]
    public async Task ComputedStateShouldWaitForRemoteDependencies()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var cache = ClientServices.GetRequiredService<IRemoteComputedCache>();
        await cache.WhenInitialized;

        var clientServices2 = CreateServices(true);
        await using var _ = clientServices2 as IAsyncDisposable;

        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var kv1 = ClientServices.GetRequiredService<IKeyValueService<string>>();
        var kv2 = clientServices2.GetRequiredService<IKeyValueService<string>>();

        await kv.Set("1", "a");
        await kv1.Get("1"); // Populate cache
        await kv.Set("1", "b");

        using var closedScope = _getCallGate.Close();
        var state = clientServices2.StateFactory().NewComputed<string>(
            FixedDelayer.Get(0.1),
            async (_, ct) => await kv2.Get("1", ct));
        await state.WhenNonInitial().WaitAsync(TimeSpan.FromSeconds(5));
        state.Value.Should().Be("a", "the remote dependency must start from the cached value");

        // act
        var precise = ComputedSynchronizer.Precise.Instance;
        var isSynchronized = state.IsSynchronized(precise);
        var whenSynchronized = state.WhenSynchronized(precise);
        await Delay(0.2);
        var isCompletedWhileGateIsClosed = whenSynchronized.IsCompleted;
        _getCallGate.Open();
        await whenSynchronized.WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        isSynchronized.Should().BeFalse("the state's remote dependency isn't synchronized yet");
        isCompletedWhileGateIsClosed.Should().BeFalse("WhenSynchronized must wait for the remote dependency");
        state.Value.Should().Be("b");
        state.IsSynchronized(precise).Should().BeTrue();
    }

    // ==========================================================================
    // Helper methods
    // ==========================================================================

    private static async Task<RemoteComputed<string>> GetComputed(IKeyValueService<string> kv, string key)
    {
        var c = await Computed.Capture(() => kv.Get(key));
        return (RemoteComputed<string>)c;
    }

    // Nested types

    public class KeyValueReader(IKeyValueService<string> keyValueService) : IComputeService
    {
        [ComputeMethod]
        public virtual async Task<string> Get(string key, CancellationToken cancellationToken = default)
            => await keyValueService.Get(key, cancellationToken).ConfigureAwait(false);

        [ComputeMethod]
        public virtual async Task<string> GetViaGet(string key, CancellationToken cancellationToken = default)
            => await Get(key, cancellationToken).ConfigureAwait(false);

        [ComputeMethod]
        public virtual async Task<string> GetTwice(string key, CancellationToken cancellationToken = default)
        {
            var first = await Get(key, cancellationToken).ConfigureAwait(false);
            var second = await GetViaGet(key, cancellationToken).ConfigureAwait(false);
            return $"{first} {second}";
        }
    }
}
