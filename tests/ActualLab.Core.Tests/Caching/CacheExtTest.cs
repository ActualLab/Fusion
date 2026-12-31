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

    [Fact]
    public async Task GetManyAsyncShouldPassCancellationTokenToKeySource()
    {
        // arrange
        var cache = new MemoizingCache<int, int>();
        using var cts = new CancellationTokenSource();
        var tokens = new List<CancellationToken>();

        // act
        await foreach (var _ in cache.TryGetManyAsync(GetKeys(), cts.Token)) { }
        await foreach (var _ in cache.GetManyAsync(GetKeys(), cts.Token)) { }

        // assert
        tokens.Should().Equal(cts.Token, cts.Token);
        return;

        async IAsyncEnumerable<int> GetKeys([EnumeratorCancellation] CancellationToken cancellationToken = default) {
            tokens.Add(cancellationToken);
            await Task.CompletedTask;
            yield break;
        }
    }
}
