using ActualLab.Caching;

namespace ActualLab.Tests.Caching;

public class MemoizingCacheTest
{
    [Fact]
    public async Task SetGetAndRemoveShouldRoundTrip()
    {
        // arrange
        var cache = new MemoizingCache<string, int>();

        // act
        var missingBeforeSet = await cache.TryGet("a");
        await cache.Set("a", 1);
        var value = await cache.Get("a");
        var valueOpt = await cache.TryGet("a");
        await cache.Remove("a");
        var missingAfterRemove = await cache.TryGet("a");

        // assert
        missingBeforeSet.HasValue.Should().BeFalse();
        value.Should().Be(1);
        valueOpt.Should().Be(Option.Some(1));
        missingAfterRemove.HasValue.Should().BeFalse();
        await Assert.ThrowsAsync<KeyNotFoundException>(async () => await cache.Get("a"));
    }
}
