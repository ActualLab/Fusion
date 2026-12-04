using ActualLab.Fusion.Client;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;
using AwesomeAssertions.Execution;

namespace ActualLab.Fusion.Tests;

public class KeyValueServiceWithCacheTest : FusionTestBase
{
    private readonly RpcInboundCallCounter _getCallCounter = new() { Filter = IsGetMethod };
    private readonly RpcInboundCallGate _getCallGate = new() { Filter = IsGetMethod };

    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    public KeyValueServiceWithCacheTest(ITestOutputHelper @out) : base(@out)
        => UseRemoteComputedCache = true;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        if (!isClient) {
            fusion.AddService<IKeyValueService<string>, KeyValueService<string>>();
            services.AddRpc().AddMiddleware(_ => _getCallCounter).AddMiddleware(_ => _getCallGate);
        }
        else
            fusion.AddClient<IKeyValueService<string>>();
    }

    [Trait("Category", "Smoke")]
    [Fact]
    public async Task BasicTest()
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
        var smallTimeout = TimeSpan.FromSeconds(1);
        var timeout = TimeSpan.FromSeconds(1);

        await kv.Set("1", "a");

        // act + assert: a cache miss
        var c1 = await GetComputed(kv1, "1"); // Nothing is cached yet -> RPC call
        c1.Value.Should().Be("a");
        c1.WhenSynchronized.IsCompleted.Should().BeTrue(); // Cache has 'Get("1")' entry now
        await Assert.ThrowsAnyAsync<TimeoutException>(() =>
            c1.WhenInvalidated().WaitAsync(smallTimeout));

        // act + assert: a cache hit
        RemoteComputed<string> c2;
        using (_getCallGate.Close()) {
            c2 = await GetComputed(kv2, "1"); // Cached version fetched
            c2.Value.Should().Be("a");
            c2.WhenSynchronized.IsCompleted.Should().BeFalse();
        }
        await c2.WhenSynchronized(ComputedSynchronizer.Precise.Instance); // Synced
        c2.WhenSynchronized.IsCompleted.Should().BeTrue();
        c2 = await GetComputed(kv2, "1");
        c2.WhenSynchronized.IsCompleted.Should().BeTrue();

        // act + assert: invalidation
        await kv.Set("1", "a");
        await c1.WhenInvalidated().WaitAsync(timeout);
        await c2.WhenInvalidated().WaitAsync(timeout);
    }

    [Fact]
    public async Task CacheHitUpdateWithChangedValueTest()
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
        var timeout = TimeSpan.FromSeconds(5);

        await kv.Set("1", "a");

        // act + assert: a cache miss
        var c1 = await GetComputed(kv1, "1"); // Nothing is cached yet -> RPC call, cache gets "a"
        c1.Value.Should().Be("a");
        c1.WhenSynchronized.IsCompleted.Should().BeTrue();

        // act + assert: a cache hit with a changed value
        await kv.Set("1", "b"); // The server value changes, the cache entry still holds "a"

        RemoteComputed<string> c2;
        using (_getCallGate.Close()) {
            c2 = await GetComputed(kv2, "1"); // Cached version fetched
            c2.Value.Should().Be("a");
            c2.WhenSynchronized.IsCompleted.Should().BeFalse();
        }
        await c2.WhenSynchronized.WaitAsync(timeout); // The background update (-> "b") is applied

        // assert: the update produces a consistent computed
        // The computed produced by the update pass must be consistent - otherwise
        // every changed-value cache hit costs an extra RPC call to recompute it
        var c3 = Computed.GetExisting(() => kv2.Get("1"));
        c3.Should().NotBeNull();
        c3!.Value.Should().Be("b");
        var c4 = await GetComputed(kv2, "1"); // Must be a registry hit, not a recompute
        await c4.WhenSynchronized.WaitAsync(timeout); // Ensures c4's own update (if any) is applied
        using (new AssertionScope()) {
            c3.IsConsistent().Should().BeTrue();
            c4.Should().BeSameAs(c3);
            _getCallCounter.CallCount.Should().Be(2, "only c1's initial call and c2's update call are expected");
        }
    }

    [Fact]
    public async Task CacheHitUpdateHandOffInvalidationTest()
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
        var timeout = TimeSpan.FromSeconds(5);

        await kv.Set("1", "a");

        // act + assert: a cache miss
        var c1 = await GetComputed(kv1, "1"); // Nothing is cached yet -> RPC call, cache gets "a"
        c1.Value.Should().Be("a");

        // act + assert: a cache hit with a changed value
        await kv.Set("1", "b"); // The server value changes, the cache entry still holds "a"

        var c2 = await GetComputed(kv2, "1"); // Cached version fetched
        c2.Value.Should().Be("a");
        await c2.WhenSynchronized.WaitAsync(timeout); // The background update (-> "b") is applied

        var c3 = await GetComputed(kv2, "1"); // The successor produced by the cache-hit update
        c3.Should().NotBeSameAs(c2);
        c3.Value.Should().Be("b");
        c3.IsConsistent().Should().BeTrue();
        var call = await c3.WhenCallBound.WaitAsync(timeout);
        call.Should().NotBeNull();

        // act + assert: invalidation
        // The successor's own invalidation must clean up the call it inherited via hand-off
        c3.Invalidate();
        await call!.WhenInvalidated.WaitAsync(timeout);
    }

    [Theory]
    [InlineData(false, false, 0d)]
    [InlineData(false, true, 0d)]
    [InlineData(true, false, 0d)]
    [InlineData(true, true, 0d)]
    [InlineData(false, false, 30d)]
    [InlineData(false, true, 30d)]
    [InlineData(true, false, 30d)]
    [InlineData(true, true, 30d)]
    [InlineData(false, false, null)]
    [InlineData(false, true, null)]
    [InlineData(true, false, null)]
    [InlineData(true, true, null)]
    public async Task RemoteComputeSynchronizerTest(bool waitForConnection, bool assumeSyncedWhenDisconnected, double? maxSyncDuration)
    {
        // arrange
        ComputedSynchronizer.DefaultCurrent.Should().Be(ComputedSynchronizer.None.Instance);
        ComputedSynchronizer.Current.Should().Be(ComputedSynchronizer.None.Instance);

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

        // act + assert: a cache miss
        await kv.Set("1", "a");
        var c1 = await GetComputed(kv1, "1"); // Nothing is cached yet -> RPC call
        c1.Value.Should().Be("a");
        c1.WhenSynchronized.IsCompleted.Should().BeTrue(); // Cache has 'Get("1")' entry now
        await Task.Delay(TimeSpan.FromSeconds(0.1));

        // act + assert: a cache hit
        var synchronizer = new ComputedSynchronizer.Safe() {
            AssumeSynchronizedWhenDisconnected = assumeSyncedWhenDisconnected,
            MaxSynchronizeDurationProvider = _ => maxSyncDuration.HasValue ? TimeSpan.FromSeconds(maxSyncDuration.Value) : null,
        };

        if (waitForConnection)
            await kv2.Set("2", "b");
        var willFakeSync = assumeSyncedWhenDisconnected && !waitForConnection;
        var mustSync = !willFakeSync && maxSyncDuration != 0d;
        if (willFakeSync)
            await WebHost.Host.StopAsync(); // Otherwise kv2 may connect before its synchronizer checks that
        using (_getCallGate.Close())
        using (synchronizer.Activate()) {
            var c2Task = GetComputed(kv2, "1");
            if (mustSync) {
                await Delay(0.1);
                c2Task.IsCompleted.Should().BeFalse();
                _getCallGate.Open();
            }

            var c2 = await c2Task.WaitAsync(TimeSpan.FromSeconds(10));
            c2.Should().NotBeSameAs(c1);
            c2.Value.Should().Be("a");
            c2.WhenSynchronized.IsCompleted.Should().Be(mustSync);
        }
    }

    [Fact]
    public async Task StateTest()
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

        // act + assert: the computeds
        WriteLine("l0");
        await kv.Set("1", "a");
        WriteLine("l0a");
        await kv.Set("2", "b");
        var c1 = await GetComputed(kv1, "1");
        WriteLine("l1");
        c1.WhenSynchronized().IsCompleted.Should().BeTrue();
        WriteLine("l2");
        var c2 = await GetComputed(kv1, "2");
        WriteLine("l3");
        c2.WhenSynchronized().IsCompleted.Should().BeTrue();
        WriteLine("l4");

        // act + assert: states
        var state1 = ClientServices.StateFactory().NewComputed<string>(
            FixedDelayer.Get(0.1),
            (_, ct) => kv2.Get("1", ct));

        var state2 = ClientServices.StateFactory().NewComputed<string>(
            FixedDelayer.Get(0.1),
            (_, ct) => kv2.Get("2", ct));

        var state = ClientServices.StateFactory().NewComputed<string>(
            FixedDelayer.Get(0.5),
            async ct => {
                var s1 = await state1.Use(ct);
                var s2 = await state2.Use(ct);
                return $"{s1} {s2}";
            });

        WriteLine("l5");
        await state.Computed.WhenSynchronized();
        WriteLine("l6");
        state.Value.Should().Be("a b");

        WriteLine("l7");
        state1.WhenNonInitial().IsCompleted.Should().BeTrue();
        WriteLine("l8");
        state2.WhenNonInitial().IsCompleted.Should().BeTrue();
        WriteLine("l9");
        state.WhenNonInitial().IsCompleted.Should().BeTrue();
        WriteLine("l10");

        // act + assert: a change
        await kv.Set("2", "c");
        WriteLine("l11");
        state.Computed.WhenSynchronized().IsCompleted.Should().BeTrue();
        WriteLine("l12");
        state.Value.Should().Be("a b");
        WriteLine("l13");
        await state.Computed.When(x => x == "a c").WaitAsync(TimeSpan.FromSeconds(1));
    }

    private static bool IsGetMethod(RpcMethodDef methodDef)
        => methodDef.Service.Type == typeof(IKeyValueService<string>)
            && methodDef.Name.StartsWith("Get:", StringComparison.Ordinal);

    private static async Task<RemoteComputed<string>> GetComputed(IKeyValueService<string> kv, string key)
    {
        var c = await Computed.Capture(() => kv.Get(key));
        return (RemoteComputed<string>)c;
    }
}
