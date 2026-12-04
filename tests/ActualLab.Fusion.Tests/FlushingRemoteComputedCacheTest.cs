using ActualLab.Fusion.Client.Caching;
using ActualLab.Rpc.Caching;

namespace ActualLab.Fusion.Tests;

public class FlushingRemoteComputedCacheTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task GetShouldReadTheStoreOnceFlushCompletes()
    {
        // arrange
        var cache = new DiscardingFlushingCache(CreateServices());
        var key = new RpcCacheKey("flushing-cache-test", new byte[] { 1 });
        var value = new RpcCacheValue(new byte[] { 2 }, "hash");
        cache.Set(key, value);
        var valueBeforeFlush = await cache.Get(key);

        // act
        await cache.Flush();
        var valueAfterFlush = await cache.Get(key);

        // assert
        valueBeforeFlush.Should().Be(value);
        valueAfterFlush.Should().BeNull("the store has no entry, and a completed flush must not keep serving it");
    }

    [Fact]
    public async Task FlushShouldWriteSetsMadeAfterAnIdleFlush()
    {
        // arrange
        var cache = new StoreBackedFlushingCache(new FlushingRemoteComputedCache.Options(), CreateServices());
        var key = new RpcCacheKey("flushing-cache-test", new byte[] { 1 });
        await cache.Flush();

        // act
        cache.Set(key, new RpcCacheValue(new byte[] { 2 }, "hash"));
        await cache.Flush();

        // assert
        cache.Store.Should().ContainKey(key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("v1")]
    public async Task ClearShouldDropValuesSetBeforeItAfterAnIdleClear(string version)
    {
        // arrange
        var options = new InMemoryRemoteComputedCache.Options { Version = version };
        var cache = new InMemoryRemoteComputedCache(options, CreateServices());
        await cache.WhenInitialized;
        var key = new RpcCacheKey("flushing-cache-test", new byte[] { 1 });
        await cache.Clear();
        cache.Set(key, new RpcCacheValue(new byte[] { 2 }, "hash"));

        // act
        await cache.Clear();
        var valueAfterClear = await cache.Get(key);

        // assert
        valueAfterClear.Should().BeNull();
    }

    [Fact]
    public async Task ZeroFlushDelayShouldFlushEverySet()
    {
        // arrange
        var options = new FlushingRemoteComputedCache.Options { FlushDelay = TimeSpan.Zero };
        var cache = new StoreBackedFlushingCache(options, CreateServices());
        var key1 = new RpcCacheKey("flushing-cache-test", new byte[] { 1 });
        var key2 = new RpcCacheKey("flushing-cache-test", new byte[] { 2 });
        var value = new RpcCacheValue(new byte[] { 3 }, "hash");

        // act
        cache.Set(key1, value);
        cache.Set(key2, value);
        var deadline = Moment.CpuNow + TimeSpan.FromSeconds(5);
        while (!(cache.Store.ContainsKey(key1) && cache.Store.ContainsKey(key2)) && Moment.CpuNow < deadline)
            await Task.Delay(10);

        // assert
        cache.Store.Should().ContainKey(key1).And.ContainKey(key2);
    }

    // Nested types

    private sealed class DiscardingFlushingCache(IServiceProvider services)
        : FlushingRemoteComputedCache(new Options(""), services)
    {
        public override Task Clear(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        protected override ValueTask<RpcCacheValue?> Fetch(RpcCacheKey key, CancellationToken cancellationToken)
            => default;

        protected override Task Flush(Dictionary<RpcCacheKey, RpcCacheValue?> flushingQueue)
            => Task.CompletedTask;
    }

    private sealed class StoreBackedFlushingCache(FlushingRemoteComputedCache.Options settings, IServiceProvider services)
        : FlushingRemoteComputedCache(settings, services)
    {
        public ConcurrentDictionary<RpcCacheKey, RpcCacheValue> Store { get; } = new();

        public override async Task Clear(CancellationToken cancellationToken = default)
        {
            await Flush().ConfigureAwait(false);
            Store.Clear();
        }

        protected override ValueTask<RpcCacheValue?> Fetch(RpcCacheKey key, CancellationToken cancellationToken)
            => new(Store.TryGetValue(key, out var value) ? value : null);

        protected override Task Flush(Dictionary<RpcCacheKey, RpcCacheValue?> flushingQueue)
        {
            foreach (var (key, value) in flushingQueue) {
                if (value is null)
                    Store.TryRemove(key, out _);
                else
                    Store[key] = value;
            }
            return Task.CompletedTask;
        }
    }
}
