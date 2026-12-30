using ActualLab.Fusion.Client;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Testing;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests.Rpc;

/// <summary>
/// Verifies that a remote computed releases its call on both sides once nothing references it, and only then.
/// </summary>
[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
[Regression]
public sealed class RemoteComputedCollectionTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private const int KeyCount = 1000;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task UnreferencedComputedShouldReleaseItsCall()
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var connection = GetConnection(services);

        // act
        await GetMany(client);

        // assert
        await AssertNoCalls(connection);
        (await client.GetNoCacheNoKeepAlive("0")).Should().Be("v-0");
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task GetMany(IServeStaleTester client) {
            for (var i = 0; i < KeyCount; i++)
                await client.GetNoCacheNoKeepAlive(i.ToString());
        }
    }

    [Fact]
    public async Task ReferencedComputedShouldKeepItsCall()
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        var holder = new List<Computed<string>>();

        // act + assert: referenced
        await CaptureMany(client, holder);
        await CollectRepeatedly();
        connection.ClientPeer.OutboundCalls.Count.Should().Be(KeyCount);
        connection.ServerPeer.InboundCalls.Count.Should().Be(KeyCount);
        holder.Should().OnlyContain(c => c.IsConsistent());

        // act + assert: invalidated
        server.Set("0", "new");
        await TestExt.When(() => holder[0].IsConsistent().Should().BeFalse(), Timeout);
        holder.Skip(1).Should().OnlyContain(c => c.IsConsistent());

        // act + assert: unreferenced
        holder.Clear();
        await AssertNoCalls(connection);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task CaptureMany(IServeStaleTester client, List<Computed<string>> holder) {
            for (var i = 0; i < KeyCount; i++) {
                var key = i.ToString();
                holder.Add(await Computed.Capture(() => client.GetNoCacheNoKeepAlive(key)));
            }
        }
    }

    [Fact]
    public async Task DependantShouldKeepTheCallOfItsDependency()
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        var source = new ComputedSource<string>(services,
            async (_, cancellationToken) => "+" + await client.GetNoCacheNoKeepAlive("a", cancellationToken));

        // act + assert: referenced via the dependant
        var holder = new List<Computed<string>> { await source.Computed.Update() };
        await CollectRepeatedly();
        connection.ClientPeer.OutboundCalls.Count.Should().Be(1);
        server.Set("a", "new");
        await holder[0].WhenInvalidated().WaitAsync(Timeout);
        (await source.Computed.Update()).Value.Should().Be("+new");

        // act + assert: unreferenced
        holder.Clear();
        source = null;
        await AssertNoCalls(connection);
    }

    [Fact]
    public async Task UnreferencedSuccessorOfCachedComputedShouldReleaseItsCall()
    {
        // arrange
        var store = new ConcurrentDictionary<RpcCacheKey, RpcCacheValue>();
        await using (var seedServices = CreateTesterServices(store))
            await seedServices.RpcHub().GetClient<IServeStaleTester>().GetNoKeepAlive("a");
        store.Should().NotBeEmpty();

        await using var services = CreateTesterServices(store);
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        server.Set("a", "new"); // Differs from the cached value, so the cached computed gets a successor
        var holder = new List<Computed<string>>();

        // act + assert: the call is handed off, so it outlives the cached computed
        await ComputeSuccessor(client, holder);
        await CollectRepeatedly();
        connection.ClientPeer.OutboundCalls.Count.Should().Be(1);
        holder[0].IsConsistent().Should().BeTrue();

        // act + assert: unreferenced
        holder.Clear();
        await AssertNoCalls(connection);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task ComputeSuccessor(IServeStaleTester client, List<Computed<string>> holder) {
            // Nothing references the successor before it's captured, so this handler has to
            var registered = new ConcurrentQueue<Computed>();
            ComputedRegistry.OnRegister += OnRegister;
            try {
                var cached = await Computed.Capture(() => client.GetNoKeepAlive("a"));
                cached.Value.Should().Be("v-a");
                await ((IRemoteComputed)cached).WhenSynchronized.WaitAsync(Timeout);
                await cached.WhenInvalidated().WaitAsync(Timeout);
                var successor = await Computed.Capture(() => client.GetNoKeepAlive("a"));
                successor.Value.Should().Be("new");
                var call = await ((IRemoteComputed)successor).WhenCallBound;
                call.Should().NotBeNull().And.BeSameAs(await ((IRemoteComputed)cached).WhenCallBound);
                holder.Add(successor);
            }
            finally {
                ComputedRegistry.OnRegister -= OnRegister;
            }
            return;

            void OnRegister(Computed computed) {
                if (computed is IRemoteComputed)
                    registered.Enqueue(computed);
            }
        }
    }

    [Theory]
    [InlineData(LoopTarget.Remote)]
    [InlineData(LoopTarget.ComputeMethod)]
    [InlineData(LoopTarget.ComputedSource)]
    [InlineData(LoopTarget.ComputedState)]
    public async Task ChangesLoopWithLiveTokenShouldKeepRunning(LoopTarget target)
    {
        // arrange
        const int changeCount = 5;
        await using var services = CreateTesterServices();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        var values = new ConcurrentQueue<string>();
        using var cts = new CancellationTokenSource();
        StartLoop(services, target, values, cts.Token);

        // act + assert
        for (var i = 0; i < changeCount; i++) {
            await CollectRepeatedly();
            var value = $"new-{i}";
            server.Set("a", value);
            await TestExt.When(() => values.Should().Contain(value), Timeout);
        }
        await AssertNoCalls(connection); // The loop is over
        cts.IsCancellationRequested.Should().BeFalse(); // Also keeps cts alive
        return;

        // Only the token references the loop and the computed it waits for
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void StartLoop(
            IServiceProvider services, LoopTarget target, ConcurrentQueue<string> values, CancellationToken token)
            => _ = Task.Run(async () => {
                var computed = await CaptureLoopTarget(services, target);
                await foreach (var c in computed.Changes(token)) {
                    values.Enqueue(c.Value);
                    if (c.Value == $"new-{changeCount - 1}")
                        break;
                }
            });
    }

    [Theory]
    [InlineData(LoopTarget.Remote)]
    [InlineData(LoopTarget.ComputeMethod)]
    [InlineData(LoopTarget.ComputedSource)]
    [InlineData(LoopTarget.ComputedState)]
    public async Task CancelledWhenInvalidatedShouldNotKeepTheCall(LoopTarget target)
    {
        // arrange
        await using var services = CreateTesterServices();
        var connection = GetConnection(services);
        using var cts = new CancellationTokenSource();

        // act + assert: waiting
        var whenInvalidated = StartWaiting(services, target, cts.Token);
        await CollectRepeatedly();
        connection.ClientPeer.OutboundCalls.Count.Should().Be(1);

        // act + assert: cancelled
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => whenInvalidated.WaitAsync(Timeout));
        await AssertNoCalls(connection);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task StartWaiting(
            IServiceProvider services, LoopTarget target, CancellationToken cancellationToken) {
            var computed = await CaptureLoopTarget(services, target);
            await computed.WhenInvalidated(cancellationToken);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ComputedCollectedWhileDisconnectedShouldReleaseTheServerCall(int heldCount)
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        var holder = new List<Computed<string>>();
        for (var i = 0; i < heldCount; i++) {
            var key = $"held-{i}";
            holder.Add(await Computed.Capture(() => client.GetNoCacheNoKeepAlive(key)));
        }
        var dropped = new List<Computed<string>>();
        for (var i = 0; i < 100; i++) {
            var key = $"dropped-{i}";
            dropped.Add(await Computed.Capture(() => client.GetNoCacheNoKeepAlive(key)));
        }

        // act
        await connection.Disconnect();
        connection.ServerPeer.InboundCalls.Count.Should().Be(100 + heldCount);
        dropped.Clear();
        await TestExt.When(() => {
            Collect();
            connection.ClientPeer.OutboundCalls.Count.Should().Be(heldCount);
        }, Timeout);
        await connection.Connect();

        // assert: only the calls the client still has survive, and they still get invalidations
        await TestExt.When(() => connection.ServerPeer.InboundCalls.Count.Should().Be(heldCount), Timeout);
        holder.Should().OnlyContain(c => c.IsConsistent());
        for (var i = 0; i < heldCount; i++) {
            server.Set($"held-{i}", "new");
            await holder[i].WhenInvalidated().WaitAsync(Timeout);
        }
        await AssertNoCalls(connection);
    }

    [Fact]
    public async Task CallQueuedWhileDisconnectedShouldSurviveReconnect()
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        await client.GetNoCacheNoKeepAlive("sent");

        for (var i = 0; i < 20; i++) {
            // act: this call isn't listed in $sys.Reconnect, since it wasn't sent before the disconnect
            await connection.Disconnect();
            var key = $"queued-{i}";
            var computedTask = Computed.Capture(() => client.GetNoCacheNoKeepAlive(key)).AsTask();
            computedTask.IsCompleted.Should().BeFalse();
            await connection.Connect();
            var computed = await computedTask.WaitAsync(Timeout);
            await Task.Delay(20); // Lets the server process $sys.Reconnect

            // assert
            computed.IsConsistent().Should().BeTrue();
            server.Set(key, "new");
            await computed.WhenInvalidated().WaitAsync(Timeout);
        }
    }

    [Theory]
    [InlineData(LoopTarget.Remote)]
    [InlineData(LoopTarget.ComputeMethod)]
    [InlineData(LoopTarget.ComputedSource)]
    [InlineData(LoopTarget.ComputedState)]
    public async Task WaitsAndHandlersShouldNotKeepTheCall(LoopTarget target)
    {
        // arrange
        await using var services = CreateTesterServices();
        var connection = GetConnection(services);

        // act
        await AddWaitAndHandler(services, target);

        // assert
        await AssertNoCalls(connection);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task AddWaitAndHandler(IServiceProvider services, LoopTarget target) {
            var computed = await CaptureLoopTarget(services, target);
            _ = computed.WhenInvalidated();
            computed.Invalidated += _ => { };
        }
    }

    [Fact]
    public async Task UnreferencedConsolidatingComputedShouldReleaseTheCall()
    {
        // arrange
        await using var services = CreateTesterServices();
        var connection = GetConnection(services);
        var local = services.GetRequiredService<LocalTester>();

        // act
        await local.GetConsolidated("a");

        // assert
        await AssertNoCalls(connection);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnreferencedStateShouldBeCollectedWithItsCall(bool mustInvalidate)
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        var holder = new List<ComputedState<string>>();
        var stateRef = await CreateState(services, client, holder);

        // act + assert: referenced
        await CollectRepeatedly();
        connection.ClientPeer.OutboundCalls.Count.Should().Be(1);
        if (mustInvalidate) {
            server.Set("a", "new");
            await TestExt.When(() => holder[0].Value.Should().Be("new"), Timeout);
        }

        // act + assert: unreferenced
        holder.Clear();
        await AssertNoCalls(connection);
        await TestExt.When(() => {
            Collect();
            stateRef.IsAlive.Should().BeFalse();
        }, Timeout);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task<WeakReference> CreateState(
            IServiceProvider services, IServeStaleTester client, List<ComputedState<string>> holder) {
            var state = services.StateFactory().NewComputed<string>(
                FixedDelayer.NextTick,
                async cancellationToken => await client.GetNoCacheNoKeepAlive("a", cancellationToken));
            await state.Update();
            holder.Add(state);
            return new WeakReference(state);
        }
    }

    [Fact]
    public async Task CallReleasedAfterReconnectShouldBeCollected()
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var connection = GetConnection(services);
        var holder = new List<Computed<string>>();
        var refs = await Capture(client, holder);

        // act: the calls survive the reconnect
        await connection.Reconnect();
        (await client.GetNoCacheNoKeepAlive("other")).Should().Be("v-other"); // It's connected again
        await CollectRepeatedly();
        refs.Should().OnlyContain(r => r.IsAlive);
        holder.Clear();

        // assert: neither the peer nor its connection holds anything but the count
        await AssertNoCalls(connection);
        await TestExt.When(() => {
            Collect();
            refs.Should().OnlyContain(r => !r.IsAlive);
        }, Timeout);
        return;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task<List<WeakReference>> Capture(IServeStaleTester client, List<Computed<string>> holder) {
            var refs = new List<WeakReference>();
            for (var i = 0; i < 20; i++) {
                var key = i.ToString();
                var computed = await Computed.Capture(() => client.GetNoCacheNoKeepAlive(key));
                holder.Add(computed);
                refs.Add(new WeakReference(computed));
                refs.Add(new WeakReference(await ((IRemoteComputed)computed).WhenCallBound));
                refs.Add(new WeakReference(computed.Value));
            }
            return refs;
        }
    }

    [Fact]
    public async Task DisposeShouldInvalidateAndReleaseTheCall()
    {
        // arrange
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var connection = GetConnection(services);
        var computed = await Computed.Capture(() => client.GetNoCacheNoKeepAlive("a"));
        var whenInvalidated = computed.WhenInvalidated();

        // act
        ((IRemoteComputed)computed).Dispose();

        // assert
        await whenInvalidated.WaitAsync(Timeout);
        computed.IsConsistent().Should().BeFalse();
        await TestExt.When(() => connection.ServerPeer.InboundCalls.Count.Should().Be(0), Timeout);
        connection.ClientPeer.OutboundCalls.Count.Should().Be(0);
    }

    [Fact]
    public async Task ConcurrentCollectionsShouldNeitherLoseInvalidationsNorLeakCalls()
    {
        // arrange
        const int keyCount = 20;
        await using var services = CreateTesterServices();
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        var server = (ServeStaleTester)services.GetRequiredService<IServeStaleTester>();
        var connection = GetConnection(services);
        using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var stopToken = stopCts.Token;

        // act
        var readTasks = Enumerable.Range(0, 8).Select(i => Task.Run(() => Read(i))).ToArray();
        var writeTask = Task.Run(Write);
        var collectTask = Task.Run(CollectInLoop);
        var readCounts = await Task.WhenAll(readTasks);
        WriteLine($"Reads: {readCounts.Sum()}, writes: {await writeTask}, collections: {await collectTask}");

        // assert
        for (var i = 0; i < keyCount; i++) {
            var key = i.ToString();
            server.Set(key, "final");
            await TestExt.When(
                async () => (await client.GetNoCacheNoKeepAlive(key)).Should().Be("final"),
                Timeout);
        }
        await AssertNoCalls(connection);
        return;

        async Task<int> Read(int seed) {
            var random = new Random(seed);
            var held = new Queue<Computed<string>>();
            var count = 0;
            while (!stopToken.IsCancellationRequested) {
                var key = random.Next(keyCount).ToString();
                var computedTask = Computed.Capture(() => client.GetNoCacheNoKeepAlive(key)).AsTask();
                held.Enqueue(await computedTask.WaitAsync(Timeout));
                if (held.Count > 5)
                    held.Dequeue();
                count++;
                if (count % 50 == 0)
                    await Task.Yield();
            }
            return count;
        }

        async Task<int> Write() {
            var count = 0;
            while (!stopToken.IsCancellationRequested) {
                server.Set((count % keyCount).ToString(), $"w-{count}");
                count++;
                await Task.Delay(1);
            }
            return count;
        }

        async Task<int> CollectInLoop() {
            var count = 0;
            while (!stopToken.IsCancellationRequested) {
                Collect();
                count++;
                await Task.Delay(5);
            }
            return count;
        }
    }

    // Private methods

    private ServiceProvider CreateTesterServices(ConcurrentDictionary<RpcCacheKey, RpcCacheValue>? store = null)
        => (ServiceProvider)CreateServices(s => {
            s.AddFusion()
                .AddServerAndClient<IServeStaleTester, ServeStaleTester>()
                .AddService<LocalTester>();
            if (store is not null)
                s.AddSingleton<IRemoteComputedCache>(c => new StoreCache(c, store));
        });

    private static RpcTestConnection GetConnection(IServiceProvider services)
        => services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);

    private static async Task<Computed<string>> CaptureLoopTarget(IServiceProvider services, LoopTarget target)
    {
        var client = services.RpcHub().GetClient<IServeStaleTester>();
        switch (target) {
        case LoopTarget.ComputeMethod:
            var local = services.GetRequiredService<LocalTester>();
            return await Computed.Capture(() => local.Get("a"));
        case LoopTarget.ComputedSource:
            var source = new ComputedSource<string>(services,
                async (_, cancellationToken) => await client.GetNoCacheNoKeepAlive("a", cancellationToken));
            return await source.Computed.Update();
        case LoopTarget.ComputedState:
            var state = services.StateFactory().NewComputed<string>(
                FixedDelayer.NextTick,
                async cancellationToken => await client.GetNoCacheNoKeepAlive("a", cancellationToken));
            return await state.Computed.Update();
        default:
            return await Computed.Capture(() => client.GetNoCacheNoKeepAlive("a"));
        }
    }

    private static Task AssertNoCalls(RpcTestConnection connection)
        => TestExt.When(() => {
            Collect();
            connection.ClientPeer.OutboundCalls.Count.Should().Be(0);
            connection.ServerPeer.InboundCalls.Count.Should().Be(0);
        }, Timeout);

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

    public enum LoopTarget { Remote, ComputeMethod, ComputedSource, ComputedState }

    public class LocalTester(IServiceProvider services) : IComputeService
    {
        [ComputeMethod]
        public virtual Task<string> Get(string key, CancellationToken cancellationToken = default)
            => services.RpcHub().GetClient<IServeStaleTester>().GetNoCacheNoKeepAlive(key, cancellationToken);

        [ComputeMethod(ConsolidationDelay = 0)]
        public virtual Task<string> GetConsolidated(string key, CancellationToken cancellationToken = default)
            => Get(key, cancellationToken);
    }

    private sealed class StoreCache(
        IServiceProvider services,
        ConcurrentDictionary<RpcCacheKey, RpcCacheValue> store
        ) : RemoteComputedCache(new Options(), services)
    {
        public override ValueTask<RpcCacheValue?> Get(RpcCacheKey key, CancellationToken cancellationToken = default)
            => new(store.GetValueOrDefault(key));

        public override void Set(RpcCacheKey key, RpcCacheValue value)
            => store[key] = value;

        public override void Remove(RpcCacheKey key)
            => store.TryRemove(key, out _);

        public override Task Clear(CancellationToken cancellationToken = default)
        {
            store.Clear();
            return Task.CompletedTask;
        }
    }
}
