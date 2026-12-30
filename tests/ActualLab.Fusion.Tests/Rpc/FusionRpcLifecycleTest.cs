using ActualLab.Fusion.Client;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Extensions;
using ActualLab.Fusion.Interception;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests.Rpc;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
[Regression]
public class FusionRpcLifecycleTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task UnreferencedRemoteComputedShouldStayRegisteredWhileItsCallIsBound()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServerAndClient<IServeStaleTester, ServeStaleTester>());
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        await Compute(client);

        // act + assert: garbage collection
        await CollectRepeatedly();
        IsConsistent(client).Should().BeTrue();

        // act + assert: invalidation
        server.Set("a", "new");
        await TestExt.When(() => IsConsistent(client).Should().BeFalse(), Timeout);
        (await client.GetNoCacheNoKeepAlive("a")).Should().Be("new");
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task Compute(IServeStaleTester client)
            => (await client.GetNoCacheNoKeepAlive("a")).Should().Be("v-a");

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IsConsistent(IServeStaleTester client)
            => Computed.GetExisting(() => client.GetNoCacheNoKeepAlive("a"))?.IsConsistent() ?? false;
    }

    [Fact]
    public async Task UnreferencedSuccessorOfCachedComputedShouldStayRegistered()
    {
        // arrange
        var store = new ConcurrentDictionary<RpcCacheKey, RpcCacheValue>();
        await using (var seedServices = CreateCachingServices())
            await seedServices.RpcHub().GetClient<IServeStaleTester>().GetNoKeepAlive("a");
        store.Should().NotBeEmpty();

        await using var services = CreateCachingServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        server.Set("a", "new"); // Differs from the cached value, so the cached computed gets a successor
        await ComputeSuccessor(client);

        // act + assert: garbage collection
        await CollectRepeatedly();
        IsConsistent(client).Should().BeTrue();

        // act + assert: invalidation
        server.Set("a", "newest");
        await TestExt.When(() => IsConsistent(client).Should().BeFalse(), Timeout);
        return;

        ServiceProvider CreateCachingServices()
            => (ServiceProvider)CreateServices(s => {
                s.AddFusion().AddServerAndClient<IServeStaleTester, ServeStaleTester>();
                s.AddSingleton<IRemoteComputedCache>(c => new FailingCache(c, store) { MustFail = false });
            });

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task ComputeSuccessor(IServeStaleTester client) {
            var cached = await Computed.Capture(() => client.GetNoKeepAlive("a"));
            cached.Value.Should().Be("v-a");
            await ((IRemoteComputed)cached).WhenSynchronized.WaitAsync(Timeout);
            await cached.WhenInvalidated().WaitAsync(Timeout);
            (await client.GetNoKeepAlive("a")).Should().Be("new");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IsConsistent(IServeStaleTester client)
            => Computed.GetExisting(() => client.GetNoKeepAlive("a"))?.IsConsistent() ?? false;
    }

    [Fact]
    public async Task FailingCacheSetShouldNotAffectTheResult()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddFusion().AddServerAndClient<ICounterService, CounterService>();
            s.AddSingleton<IRemoteComputedCache>(c => new FailingCache(c));
        });
        var client = services.RpcHub().GetClient<ICounterService>();

        // act + assert: the first call
        var computed = await Computed.Capture(() => client.Get("a")).AsTask().WaitAsync(Timeout);
        computed.Value.Should().Be(0);
        ((IRemoteComputed)computed).CacheEntry.Should().BeNull();
        await ((IRemoteComputed)computed).WhenSynchronized.WaitAsync(Timeout);

        // act + assert: the update
        await services.GetRequiredService<ICounterService>().Set("a", 2);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        (await client.Get("a").WaitAsync(Timeout)).Should().Be(2);
    }

    [Fact]
    public async Task FailingCacheRemoveShouldNotReplaceTheErrorOfTheCall()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddFusion().AddServerAndClient<ICounterService, CounterService>();
            s.AddSingleton<IRemoteComputedCache>(c => new FailingCache(c));
        });
        var cache = (FailingCache)services.GetRequiredService<IRemoteComputedCache>();
        var client = services.RpcHub().GetClient<ICounterService>();

        // act + assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.Get("fail").WaitAsync(Timeout));
        cache.FailureCount.Should().BePositive();
    }

    [Fact]
    public async Task BackgroundUpdateShouldSurviveFailingCacheWrite()
    {
        // arrange
        var store = new ConcurrentDictionary<RpcCacheKey, RpcCacheValue>();
        var gate = new RpcInboundCallGate() {
            Filter = x => x.MethodInfo.Name == nameof(ICounterService.Get),
        };
        await using (var seedServices = CreateCachingServices(mustFail: false))
            await seedServices.RpcHub().GetClient<ICounterService>().Get("a");
        store.Should().NotBeEmpty();

        await using var services = CreateCachingServices(mustFail: true);
        var cache = (FailingCache)services.GetRequiredService<IRemoteComputedCache>();
        var client = services.RpcHub().GetClient<ICounterService>();
        await services.GetRequiredService<ICounterService>().Set("a", 1);

        // act
        Computed<int> cached;
        using (gate.Close()) {
            cached = await Computed.Capture(() => client.Get("a")).AsTask().WaitAsync(Timeout);
            cached.Value.Should().Be(0);
            ((IRemoteComputed)cached).WhenSynchronized.IsCompleted.Should().BeFalse();
        }
        await ((IRemoteComputed)cached).WhenSynchronized.WaitAsync(Timeout);
        await cached.WhenInvalidated().WaitAsync(Timeout);
        var value = await client.Get("a").WaitAsync(Timeout);

        // assert
        value.Should().Be(1);
        cache.FailureCount.Should().BePositive();
        return;

        ServiceProvider CreateCachingServices(bool mustFail)
            => (ServiceProvider)CreateServices(s => {
                s.AddFusion().AddServerAndClient<ICounterService, CounterService>();
                s.AddRpc().AddMiddleware(_ => gate);
                s.AddSingleton<IRemoteComputedCache>(c => new FailingCache(c, store) { MustFail = mustFail });
            });
    }

    [Fact]
    public async Task InheritedComputeMethodShouldGetItsOwnDefPerClientInterface()
    {
        // arrange
        await using var services = CreateServices(s => {
            var fusion = s.AddFusion();
            fusion.AddClient<ICallTester>();
            fusion.AddClient<IDerivedCallTester>();
        });

        // act
        var firstMethodDef = GetMethodDef<ICallTester>();
        var secondMethodDef = GetMethodDef<IDerivedCallTester>();

        // assert
        firstMethodDef.ServiceType.Should().Be(typeof(ICallTester));
        secondMethodDef.ServiceType.Should().Be(typeof(IDerivedCallTester));
        firstMethodDef.MethodInfo.Should().BeSameAs(secondMethodDef.MethodInfo);
        GetMethodDef<ICallTester>().Should().BeSameAs(firstMethodDef, "it must be cached");
        return;

        ComputeMethodDef GetMethodDef<TService>()
            where TService : class, ICallTester {
            var client = services.GetRequiredService<TService>();
            var interceptor = ((IProxy)client).Binding.Interceptor;
            var method = typeof(ICallTester).GetMethod(nameof(ICallTester.Get))!;
            return (ComputeMethodDef)interceptor.GetMethodDef(method, client.GetType())!;
        }
    }

    [Fact]
    public async Task ServerInvalidationShouldNotRunInTheExecutionContextOfTheCaller()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServerAndClient<IServeStaleTester, ServeStaleTester>());
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var asyncLocal = new AsyncLocal<string?> { Value = "caller" };
        var whenInvalidated = TaskCompletionSourceExt.New<string?>();
        var computed = await Computed.Capture(() => client.GetNoCache("a"));
        computed.Invalidated += _ => whenInvalidated.TrySetResult(asyncLocal.Value);

        // act
        using (ExecutionContext.SuppressFlow())
            _ = Task.Run(() => server.Set("a", "new"));

        // assert
        (await whenInvalidated.Task.WaitAsync(Timeout)).Should().BeNull();
        asyncLocal.Value.Should().Be("caller");
    }

    [Fact]
    public async Task PeerStateMonitorShouldNotLeakIntoReconnectDelayer()
    {
        // arrange
        await using var services = CreateServices(s => s.AddFusion());

        // act
        var monitorRef = await RunMonitor(services);

        // assert
        await TestExt.When(() => {
            Collect();
            monitorRef.TryGetTarget(out _).Should().BeFalse();
        }, Timeout);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task<WeakReference<RpcPeerStateMonitor>> RunMonitor(IServiceProvider services) {
            var monitor = new TestRpcPeerStateMonitor(services);
            await monitor.LastReconnectDelayCancelledAt.Computed.Update();
            await monitor.DisposeAsync();
            return new WeakReference<RpcPeerStateMonitor>(monitor);
        }
    }

    [Fact]
    public async Task NestedClientInterfaceShouldBeRecordedAsServiceType()
    {
        // arrange
        await using var services = CreateServices(s => s.AddFusion().AddClient<INestedCallTester>());
        var client = services.GetRequiredService<INestedCallTester>();
        var context = new DeferredInvalidationContext { Mode = DeferredInvalidationMode.Distributed };

        // act
        using (context.Activate())
            Invalidation.Defer(() => _ = client.Get(1));
        var calls = await context.CollectInvalidationCalls();

        // assert
        calls.Should().ContainSingle().Which.ServiceType.Resolve().Should().Be(typeof(INestedCallTester));
    }

    // Private methods

    private static async Task CollectRepeatedly()
    {
        for (var i = 0; i < 5; i++) {
            Collect();
            await Task.Delay(20);
        }
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // Nested types

    public interface INestedCallTester : ICallTester;

    private sealed class TestRpcPeerStateMonitor : RpcPeerStateMonitor
    {
        public TestRpcPeerStateMonitor(IServiceProvider services)
            : base(services.RpcHub(), RpcRef.Default, mustStart: false, mustCreateStates: false)
        {
            // The default GracefulDisposeDelay keeps a disposed state alive for a while
            var options = new ComputedState<Moment>.Options() {
                UpdateDelayer = FixedDelayer.NextTick,
                GracefulDisposeDelay = TimeSpan.Zero,
            };
            LastReconnectDelayCancelledAt = services.StateFactory()
                .NewComputed(options, ComputeLastReconnectDelayCancelledAtState);
        }
    }

    private sealed class FailingCache(
        IServiceProvider services,
        ConcurrentDictionary<RpcCacheKey, RpcCacheValue>? store = null
        ) : RemoteComputedCache(new Options(), services)
    {
        private readonly ConcurrentDictionary<RpcCacheKey, RpcCacheValue> _store = store ?? new();
        private int _failureCount;

        public bool MustFail { get; set; } = true;
        public int FailureCount => Volatile.Read(ref _failureCount);

        public override ValueTask<RpcCacheValue?> Get(RpcCacheKey key, CancellationToken cancellationToken = default)
            => new(_store.GetValueOrDefault(key));

        public override void Set(RpcCacheKey key, RpcCacheValue value)
        {
            ThrowIfFailing();
            _store[key] = value;
        }

        public override void Remove(RpcCacheKey key)
        {
            ThrowIfFailing();
            _store.TryRemove(key, out _);
        }

        public override Task Clear(CancellationToken cancellationToken = default)
        {
            _store.Clear();
            return Task.CompletedTask;
        }

        // Private methods

        private void ThrowIfFailing()
        {
            if (!MustFail)
                return;

            Interlocked.Increment(ref _failureCount);
            throw new InvalidOperationException("Cache write failed.");
        }
    }
}
