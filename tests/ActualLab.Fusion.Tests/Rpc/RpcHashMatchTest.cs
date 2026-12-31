using ActualLab.Fusion.Client;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Middlewares;
using ActualLab.Rpc.Testing;

namespace ActualLab.Fusion.Tests.Rpc;

public class RpcHashMatchTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // The cached entry gets the right hash and wrong data, so this data is used only if the hash matches
    [Theory]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7c")]
    [InlineData("msgpack7cp")]
    [InlineData("msgpack7ck")]
    [InlineData("json7")]
    public async Task SameHashShouldConfirmCachedValue(string formatKey)
    {
        // arrange
        WireFormat = formatKey;
        var store = new Store();
        await using var services = await CreateSeededServices(store, (a, b) => new RpcCacheValue(b.Data, a.Hash));

        // act
        var computed = await GetSynchronized(services);

        // assert
        computed.Value.Should().Be(2);
        computed.IsConsistent().Should().BeTrue();
        store.CallCount.Should().Be(1);
        store.SetCount.Should().Be(0);

        // The confirmed value must still be invalidated by the server
        await services.GetRequiredService<ICounterService>().Set("a", 3);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        (await services.RpcHub().GetClient<ICounterService>().Get("a").WaitAsync(Timeout)).Should().Be(3);
    }

    [Theory]
    [InlineData("msgpack6c", 1)]
    [InlineData("msgpack7c", 1)]
    [InlineData("msgpack7cp", 2)] // The server responds with $sys.M and its suffix, so the client must repeat the call
    [InlineData("json7", 1)]
    public async Task HashWithSamePrefixShouldNotConfirmCachedValue(string formatKey, int expectedCallCount)
    {
        // arrange
        WireFormat = formatKey;
        var store = new Store();
        await using var services = await CreateSeededServices(store, (a, b) => {
            var hash = a.Hash.ToArray();
            hash[^1] ^= 1;
            return new RpcCacheValue(b.Data, hash);
        });

        // act
        var computed = await GetSynchronized(services);

        // assert
        computed.Value.Should().Be(1);
        computed.IsConsistent().Should().BeTrue();
        store.CallCount.Should().Be(expectedCallCount);
        store.Values.Single().Value.Hash.Should().Equal(store.ActualHash);

        await services.GetRequiredService<ICounterService>().Set("a", 3);
        await computed.WhenInvalidated().WaitAsync(Timeout);
    }

    // The first 2 bytes of every hash are the same here, so the server always responds with $sys.M,
    // and only the rest of the hash tells whether the cached value is up-to-date
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClientShouldRepeatCallIfRestOfHashIsDifferent(bool mustChangeValue)
    {
        // arrange
        WireFormat = "msgpack7cp";
        var store = new Store();
        var format = RpcDefaultWireFormats.MessagePackV7CP.WithHasher(static data => {
            using var sha256 = System.Security.Cryptography.SHA256.Create();
            return [7, 7, .. sha256.ComputeHash(data.ToArray()).Take(7)];
        });
        await using (var seedServices = NewServices())
            (await seedServices.RpcHub().GetClient<ICounterService>().Get("a").WaitAsync(Timeout)).Should().Be(0);
        var oldHash = store.Values.Single().Value.Hash;
        oldHash.Should().HaveCount(9).And.StartWith(new byte[] { 7, 7 });

        store.SetCount = 0;
        store.Hashes.Clear();
        await using var services = NewServices();
        var service = services.GetRequiredService<ICounterService>();
        var client = services.RpcHub().GetClient<ICounterService>();
        if (mustChangeValue)
            await service.Set("a", 5);

        // act
        var cached = await Computed.Capture(() => client.Get("a")).AsTask().WaitAsync(Timeout);
        await ((IRemoteComputed)cached).WhenSynchronized.WaitAsync(Timeout);
        var computed = await Computed.Capture(() => client.Get("a")).AsTask().WaitAsync(Timeout);

        // assert
        cached.Value.Should().Be(0);
        computed.Value.Should().Be(mustChangeValue ? 5 : 0);
        computed.IsConsistent().Should().BeTrue();
        var newHash = store.Values.Single().Value.Hash;
        newHash.Should().StartWith(new byte[] { 7, 7 });
        if (mustChangeValue) {
            store.Hashes.Select(x => x.Length).Should().Equal([2, 0], "the repeated call must request the value");
            store.SetCount.Should().Be(1);
            newHash.Should().NotEqual(oldHash);
        }
        else {
            store.Hashes.Select(x => x.Length).Should().Equal(2);
            store.SetCount.Should().Be(0);
            newHash.Should().Equal(oldHash);
            computed.Should().BeSameAs(cached);
        }

        // The call failed due to the mismatch must be released, and the repeated one must get the invalidation
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        await TestExt.When(() => {
            connection.ClientPeer.OutboundCalls.Count.Should().Be(1);
            connection.ServerPeer.InboundCalls.Count.Should().Be(1);
        }, Timeout);
        await service.Set("a", 6);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        (await client.Get("a").WaitAsync(Timeout)).Should().Be(6);
        return;

        ServiceProvider NewServices()
            => CreateServices(store, s => s.AddRpc().ConfigureWireFormats(x => x.Add(format)));
    }

    [Theory]
    [InlineData("msgpack7c")]
    [InlineData("msgpack7cp")]
    public async Task DifferentHashShouldNotConfirmCachedValue(string formatKey)
    {
        // arrange
        WireFormat = formatKey;
        var store = new Store();
        await using var services = await CreateSeededServices(store, (_, b) => b);

        // act
        var computed = await GetSynchronized(services);

        // assert
        computed.Value.Should().Be(1);
        store.CallCount.Should().Be(1);
        store.Values.Single().Value.Hash.Should().Equal(store.ActualHash);
    }

    // E.g. when the server's hasher was changed
    [Theory]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7c")]
    public async Task NewHashOfSameDataShouldBeStored(string formatKey)
    {
        // arrange
        WireFormat = formatKey;
        var store = new Store();
        await using var services = await CreateSeededServices(store, (a, _) => new RpcCacheValue(a.Data, new byte[9]));

        // act
        var cached = await Computed.Capture(() => services.RpcHub().GetClient<ICounterService>().Get("a"))
            .AsTask().WaitAsync(Timeout);
        await ((IRemoteComputed)cached).WhenSynchronized.WaitAsync(Timeout);

        // assert
        cached.Value.Should().Be(1);
        cached.IsConsistent().Should().BeTrue("the data is the same");
        store.SetCount.Should().Be(1);
        store.Values.Single().Value.Hash.Should().Equal(store.ActualHash);
        ((IRemoteComputed)cached).CacheEntry!.Value.Hash.Should().Equal(store.ActualHash);

        // The next call must send the new hash
        store.Hashes.Clear();
        cached.Invalidate(immediately: true);
        await services.RpcHub().GetClient<ICounterService>().Get("a").WaitAsync(Timeout);
        store.Hashes.Single().Should().Equal(store.ActualHash);
    }

    // The client sends 2 bytes of the 9-byte hash it has, and the server's hash is a shorter prefix of it,
    // so the response is $sys.M with or without a part of the remaining bytes
    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public async Task ShorterHashShouldNotMatch(int hashSize)
    {
        // arrange
        WireFormat = "msgpack7cp";
        var store = new Store();
        await using (var seedServices = NewServices(9))
            await seedServices.RpcHub().GetClient<ICounterService>().Get("a").WaitAsync(Timeout);
        store.Hashes.Clear();
        await using var services = NewServices(hashSize);
        await services.GetRequiredService<ICounterService>().Set("a", 5);
        var client = services.RpcHub().GetClient<ICounterService>();

        // act
        var cached = await Computed.Capture(() => client.Get("a")).AsTask().WaitAsync(Timeout);
        await ((IRemoteComputed)cached).WhenSynchronized.WaitAsync(Timeout);

        // assert
        cached.Value.Should().Be(0);
        (await client.Get("a").WaitAsync(Timeout)).Should().Be(5);
        store.Hashes.Select(x => x.Length).Should().Equal(2, 0);
        return;

        ServiceProvider NewServices(int size) {
            var hash = Enumerable.Repeat((byte)7, size).ToArray();
            var format = RpcDefaultWireFormats.MessagePackV7CP.WithHasher(_ => hash);
            return CreateServices(store, s => s.AddRpc().ConfigureWireFormats(x => x.Add(format)));
        }
    }

    // Otherwise a repeated call that fails before it's sent removes a valid cache entry
    [Fact]
    public async Task RequestValueShouldForgetFailedCall()
    {
        // arrange
        await using var services = CreateServices(new Store());
        var hub = services.RpcHub();
        var peer = new RpcClientPeer(hub, RpcRef.NewClient("capture-test", "msgpack7cp").Route);
        var capture = new RpcCacheInfoCapture(RpcCacheEntry.RequestHash);
        var context = new RpcOutboundContext(peer) { CacheInfoCapture = capture };
        var methodDef = hub.ServiceRegistry[typeof(ICounterService)]["Get:2"];
        var call = context.PrepareCall(methodDef, ArgumentList.New("a", default(CancellationToken)))!;
        var message = call.CreateOutboundMessage(1, needsPolymorphism: false, sendHandler: null);
        capture.CaptureKey(context, message);
        call.SetError(new RpcHashMismatchException(), context: null);
        capture.HasKeyAndValue(out _, out var error).Should().BeTrue();
        error.Should().BeOfType<RpcHashMismatchException>();

        // act
        capture.RequestValue();
        capture.CaptureKey(context, message); // The failed call was being resent
        capture.CaptureErrorFromLock(new TimeoutException()); // The repeated call failed w/o capturing the key

        // assert
        capture.MustRequestValue.Should().BeTrue();
        capture.HasKeyAndValue(out _, out _).Should().BeFalse();
    }

    [Fact]
    public async Task HasherOfWireFormatShouldBeUsed()
    {
        // arrange
        var format = RpcDefaultWireFormats.MessagePackV7C.WithHasher(_ => [1, 2, 3]);
        var store = new Store();
        await using var services = CreateServices(store,
            s => s.AddRpc().ConfigureWireFormats(x => x.Add(format)));

        // act
        var client = new RpcClientPeer(services.RpcHub(), RpcRef.NewClient("hasher-test", "msgpack7c").Route);
        var otherClient = new RpcClientPeer(services.RpcHub(), RpcRef.NewClient("hasher-test", "msgpack6c").Route);

        // assert
        client.Hasher.Invoke(default).Should().Equal(1, 2, 3);
        otherClient.Hasher.Invoke(default).Should().HaveCount(9);
        format.WithCompression("x", ActualLab.Compression.LZ4ByteCodec.Default).Hasher.Should().BeSameAs(format.Hasher);
    }

    // Private methods

    // The server's value for "a" is 1, and getValue gets the cache values of the calls returning 1 and 2
    private async Task<ServiceProvider> CreateSeededServices(
        Store store, Func<RpcCacheValue, RpcCacheValue, RpcCacheValue> getValue)
    {
        await using (var seedServices = CreateServices(store)) {
            var service = seedServices.GetRequiredService<ICounterService>();
            await service.Set("a", 1);
            await service.Set("b", 2);
            var client = seedServices.RpcHub().GetClient<ICounterService>();
            await client.Get("a").WaitAsync(Timeout);
            var (key, valueA) = store.Values.Single();
            await client.Get("b").WaitAsync(Timeout);
            var valueB = store.Values.Single(x => !x.Key.Equals(key)).Value;
            valueA.Hash.Should().HaveCount(9);
            store.Values.Clear();
            store.Values[key] = getValue.Invoke(valueA, valueB);
            store.ActualHash = valueA.Hash;
        }
        store.SetCount = 0;
        store.CallCount = 0;
        var services = CreateServices(store);
        await services.GetRequiredService<ICounterService>().Set("a", 1);
        return services;
    }

    private ServiceProvider CreateServices(Store store, Action<IServiceCollection>? configure = null)
        => base.CreateServices(s => {
            s.AddFusion().AddServerAndClient<ICounterService, CounterService>();
            s.AddRpc().AddMiddleware(_ => new CallCounter(store));
            s.AddSingleton<IRemoteComputedCache>(c => new StoreCache(c, store));
            configure?.Invoke(s);
        });

    private static async Task<Computed<int>> GetSynchronized(IServiceProvider services)
    {
        var client = services.RpcHub().GetClient<ICounterService>();
        var cached = await Computed.Capture(() => client.Get("a")).AsTask().WaitAsync(Timeout);
        cached.Value.Should().Be(2, "it must come from the cache");
        await ((IRemoteComputed)cached).WhenSynchronized.WaitAsync(Timeout);
        return await Computed.Capture(() => client.Get("a")).AsTask().WaitAsync(Timeout);
    }

    // Nested types

    private sealed class Store
    {
        public int CallCount;
        public int SetCount;

        public ConcurrentDictionary<RpcCacheKey, RpcCacheValue> Values { get; } = new();
        public ConcurrentQueue<byte[]> Hashes { get; } = new(); // The ones sent by the client
        public byte[] ActualHash { get; set; } = [];
    }

    private sealed record CallCounter(Store Store) : IRpcMiddleware
    {
        public double Priority => RpcInboundMiddlewarePriority.Initial;

        public Func<RpcInboundCall, Task<T>> Create<T>(
            RpcMiddlewareContext<T> context,
            Func<RpcInboundCall, Task<T>> next)
        {
            var methodName = context.MethodDef.MethodInfo.Name;
            if (!string.Equals(methodName, nameof(ICounterService.Get), StringComparison.Ordinal))
                return next;

            return call => {
                Interlocked.Increment(ref Store.CallCount);
                if (call.Context.Message.Headers.TryGet(WellKnownRpcHeaders.Hash, out var header))
                    Store.Hashes.Enqueue(header.AsBytes());
                return next.Invoke(call);
            };
        }
    }

    private sealed class StoreCache(IServiceProvider services, Store store)
        : RemoteComputedCache(new Options(), services)
    {
        public override ValueTask<RpcCacheValue?> Get(RpcCacheKey key, CancellationToken cancellationToken = default)
            => new(store.Values.GetValueOrDefault(key));

        public override void Set(RpcCacheKey key, RpcCacheValue value)
        {
            Interlocked.Increment(ref store.SetCount);
            store.Values[key] = value;
        }

        public override void Remove(RpcCacheKey key)
            => store.Values.TryRemove(key, out _);

        public override Task Clear(CancellationToken cancellationToken = default)
        {
            store.Values.Clear();
            return Task.CompletedTask;
        }
    }
}
