using ActualLab.Caching;

namespace ActualLab.Tests.Caching;

public class CacheExtTest
{
    [Fact]
    public async Task TryGetManyAsyncShouldResolveEachKey()
    {
        // arrange
        var cache = new MemoizingCache<int, string>();
        await cache.Set(1, "one");

        // act
        var results = await cache.TryGetManyAsync(new[] { 1, 2 }.ToAsyncEnumerable()).ToListAsync();

        // assert
        results.Should().Equal(Option.Some("one"), Option.None<string>());
    }

    [Fact]
    public async Task GetManyAsyncShouldThrowOnMissingKey()
    {
        // arrange
        var cache = new MemoizingCache<int, string>();
        await cache.Set(1, "one");
        await cache.Set(2, "two");

        // act
        var results = await cache.GetManyAsync(new[] { 2, 1 }.ToAsyncEnumerable()).ToListAsync();

        // assert
        results.Should().Equal("two", "one");
        await Assert.ThrowsAsync<KeyNotFoundException>(
            async () => await cache.GetManyAsync(new[] { 1, 3 }.ToAsyncEnumerable()).ToListAsync());
    }
}
