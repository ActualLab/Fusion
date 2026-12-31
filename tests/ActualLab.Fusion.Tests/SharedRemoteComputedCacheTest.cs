using ActualLab.Fusion.Client.Caching;
using ActualLab.Rpc.Caching;

namespace ActualLab.Fusion.Tests;

public class SharedRemoteComputedCacheTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task InstancesShouldShareTheFirstCreatedCache()
    {
        // arrange
        var services = CreateServices();
        var innerCache = new InMemoryRemoteComputedCache(InMemoryRemoteComputedCache.Options.Default, services);
        var key = new RpcCacheKey("shared-cache-test", new byte[] { 1, 2, 3 });
        var value = new RpcCacheValue(new byte[] { 4, 5 }, [1, 2, 3]);
        var previousInstance = SharedRemoteComputedCache.Instance;
        SharedRemoteComputedCache.Instance = null!;
        try {
            // act
            var first = new SharedRemoteComputedCache(() => innerCache);
            var second = new SharedRemoteComputedCache(
                () => throw new InvalidOperationException("The shared instance must be reused."));
            first.Set(key, value);
            var valueViaSecond = await second.Get(key);
            second.Remove(key);
            var valueAfterRemove = await first.Get(key);

            // assert
            SharedRemoteComputedCache.Instance.Should().BeSameAs(innerCache);
            first.WhenInitialized.Should().BeSameAs(innerCache.WhenInitialized);
            valueViaSecond.Should().Be(value);
            valueAfterRemove.Should().BeNull();
        }
        finally {
            SharedRemoteComputedCache.Instance = previousInstance;
        }
    }

    [Fact]
    public async Task ClearShouldDropValuesSetBeforeIt()
    {
        // arrange
        var services = CreateServices();
        var innerCache = new InMemoryRemoteComputedCache(InMemoryRemoteComputedCache.Options.Default, services);
        var key = new RpcCacheKey("shared-cache-clear-test", new byte[] { 1 });
        var previousInstance = SharedRemoteComputedCache.Instance;
        SharedRemoteComputedCache.Instance = null!;
        try {
            var cache = new SharedRemoteComputedCache(() => innerCache);
            cache.Set(key, new RpcCacheValue(new byte[] { 2 }, [1, 2, 3]));

            // act
            await cache.Clear();
            var valueAfterClear = await cache.Get(key);

            // assert
            valueAfterClear.Should().BeNull();
        }
        finally {
            SharedRemoteComputedCache.Instance = previousInstance;
        }
    }
}
