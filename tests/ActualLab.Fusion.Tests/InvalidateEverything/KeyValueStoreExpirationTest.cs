using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.Extensions;
using ActualLab.Fusion.Tests.Extensions;
using ActualLab.Tests;
using ActualLab.Time.Testing;

namespace ActualLab.Fusion.Tests.InvalidateEverything;

[Collection(nameof(InvalidateEverythingTests))]
public class InMemoryKeyValueStoreExpirationTest(ITestOutputHelper @out) : KeyValueStoreExpirationTestBase(@out, true);

[Collection(nameof(InvalidateEverythingTests))]
public class DbKeyValueStoreExpirationTest(ITestOutputHelper @out) : KeyValueStoreExpirationTestBase(@out, false);

public abstract class KeyValueStoreExpirationTestBase : FusionTestBase
{
    protected KeyValueStoreExpirationTestBase(ITestOutputHelper @out, bool useInMemoryKeyValueStore) : base(@out)
    {
        UseTestClock = true;
        UseInMemoryKeyValueStore = useInMemoryKeyValueStore;
        UseRedisOperationLogChangeTracking = useInMemoryKeyValueStore;
    }

    [Fact]
    public async Task ExpirationTest()
    {
        // arrange
        var kvs = Services.GetRequiredService<IKeyValueStore>();
        var clock = (TestClock)Services.Clocks().SystemClock;
        var shard = DbShard.Single;

        // act + assert: set
        await kvs.Set(shard, "1", "1v", clock.Now + TimeSpan.FromSeconds(5));
        (await kvs.Get(shard, "1")).Should().Be("1v");
        await kvs.Set(shard, "2", "2v", clock.Now + TimeSpan.FromMinutes(10));
        (await kvs.Get(shard, "2")).Should().Be("2v");
        await kvs.Set(shard, "3", "3v");
        (await kvs.Get(shard, "3")).Should().Be("3v");
        await kvs.Set(shard, "4", "4v", clock.Now + TimeSpan.FromMinutes(4.95));
        (await kvs.Get(shard, "4")).Should().Be("4v");

        // act
        clock.Settings = new TestClockSettings(TimeSpan.FromMinutes(6));
        await Delay(3); // Let trimmer kick in
        ComputedRegistry.InvalidateEverything();

        // assert
        (await kvs.Get(shard, "1")).Should().Be(null);
        (await kvs.Get(shard, "2")).Should().Be("2v");
        (await kvs.Get(shard, "3")).Should().Be("3v");
        (await kvs.Get(shard, "4")).Should().Be(null);
    }

    [Fact]
    public async Task ExpiredItemsShouldNotAppearInQueries()
    {
        // arrange
        var kvs = Services.GetRequiredService<IKeyValueStore>();
        var clock = (TestClock)Services.Clocks().SystemClock;
        var shard = DbShard.Single;

        // act
        await kvs.Set(shard, "expiry/a", "expired", clock.Now + TimeSpan.FromSeconds(5));
        await kvs.Set(shard, "expiry/b", "visible");
        clock.Settings = new TestClockSettings(TimeSpan.FromSeconds(6));
        ComputedRegistry.InvalidateEverything();

        // assert
        (await kvs.Get(shard, "expiry/a")).Should().BeNull();
        (await kvs.Count(shard, "expiry/")).Should().Be(1);
        (await kvs.ListKeySuffixes(shard, "expiry/", 1)).Should().Equal("b");
    }
}
