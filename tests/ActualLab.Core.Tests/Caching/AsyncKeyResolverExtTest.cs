using ActualLab.Caching;

namespace ActualLab.Tests.Caching;

public class AsyncKeyResolverExtTest
{
    [Fact]
    public async Task GetOrDefaultShouldFallBackOnMissingKey()
    {
        // arrange
        var cache = new MemoizingCache<int, string>();
        await cache.Set(1, "one");
        IAsyncKeyResolver<int, string> resolver = cache;

        // act
        var existing = await resolver.GetOrDefault(1);
        var missing = await resolver.GetOrDefault(2);
        var existingWithDefault = await resolver.GetOrDefault(1, "default");
        var missingWithDefault = await resolver.GetOrDefault(2, "default");

        // assert
        existing.Should().Be("one");
        missing.Should().BeNull();
        existingWithDefault.Should().Be("one");
        missingWithDefault.Should().Be("default");
    }
}
