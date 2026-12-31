using ActualLab.Fusion.Client.Caching;
using ActualLab.Rpc.Caching;

namespace ActualLab.Fusion.Tests;

public class RemoteComputedCacheVersionTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private static readonly RpcCacheKey Key = new("cache-version-test", new byte[] { 1 });
    private static readonly RpcCacheValue Value = new(new byte[] { 2 }, [1, 2, 3]);

    [Theory]
    [InlineData(new byte[] { 0x92, 0xC4, 3, 0x31, 0x2E, 0x30, 0xA0 })] // The old layout: ["1.0" as bytes, "" as string]
    [InlineData(new byte[] { 0xC1 })] // Unreadable
    public async Task OldDataShouldBeCleared(byte[] storedVersion)
    {
        // arrange
        var store = new ConcurrentDictionary<RpcCacheKey, byte[]>();
        store[RemoteComputedCache.VersionKey] = storedVersion;
        store[Key] = [0xC1];

        // act
        var cache = new SerializingCache("1.0", store, CreateServices());
        await cache.WhenInitialized;

        // assert
        store.Keys.Should().Equal(RemoteComputedCache.VersionKey);
    }

    [Theory]
    [InlineData("1.0", true)]
    [InlineData("1.1", false)]
    public async Task DataShouldBeReusedOnlyIfVersionIsTheSame(string newVersion, bool isReused)
    {
        // arrange
        var services = CreateServices();
        var store = new ConcurrentDictionary<RpcCacheKey, byte[]>();
        var cache = new SerializingCache("1.0", store, services);
        await cache.WhenInitialized;
        cache.Set(Key, Value);

        // act
        var newCache = new SerializingCache(newVersion, store, services);
        await newCache.WhenInitialized;
        var value = await newCache.Get(Key);

        // assert
        value.Should().Be(isReused ? Value : null);
    }

    // Nested types

    private sealed class SerializingCache(
        string version, ConcurrentDictionary<RpcCacheKey, byte[]> store, IServiceProvider services
        ) : RemoteComputedCache(new Options(version), services)
    {
        private static readonly IByteSerializer Serializer = MessagePackByteSerializer.Default;

        public override ValueTask<RpcCacheValue?> Get(RpcCacheKey key, CancellationToken cancellationToken = default)
            => store.TryGetValue(key, out var bytes)
                ? new((RpcCacheValue?)Serializer.Read(bytes, typeof(RpcCacheValue), out _))
                : default;

        public override void Set(RpcCacheKey key, RpcCacheValue value)
        {
            using var buffer = new ArrayPoolBuffer<byte>(256, mustClear: false);
            Serializer.Write(buffer, value, typeof(RpcCacheValue));
            store[key] = buffer.WrittenSpan.ToArray();
        }

        public override void Remove(RpcCacheKey key)
            => store.TryRemove(key, out _);

        public override Task Clear(CancellationToken cancellationToken = default)
        {
            store.Clear();
            return Task.CompletedTask;
        }
    }
}
