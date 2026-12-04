using ActualLab.Caching;

namespace ActualLab.Tests.Caching;

public class EmptyCacheTest
{
    [Fact]
    public async Task SetShouldNotStoreAnything()
    {
        // arrange
        var cache = new EmptyCache<string, string>();

        // act
        await cache.Set("a", "value");
        var valueOpt = await cache.TryGet("a");
        var value = await cache.Get("a");

        // assert
        valueOpt.HasValue.Should().BeFalse();
        value.Should().BeNull();
    }
}
