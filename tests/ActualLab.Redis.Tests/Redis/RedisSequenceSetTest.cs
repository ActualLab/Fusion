using ActualLab.Redis;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Redis;

[RequiresRedis]
[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class RedisSequenceSetTest(ITestOutputHelper @out) : RedisTestBase(@out)
{
    [SkipOnGitHubFact]
    public async Task ConcurrentResetTest()
    {
        // arrange
        var set = GetRedisDb().GetSequenceSet("concurrent-reset", 1_000);
        await set.Clear();
        await set.Reset("a", 1_000_000);

        // act
        var values = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => set.Next("a", 100)));

        // assert
        values.Should().OnlyHaveUniqueItems();
        values.Should().BeEquivalentTo(Enumerable.Range(101, 100).Select(x => (long)x));
    }

    [SkipOnGitHubFact]
    public async Task BasicTest()
    {
        // arrange
        var set = GetRedisDb().GetSequenceSet("seq", 250);
        await set.Clear();

        // act + assert: increments
        (await set.Next("a")).Should().Be(1);
        (await set.Next("a")).Should().Be(2);
        (await set.Next("a", 500)).Should().Be(501);
        (await set.Next("a", 300)).Should().Be(502);
        (await set.Next("a", 200)).Should().Be(201);
        (await set.Next("a")).Should().Be(202);

        // act + assert: auto-reset
        (await set.Next("a", 1000_000_000).WaitAsync(TimeSpan.FromMilliseconds(100)))
            .Should().Be(1000_000_001L); // Auto-reset test

        // act + assert: reset
        await set.Reset("a", 10);
        (await set.Next("a", 5)).Should().Be(11);

        // act + assert: large values
        const long largeValue = 9_007_199_254_740_992;
        await set.Reset("large", largeValue);
        (await set.Next("large", largeValue)).Should().Be(largeValue + 1);

        const long nearMaxValue = long.MaxValue - 2;
        await set.Reset("near-max", nearMaxValue);
        (await set.Next("near-max", nearMaxValue)).Should().Be(nearMaxValue + 1);
        (await set.Next("near-max", nearMaxValue)).Should().Be(long.MaxValue);

        // act + assert: invalid capacity
        var create = () => GetRedisDb().GetSequenceSet("invalid", -1);
        create.Should().Throw<ArgumentOutOfRangeException>();
    }
}
